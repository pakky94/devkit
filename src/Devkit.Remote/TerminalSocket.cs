using System.Collections.Concurrent;
using System.Collections;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using PtySharp;
using PtySharp.Linux;
using PtySharp.macOS;

namespace Devkit.Remote;

/// <summary>
/// Interactive shell WebSocket transport. Wire contract: connect to /remote/v1/terminal?cwd=&lt;absolute-directory&gt;
/// with devkit.remote.v1. First client frame must be {"type":"attach","id":"..."}; omit id to create a shell.
/// Server sends {"type":"attached","id":"..."} and {"type":"output","data":"..."}.
/// Subsequent client frames are {"type":"input","data":"..."} or {"type":"resize","cols":N,"rows":N}.
/// Shells and bounded recent output survive socket disconnects for a limited grace period.
/// </summary>
internal static class TerminalSocket
{
    private const string Protocol = "devkit.remote.v1";
    private const int BufferLimit = 256 * 1024;
    private const int MaxLiveShells = 8;
    private static readonly TimeSpan DisconnectedLifetime = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, Shell> Shells = new();
    private static readonly SemaphoreSlim ShellCreationGate = new(1, 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    static TerminalSocket() => PtyNativeLibraryResolver.EnsureInitialized();

    internal static RouteHandlerBuilder MapTerminalSocket(this IEndpointRouteBuilder endpoints)
    {
        endpoints.ServiceProvider.GetRequiredService<IHostApplicationLifetime>()
            .ApplicationStopping.Register(Shutdown);
        return endpoints.MapGet("/remote/v1/terminal", (HttpContext context, IHostApplicationLifetime host) =>
            RunAsync(context, host, TerminalPlatform.IsSupported));
    }

    private static void Shutdown()
    {
        foreach (var shell in Shells.Values)
            shell.Dispose();
    }

    internal static string ResolveShellExecutable(string? configuredShell)
    {
        if (OperatingSystem.IsWindows())
            return ResolveWindowsShellExecutable(
                configuredShell,
                Environment.GetEnvironmentVariable("PATH") ?? "",
                Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD",
                Environment.GetEnvironmentVariable("COMSPEC"),
                Environment.GetFolderPath(Environment.SpecialFolder.System));

        var fallback = OperatingSystem.IsMacOS() ? "/bin/zsh" : "/bin/bash";
        if (!string.IsNullOrWhiteSpace(configuredShell))
        {
            var path = configuredShell.Trim();
            if (Path.IsPathFullyQualified(path) && File.Exists(path))
            {
                try
                {
                    var mode = File.GetUnixFileMode(path);
                    if ((mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0)
                        return path;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return fallback;
    }

    internal static string ResolveWindowsShellExecutable(
        string? configuredShell, string path, string pathExtensions, string? commandProcessor, string systemDirectory)
    {
        var fallback = !string.IsNullOrWhiteSpace(commandProcessor) && File.Exists(commandProcessor)
            ? commandProcessor
            : Path.Combine(systemDirectory, "cmd.exe");
        if (string.IsNullOrWhiteSpace(configuredShell)) return fallback;
        var requested = configuredShell.Trim();
        if (Path.IsPathFullyQualified(requested)) return File.Exists(requested) ? requested : fallback;
        var extensions = Path.HasExtension(requested)
            ? new[] { "" }
            : pathExtensions.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(directory, requested + extension);
                if (File.Exists(candidate)) return candidate;
            }
        return fallback;
    }

    internal static Task RunAsync(HttpContext context, IHostApplicationLifetime host) =>
        RunAsync(context, host, TerminalPlatform.IsSupported);

    internal static async Task RunAsync(HttpContext context, IHostApplicationLifetime host, bool terminalSupported)
    {
        if (!terminalSupported)
        {
            context.Response.StatusCode = StatusCodes.Status501NotImplemented;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "Interactive terminals are not supported on this platform. Use a Linux, macOS, or Windows 10 version 1809 (build 17763) or later host."
            });
            return;
        }

        if (!context.WebSockets.IsWebSocketRequest ||
            !context.WebSockets.WebSocketRequestedProtocols.Contains(Protocol) ||
            !BrowserOrigin.IsSameOrigin(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var cwd = context.Request.Query["cwd"].ToString();
        if (string.IsNullOrWhiteSpace(cwd) ||
            !Path.IsPathFullyQualified(cwd) || !Directory.Exists(cwd))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        cwd = Path.GetFullPath(cwd);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, host.ApplicationStopping);
        using var socket = await context.WebSockets.AcceptWebSocketAsync(Protocol);
        Shell? shell = null;
        var attached = false;
        try
        {
            var first = await ReadMessageAsync(socket, lifetime.Token);
            if (first is not { Type: "attach" }) return;
            var id = first.Id;
            if (id is null)
            {
                await ShellCreationGate.WaitAsync(lifetime.Token);
                try
                {
                    if (Shells.Count >= MaxLiveShells)
                    {
                        await SendAsync(socket, new { type = "error", message = "Terminal capacity is full; close an existing shell and retry." }, lifetime.Token);
                        return;
                    }
                    try
                    {
                        shell = await Shell.CreateAsync(cwd, OnShellExited, lifetime.Token);
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        await SendAsync(socket, new
                        {
                            type = "error",
                            message = $"Could not start the configured shell: {error.Message}"
                        }, lifetime.Token);
                        return;
                    }
                    if (!Shells.TryAdd(shell.Id, shell))
                    {
                        shell.Dispose();
                        return;
                    }
                }
                finally { ShellCreationGate.Release(); }
                id = shell.Id;
            }
            else if (!Shells.TryGetValue(id, out shell) ||
                     !string.Equals(shell.Cwd, cwd, StringComparison.Ordinal))
            {
                await SendAsync(socket, new { type = "error", message = "Unknown terminal or cwd mismatch." }, lifetime.Token);
                return;
            }

            if (!shell.TryAttach(out var snapshot))
            {
                if (shell.Exited) Shells.TryRemove(new KeyValuePair<string, Shell>(id, shell));
                await SendAsync(socket, new { type = "error", message = "Terminal is exited or already attached." }, lifetime.Token);
                return;
            }
            attached = true;
            await SendAsync(socket, new { type = "attached", id }, lifetime.Token);
            if (snapshot.Length != 0)
                await SendAsync(socket, new { type = "output", data = snapshot }, lifetime.Token);

            using var sendLock = new SemaphoreSlim(1, 1);
            using var outputLifetime = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var output = ForwardOutputAsync(socket, shell, sendLock, outputLifetime.Token);
            try
            {
                while (!lifetime.IsCancellationRequested)
                {
                    var message = await ReadMessageAsync(socket, lifetime.Token);
                    if (message is null) break;
                    switch (message.Type)
                    {
                        case "input" when message.Data is { Length: <= 65536 } data:
                            await shell.WriteAsync(data, lifetime.Token);
                            break;
                        case "resize" when message.Cols is > 0 and <= 500 && message.Rows is > 0 and <= 300:
                            shell.Resize(message.Cols.Value, message.Rows.Value);
                            break;
                        case "attach":
                            await SendAsync(socket, new { type = "error", message = "Already attached." }, lifetime.Token, sendLock);
                            break;
                        default:
                            await SendAsync(socket, new { type = "error", message = "Invalid terminal message." }, lifetime.Token, sendLock);
                            break;
                    }
                }
            }
            finally
            {
                shell.Detach();
                outputLifetime.Cancel();
                await output;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (WebSocketException) { }
        finally
        {
            if (attached) shell?.Detach();
            if (shell?.Exited == true) Shells.TryRemove(new KeyValuePair<string, Shell>(shell.Id, shell));
        }
    }

    private static void OnShellExited(Shell shell)
    {
        Shells.TryRemove(new KeyValuePair<string, Shell>(shell.Id, shell));
        shell.Dispose();
    }

    private static async Task ForwardOutputAsync(WebSocket socket, Shell shell, SemaphoreSlim sendLock, CancellationToken token)
    {
        try
        {
            await foreach (var text in shell.ReadOutputAsync(token))
                await SendAsync(socket, new { type = "output", data = text }, token, sendLock);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (WebSocketException) { }
    }

    private static async Task SendAsync(WebSocket socket, object value, CancellationToken token, SemaphoreSlim? sendLock = null)
    {
        if (sendLock is not null) await sendLock.WaitAsync(token);
        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(value, Json), WebSocketMessageType.Text, true, token);
        }
        finally { sendLock?.Release(); }
    }

    private static async Task<Message?> ReadMessageAsync(WebSocket socket, CancellationToken token)
    {
        var buffer = new byte[8192];
        using var memory = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, token);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            if (result.MessageType != WebSocketMessageType.Text || memory.Length + result.Count > 65536) return null;
            memory.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        try { return JsonSerializer.Deserialize<Message>(memory.ToArray(), Json); }
        catch (JsonException) { return null; }
    }

    private sealed record Message(string Type, string? Id = null, string? Data = null, int? Cols = null, int? Rows = null);

    private sealed class Shell : IDisposable
    {
        private readonly IPtyBackend _pty;
        private readonly object _gate = new();
        private readonly StringBuilder _recent = new();
        private readonly Channel<string> _output = Channel.CreateBounded<string>(
            new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
        private readonly CancellationTokenSource _lifetime = new();
        private readonly Action<Shell> _onExit;
        private DateTimeOffset? _disconnectedAt;
        private bool _disposed;
        internal string Id { get; } = Guid.NewGuid().ToString("N");
        internal string Cwd { get; }
        internal bool Exited { get; private set; }

        private Shell(string cwd, IPtyBackend pty, Action<Shell> onExit)
        {
            Cwd = cwd;
            _onExit = onExit;
            _pty = pty;
            _disconnectedAt = DateTimeOffset.UtcNow;
            _ = PumpOutputAsync();
            _ = ExpireWhenDisconnectedAsync();
        }

        internal static async Task<Shell> CreateAsync(string cwd, Action<Shell> onExit, CancellationToken token)
        {
            PtyNativeLibraryResolver.EnsureInitialized();
            token.ThrowIfCancellationRequested();
            var shell = ResolveShellExecutable(Environment.GetEnvironmentVariable("SHELL"));
            IPtyBackend pty = TerminalPlatform.Create(shell, cwd, CreateShellEnvironment(shell));
            if (token.IsCancellationRequested)
            {
                pty.Dispose();
                token.ThrowIfCancellationRequested();
            }
            return new Shell(cwd, pty, onExit);
        }

        private static Dictionary<string, string> CreateShellEnvironment(string shell)
        {
            var environment = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
                if (entry.Key is string key && entry.Value is string value)
                    environment[key] = value;

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows())
                environment.TryAdd("USERPROFILE", home);
            else if (string.IsNullOrWhiteSpace(environment.GetValueOrDefault("HOME")) && !string.IsNullOrWhiteSpace(home))
                environment["HOME"] = home;
            environment["SHELL"] = shell;
            if (!OperatingSystem.IsWindows()) environment["TERM"] = "xterm-256color";
            return environment;
        }

        internal bool TryAttach(out string snapshot)
        {
            lock (_gate)
            {
                snapshot = _recent.ToString();
                if (_disposed || Exited || _disconnectedAt is null) return false;
                _disconnectedAt = null;
                while (_output.Reader.TryRead(out _)) { }
                return true;
            }
        }

        internal void Detach()
        {
            lock (_gate)
                if (!_disposed && !Exited) _disconnectedAt = DateTimeOffset.UtcNow;
        }

        internal void Resize(int cols, int rows) => _pty.Resize((ushort)rows, (ushort)cols);

        internal Task WriteAsync(string data, CancellationToken token) =>
            Task.Run(() => _pty.Writer.Write(Encoding.UTF8.GetBytes(data)), token);

        internal async IAsyncEnumerable<string> ReadOutputAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            await foreach (var chunk in _output.Reader.ReadAllAsync(token)) yield return chunk;
        }

        private async Task PumpOutputAsync()
        {
            var bytes = new byte[4096];
            var chars = new char[4096];
            var decoder = Encoding.UTF8.GetDecoder();
            try
            {
                while (!_lifetime.IsCancellationRequested)
                {
                    var count = await Task.Run(() => _pty.Reader.Read(bytes, 0, bytes.Length), _lifetime.Token);
                    if (count <= 0) break;
                    var charCount = decoder.GetChars(bytes, 0, count, chars, 0, flush: false);
                    if (charCount == 0) continue;
                    var text = new string(chars, 0, charCount);
                    lock (_gate)
                    {
                        _recent.Append(text);
                        if (_recent.Length > BufferLimit) _recent.Remove(0, _recent.Length - BufferLimit);
                        if (_disconnectedAt is null) _output.Writer.TryWrite(text);
                    }
                }
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException) { }
            finally
            {
                _output.Writer.TryComplete();
                lock (_gate) Exited = true;
                _onExit(this);
            }
        }

        private async Task ExpireWhenDisconnectedAsync()
        {
            try
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), _lifetime.Token);
                    bool expire;
                    lock (_gate)
                        expire = !_disposed && _disconnectedAt is { } since &&
                            DateTimeOffset.UtcNow - since >= DisconnectedLifetime;
                    if (expire) { Dispose(); return; }
                }
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _lifetime.Cancel();
            }
            _pty.Dispose();
            _output.Writer.TryComplete();
            _lifetime.Dispose();
            Shells.TryRemove(new KeyValuePair<string, Shell>(Id, this));
        }
    }
}

internal interface IPtyBackend : IDisposable
{
    Stream Reader { get; }
    Stream Writer { get; }
    void Resize(ushort rows, ushort columns);
}

internal static class TerminalPlatform
{
    internal static bool IsSupported => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    internal static IPtyBackend Create(string shell, string cwd, Dictionary<string, string> environment)
    {
        if (OperatingSystem.IsLinux())
            return new UnixPtyBackend<LinuxPtySyscalls>(
                new PtySession<LinuxPtySyscalls>(shell, ["-i"], cwd, environment));
        if (OperatingSystem.IsMacOS())
            return new UnixPtyBackend<MacOSPtySyscalls>(
                new PtySession<MacOSPtySyscalls>(shell, ["-i"], cwd, environment));
        if (OperatingSystem.IsWindows())
            return new WindowsConPtyBackend(shell, cwd, environment);
        throw new PlatformNotSupportedException(
            $"Interactive terminals are not supported on {RuntimeInformation.OSDescription}. Use Linux, macOS, or Windows 10 version 1809 (build 17763) or later.");
    }
}

internal sealed class UnixPtyBackend<T> : IPtyBackend where T : IPtySyscalls<T>
{
    private readonly PtySession<T> _session;
    internal UnixPtyBackend(PtySession<T> session) => _session = session;
    public Stream Reader => _session.ReaderStream!;
    public Stream Writer => _session.WriterStream!;
    public void Resize(ushort rows, ushort columns) => _session.Resize(rows, columns);
    public void Dispose() => _session.Dispose();
}

/// <summary>Resolves PtySharp's Linux openpty import on distributions shipping libutil.so.1 only.</summary>
internal static class PtyNativeLibraryResolver
{
    private static int _installed;

    internal static void EnsureInitialized()
    {
        if (Interlocked.Exchange(ref _installed, 1) != 0) return;
        if (OperatingSystem.IsLinux())
            NativeLibrary.SetDllImportResolver(typeof(LinuxPtySyscalls).Assembly, Resolve);
    }

    private static IntPtr Resolve(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath) =>
        string.Equals(libraryName, "libutil", StringComparison.Ordinal)
            ? NativeLibrary.Load("libutil.so.1", assembly, searchPath)
            : IntPtr.Zero;
}

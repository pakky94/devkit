using System.Text;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Microsoft.AspNetCore.Mvc;

namespace Devkit.Remote;

internal static class WorkspaceFilesEndpoints
{
    private const int MaxEntries = 300;
    internal const int MaxFileBytes = 1024 * 1024;
    // JSON can encode one UTF-8 byte as a six-byte escape. Leave room for the paths and object.
    private const int MaxSaveRequestBytes = 6 * MaxFileBytes + 64 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/workspace-files", ListAsync);
        api.MapGet("/workspace-file", ReadAsync);
        api.MapPut("/workspace-file", WriteAsync)
            .WithMetadata(new RequestSizeLimitAttribute(MaxSaveRequestBytes));
    }

    private static async Task<IResult> ListAsync(string? workspacePath, string? directory, WorkspaceCatalog catalog, CancellationToken token)
    {
        var (root, error) = await WorkspaceDiffEndpoints.ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (error is not null) return error;
        var resolved = Resolve(root!, directory ?? "");
        if (resolved.Error is not null) return resolved.Error;
        if (!IsSupportedPlatform()) return UnsupportedPlatform();
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var windowsDirectory = WindowsWorkspaceFileSystem.OpenDirectory(root!, directory ?? "");
                if (windowsDirectory is null) return InvalidPath();
                var windowsEntries = await WindowsWorkspaceFileSystem.ListAsync(windowsDirectory, token);
                if (windowsEntries is null) return Results.Problem("Could not list this directory.", statusCode: 422);
                if (windowsEntries.Count > MaxEntries)
                    return Results.Conflict(new { error = "Directory contains too many entries; narrow the directory first." });
                return Results.Ok(new
                {
                    directory = directory ?? "",
                    entries = windowsEntries.OrderBy(item => item.IsDirectory ? 0 : 1)
                        .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(item => new FileEntry(item.Name, item.IsDirectory, item.Readable)).ToArray()
                });
            }
            using var handle = OpenDirectory(root!, directory ?? "");
            if (handle is null) return InvalidPath();
            var pinnedPath = HandlePath(handle);
            var entries = new DirectoryInfo(pinnedPath).EnumerateFileSystemInfos()
                .OrderBy(item => item is DirectoryInfo ? 0 : 1)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaxEntries + 1).ToArray();
            if (entries.Length > MaxEntries) return Results.Conflict(new { error = "Directory contains too many entries; narrow the directory first." });
            return Results.Ok(new { directory = directory ?? "", entries = entries.Select(item =>
            {
                var name = item.Name;
                var childDir = OpenDirectoryAt(handle, name);
                if (childDir is not null) { childDir.Dispose(); return new FileEntry(name, true, false); }
                using var childFile = OpenRegularFileAt(handle, name, OpenRead);
                return new FileEntry(name, false, childFile is not null);
            }).ToArray() });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Results.Problem("Could not list this directory.", statusCode: 422); }
    }

    private static async Task<IResult> ReadAsync(string? workspacePath, string? file, WorkspaceCatalog catalog, CancellationToken token)
    {
        var (root, error) = await WorkspaceDiffEndpoints.ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (error is not null) return error;
        var resolved = Resolve(root!, file);
        if (resolved.Error is not null) return resolved.Error;
        if (!IsSupportedPlatform()) return UnsupportedPlatform();
        try
        {
            using var handle = OperatingSystem.IsWindows()
                ? WindowsWorkspaceFileSystem.OpenRegularFile(root!, file!)
                : OpenRegularFile(root!, file!, OpenRead);
            if (handle is null) return InvalidPath();
            var bytes = await ReadBoundedAsync(handle, token);
            if (bytes is null) return Results.UnprocessableEntity(new { error = "File exceeds the 1 MiB text limit." });
            if (bytes.AsSpan().Contains((byte)0)) return Results.UnprocessableEntity(new { error = "File is binary." });
            return Results.Ok(new FileContent(file!, StrictUtf8.GetString(bytes)));
        }
        catch (DecoderFallbackException) { return Results.UnprocessableEntity(new { error = "File is not valid UTF-8 text." }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Results.Problem("Could not read this file.", statusCode: 422); }
    }

    private static async Task<IResult> WriteAsync(
        WriteRequest request, WorkspaceCatalog catalog, ILoggerFactory loggerFactory, CancellationToken token)
    {
        var (root, error) = await WorkspaceDiffEndpoints.ResolveWorkspacePathAsync(request.WorkspacePath, catalog, token);
        if (error is not null) return error;
        if (request.Content is null || Encoding.UTF8.GetByteCount(request.Content) > MaxFileBytes)
            return Results.Problem("Text content exceeds the 1 MiB file limit.", statusCode: 413);
        var resolved = Resolve(root!, request.File);
        if (resolved.Error is not null) return resolved.Error;
        if (!IsSupportedPlatform()) return UnsupportedPlatform();
        if (OperatingSystem.IsWindows())
            return await WriteWindowsAsync(root!, request, loggerFactory.CreateLogger("Devkit.Remote.WorkspaceFiles"), token);
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return UnsupportedPlatform();
        try
        {
            using var parent = OpenParent(root!, request.File!, out var leaf);
            if (parent is null || leaf is null) return InvalidPath();
            using var existingPath = OpenPathAt(parent, leaf);
            if (existingPath is not null && !IsRegularFile(existingPath))
                return Results.UnprocessableEntity(new { error = "Only regular text files can be replaced." });
            using var existing = existingPath is null ? null : OpenRegularFileAt(parent, leaf, OpenRead);
            if (existingPath is not null && existing is null)
                return Results.UnprocessableEntity(new { error = "File changed or could not be opened safely." });
            UnixFileMode? existingMode = null;
            if (existing is not null)
            {
                if (!TryGetMode(existing, out var modeBits))
                    return Results.UnprocessableEntity(new { error = "Could not inspect destination file type." });
                existingMode = (UnixFileMode)(modeBits & 0x0FFF);
                var old = await ReadBoundedAsync(existing, token);
                if (old is null) return Results.UnprocessableEntity(new { error = "File exceeds the 1 MiB text limit." });
                if (old.AsSpan().Contains((byte)0)) return Results.UnprocessableEntity(new { error = "File is binary." });
                try { _ = StrictUtf8.GetString(old); }
                catch (DecoderFallbackException) { return Results.UnprocessableEntity(new { error = "File is not valid UTF-8 text." }); }
            }
            else if (DirectoryExistsAt(parent, leaf)) return InvalidPath();
            var tempName = $".devkit-{Guid.NewGuid():N}.tmp";
            var bytes = StrictUtf8.GetBytes(request.Content);
            if (!await WriteAtomicAsync(parent, leaf, bytes, existingMode, token))
                return Results.Problem("Could not atomically replace this file.", statusCode: 422);
            return Results.NoContent();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Results.Problem("Could not save this file.", statusCode: 422); }
    }

    private static async Task<IResult> WriteWindowsAsync(
        string root, WriteRequest request, ILogger logger, CancellationToken token)
    {
        try
        {
            using var parent = WindowsWorkspaceFileSystem.OpenParent(root, request.File!, out var leaf);
            if (parent is null || leaf is null) return InvalidPath();
            // Windows requires the destination's inspection handles to be closed before replacement.
            using (var existingPath = WindowsWorkspaceFileSystem.OpenPathAt(parent, leaf))
            {
                if (existingPath is not null)
                {
                    if (!WindowsWorkspaceFileSystem.IsRegularFile(existingPath))
                        return Results.UnprocessableEntity(new { error = "Only regular text files can be replaced." });
                    using var existing = WindowsWorkspaceFileSystem.OpenRegularFileAt(parent, leaf);
                    if (existing is null)
                        return Results.UnprocessableEntity(new { error = "File changed or could not be opened safely." });
                    var old = await ReadBoundedAsync(existing, token);
                    if (old is null) return Results.UnprocessableEntity(new { error = "File exceeds the 1 MiB text limit." });
                    if (old.AsSpan().Contains((byte)0)) return Results.UnprocessableEntity(new { error = "File is binary." });
                    try { _ = StrictUtf8.GetString(old); }
                    catch (DecoderFallbackException) { return Results.UnprocessableEntity(new { error = "File is not valid UTF-8 text." }); }
                }
                else if (WindowsWorkspaceFileSystem.DirectoryExistsAt(parent, leaf)) return InvalidPath();
            }

            var bytes = StrictUtf8.GetBytes(request.Content!);
            if (!await WindowsWorkspaceFileSystem.WriteAtomicAsync(parent, leaf, bytes, token))
                return Results.Problem("Could not atomically replace this file.", statusCode: 422);
            return Results.NoContent();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Secure Windows workspace file save failed for {File}", request.File);
            return Results.Problem("Could not save this file.", statusCode: 422);
        }
    }

    private static (string? Path, IResult? Error) Resolve(string root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) && relative != "") return (null, InvalidPath());
        if (relative?.Length > 4096 || Path.IsPathRooted(relative ?? "")) return (null, InvalidPath());
        if (relative?.Split('/', StringSplitOptions.None).Any(part => part is "." or "..") == true)
            return (null, InvalidPath());
        if (OperatingSystem.IsWindows() && !WindowsWorkspaceFileSystem.ValidRelativePath(relative ?? ""))
            return (null, InvalidPath());
        try
        {
            var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(root, relative ?? ""));
            if (!full.StartsWith(fullRoot, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) &&
                !string.Equals(full, fullRoot.TrimEnd(Path.DirectorySeparatorChar), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                return (null, InvalidPath());
            return (full, null);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return (null, InvalidPath()); }
    }

    internal static async Task<byte[]?> ReadBoundedAsync(SafeFileHandle handle, CancellationToken token)
    {
        await using var stream = new FileStream(handle, FileAccess.Read, 8192, isAsync: false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var count = await stream.ReadAsync(chunk, token);
            if (count == 0) return buffer.ToArray();
            if (buffer.Length + count > MaxFileBytes) return null;
            buffer.Write(chunk, 0, count);
        }
    }

    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    internal static async Task<bool> WriteAtomicAsync(
        SafeFileHandle parent, string leaf, byte[] bytes, UnixFileMode? existingMode, CancellationToken token)
    {
        var tempName = $".devkit-{Guid.NewGuid():N}.tmp";
        using var temp = OpenRegularFileAt(parent, tempName, OpenWriteExclusive, 0x1B6);
        if (temp is null) return false;
        var renamed = false;
        try
        {
            using (var streamHandle = new SafeFileHandle(temp.DangerousGetHandle(), ownsHandle: false))
            await using (var stream = new FileStream(streamHandle, FileAccess.Write, 8192, isAsync: false))
            {
                await stream.WriteAsync(bytes, token);
                await stream.FlushAsync(token);
                stream.Flush(flushToDisk: true);
            }
            if (existingMode is { } mode)
                File.SetUnixFileMode(HandlePath(temp), mode);
            if (RenameAt(parent, tempName, leaf) != 0) return false;
            renamed = true;
            return true;
        }
        finally
        {
            if (!renamed)
            {
                try { UnlinkAt(parent, tempName); }
                catch { /* Cleanup must never mask the write, flush, mode, or rename failure. */ }
            }
        }
    }

    private static SafeFileHandle? OpenRegularFile(string root, string relative, int flags)
    {
        using var parent = OpenParent(root, relative, out var leaf);
        return parent is null || leaf is null ? null : OpenRegularFileAt(parent, leaf, flags);
    }

    private static SafeFileHandle? OpenDirectory(string root, string relative)
    {
        var current = OpenRoot(root);
        if (current is null) return null;
        if (relative.Length == 0) return current;
        foreach (var part in relative.Split('/'))
        {
            var next = OpenDirectoryAt(current, part);
            current.Dispose();
            if (next is null) return null;
            current = next;
        }
        return current;
    }

    private static SafeFileHandle? OpenParent(string root, string relative, out string? leaf)
    {
        leaf = null;
        var parts = relative.Split('/');
        if (parts.Length == 0 || parts.Any(part => part is "" or "." or "..")) return null;
        leaf = parts[^1];
        return OpenDirectory(root, string.Join('/', parts[..^1]));
    }
    private static SafeFileHandle? OpenRoot(string root) => OpenAt(AtCurrentDirectory, Path.GetFullPath(root), OpenRead | OpenDirectoryFlag | OpenNoFollow, 0);
    private static SafeFileHandle? OpenDirectoryAt(SafeFileHandle parent, string name) => OpenAt(parent.DangerousGetHandle().ToInt32(), name, OpenRead | OpenDirectoryFlag | OpenNoFollow, 0);
    private static SafeFileHandle? OpenPathAt(SafeFileHandle parent, string name) =>
        OpenAt(parent.DangerousGetHandle().ToInt32(), name, OpenPath | OpenNoFollow | OpenNonBlock, 0);
    private static SafeFileHandle? OpenRegularFileAt(SafeFileHandle parent, string name, int flags, uint mode = 0)
    {
        var handle = OpenAt(parent.DangerousGetHandle().ToInt32(), name, flags | OpenNoFollow | OpenNonBlock, mode);
        if (handle is null) return null;
        if (IsRegularFile(handle)) return handle;
        handle.Dispose();
        return null;
    }
    private static bool IsRegularFile(SafeFileHandle handle) =>
        TryGetMode(handle, out var mode) && (mode & FileTypeMask) == RegularFileType;
    private static bool TryGetMode(SafeFileHandle handle, out ushort mode)
    {
        var buffer = Marshal.AllocHGlobal(256);
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                if (fstat(handle.DangerousGetHandle().ToInt32(), buffer) != 0)
                {
                    mode = 0;
                    return false;
                }
                mode = unchecked((ushort)Marshal.ReadInt16(buffer, 4));
                return true;
            }
            if (statx(handle.DangerousGetHandle().ToInt32(), "", AtEmptyPath, StatxType, buffer) != 0)
            {
                mode = 0;
                return false;
            }
            mode = unchecked((ushort)Marshal.ReadInt16(buffer, StatxModeOffset));
            return true;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    private static bool DirectoryExistsAt(SafeFileHandle parent, string name) => OpenDirectoryAt(parent, name) is { } handle && DisposeTrue(handle);
    private static bool DisposeTrue(SafeFileHandle handle) { handle.Dispose(); return true; }
    private static SafeFileHandle? OpenAt(int dirfd, string path, int flags, uint mode)
    {
        var fd = openat(dirfd, path, OperatingSystem.IsMacOS() ? ToMacFlags(flags) : flags, mode);
        return fd < 0 ? null : new SafeFileHandle((IntPtr)fd, ownsHandle: true);
    }
    private static string HandlePath(SafeFileHandle handle) =>
        $"{(OperatingSystem.IsMacOS() ? "/dev/fd" : "/proc/self/fd")}/{handle.DangerousGetHandle().ToInt32()}";
    private static int ToMacFlags(int flags)
    {
        // Darwin: O_RDONLY=0, O_WRONLY=1, O_CREAT=0x200, O_EXCL=0x800,
        // O_NONBLOCK=4, O_DIRECTORY=0x100000, O_NOFOLLOW=0x100.
        var result = flags & 3;
        if ((flags & 0x40) != 0) result |= 0x200;
        if ((flags & 0x80) != 0) result |= 0x800;
        if ((flags & OpenDirectoryFlag) != 0) result |= 0x100000;
        if ((flags & OpenNoFollow) != 0) result |= 0x100;
        if ((flags & OpenNonBlock) != 0) result |= 4;
        // Darwin's O_SYMLINK opens the link itself, which is the closest
        // equivalent to Linux O_PATH for handle-relative type inspection.
        if ((flags & OpenPath) != 0) result |= 0x200000;
        return result;
    }
    private static int RenameAt(SafeFileHandle parent, string oldPath, string newPath) => renameat(parent.DangerousGetHandle().ToInt32(), oldPath, parent.DangerousGetHandle().ToInt32(), newPath);
    private static void UnlinkAt(SafeFileHandle parent, string path) => _ = unlinkat(parent.DangerousGetHandle().ToInt32(), path, 0);
    private const int AtCurrentDirectory = -100, OpenRead = 0, OpenWriteExclusive = 1 | 0x40 | 0x80,
        OpenDirectoryFlag = 0x10000, OpenNoFollow = 0x20000, OpenNonBlock = 0x800, OpenPath = 0x200000,
        AtEmptyPath = 0x1000, FileTypeMask = 0xF000, RegularFileType = 0x8000, StatxType = 0x1, StatxModeOffset = 28;
    [DllImport("libc", SetLastError = true, EntryPoint = "openat")] private static extern int openat(int dirfd, string pathname, int flags, uint mode);
    [DllImport("libc", SetLastError = true, EntryPoint = "statx")] private static extern int statx(int dirfd, string pathname, int flags, uint mask, IntPtr statxbuf);
    [DllImport("libc", SetLastError = true, EntryPoint = "fstat")] private static extern int fstat(int fd, IntPtr statbuf);
    [DllImport("libc", SetLastError = true, EntryPoint = "renameat")] private static extern int renameat(int olddirfd, string oldpath, int newdirfd, string newpath);
    [DllImport("libc", SetLastError = true, EntryPoint = "unlinkat")] private static extern int unlinkat(int dirfd, string pathname, int flags);

    private static IResult InvalidPath() => Results.BadRequest(new { error = "Path must stay within the workspace and must not traverse symlinks." });
    private static bool IsSupportedPlatform() => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();
    private static IResult UnsupportedPlatform() => Results.Problem("Secure handle-relative workspace file operations are not supported on this platform.", statusCode: 501);
    private sealed record FileEntry(string Name, bool IsDirectory, bool Readable);
    private sealed record FileContent(string File, string Content);
    internal sealed record WriteRequest(string? WorkspacePath, string? File, string? Content);
}

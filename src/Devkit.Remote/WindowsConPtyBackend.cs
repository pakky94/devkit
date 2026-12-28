using System.ComponentModel;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Devkit.Remote;

/// <summary>Windows ConPTY backend. Requires Windows 10 version 1809 (build 17763) or newer.</summary>
internal sealed class WindowsConPtyBackend : IPtyBackend
{
    private const int ProcThreadAttributePseudoConsole = 0x00020016;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private readonly object _gate = new();
    private IntPtr _pseudoConsole;
    private IntPtr _process;
    private FileStream? _reader;
    private FileStream? _writer;
    private bool _disposed;

    internal WindowsConPtyBackend(string shell, string cwd, IReadOnlyDictionary<string, string> environment)
    {
        IntPtr inputRead = IntPtr.Zero, inputWrite = IntPtr.Zero;
        IntPtr outputRead = IntPtr.Zero, outputWrite = IntPtr.Zero;
        IntPtr attributeList = IntPtr.Zero;
        IntPtr commandLine = IntPtr.Zero;
        IntPtr environmentBlock = IntPtr.Zero;
        var attributeListInitialized = false;
        try
        {
            Check(CreatePipe(out inputRead, out inputWrite, IntPtr.Zero, 0));
            Check(CreatePipe(out outputRead, out outputWrite, IntPtr.Zero, 0));
            Check(CreatePseudoConsole(new Coord(24, 80), inputRead, outputWrite, 0, out _pseudoConsole));
            CloseHandle(inputRead); inputRead = IntPtr.Zero;
            CloseHandle(outputWrite); outputWrite = IntPtr.Zero;

            nuint attributeBytes = 0;
            _ = InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attributeBytes);
            attributeList = Marshal.AllocHGlobal(checked((int)attributeBytes));
            Check(InitializeProcThreadAttributeList(attributeList, 1, 0, ref attributeBytes));
            attributeListInitialized = true;
            var pseudoConsolePointer = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(pseudoConsolePointer, _pseudoConsole);
                Check(UpdateProcThreadAttribute(
                    attributeList, 0, (IntPtr)ProcThreadAttributePseudoConsole,
                    pseudoConsolePointer, (nuint)IntPtr.Size, IntPtr.Zero, IntPtr.Zero));
            }
            finally { Marshal.FreeHGlobal(pseudoConsolePointer); }

            var startup = new StartupInfoEx
            {
                StartupInfo = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(),
                    Flags = 0
                },
                AttributeList = attributeList
            };
            commandLine = Marshal.StringToHGlobalUni(QuoteWindowsArgument(shell));
            environmentBlock = AllocateEnvironmentBlock(BuildEnvironmentBlock(environment));
            var startupPtr = Marshal.AllocHGlobal(Marshal.SizeOf<StartupInfoEx>());
            try
            {
                Marshal.StructureToPtr(startup, startupPtr, false);
                var processInfo = new ProcessInformation();
                Check(CreateProcess(
                    shell, commandLine, IntPtr.Zero, IntPtr.Zero, false,
                    ExtendedStartupInfoPresent | CreateUnicodeEnvironment,
                    environmentBlock, cwd, startupPtr, out processInfo));
                _process = processInfo.Process;
                CloseHandle(processInfo.Thread);
                var processHandle = _process;
                _ = Task.Run(() => MonitorProcessExit(processHandle));
            }
            finally { Marshal.FreeHGlobal(startupPtr); }

            _reader = new FileStream(new SafeFileHandle(outputRead, ownsHandle: true), FileAccess.Read, 4096, isAsync: false);
            outputRead = IntPtr.Zero;
            _writer = new FileStream(new SafeFileHandle(inputWrite, ownsHandle: true), FileAccess.Write, 4096, isAsync: false);
            inputWrite = IntPtr.Zero;
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            if (inputRead != IntPtr.Zero) CloseHandle(inputRead);
            if (inputWrite != IntPtr.Zero) CloseHandle(inputWrite);
            if (outputRead != IntPtr.Zero) CloseHandle(outputRead);
            if (outputWrite != IntPtr.Zero) CloseHandle(outputWrite);
            if (attributeListInitialized)
            {
                DeleteProcThreadAttributeList(attributeList);
            }
            if (attributeList != IntPtr.Zero) Marshal.FreeHGlobal(attributeList);
            if (commandLine != IntPtr.Zero) Marshal.FreeHGlobal(commandLine);
            if (environmentBlock != IntPtr.Zero) Marshal.FreeHGlobal(environmentBlock);
        }
    }

    public Stream Reader => _reader ?? throw new ObjectDisposedException(nameof(WindowsConPtyBackend));
    public Stream Writer => _writer ?? throw new ObjectDisposedException(nameof(WindowsConPtyBackend));

    public void Resize(ushort rows, ushort columns)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Check(ResizePseudoConsole(_pseudoConsole, new Coord((short)columns, (short)rows)));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_process != IntPtr.Zero)
            {
                if (WaitForSingleObject(_process, 0) == WaitTimeout)
                {
                    _ = TerminateProcess(_process, 1);
                    _ = WaitForSingleObject(_process, 2000);
                }
                CloseHandle(_process);
                _process = IntPtr.Zero;
            }
            if (_pseudoConsole != IntPtr.Zero)
            {
                ClosePseudoConsole(_pseudoConsole);
                _pseudoConsole = IntPtr.Zero;
            }
            _reader?.Dispose();
            _writer?.Dispose();
            _reader = null;
            _writer = null;
        }
    }

    private void MonitorProcessExit(IntPtr process)
    {
        _ = WaitForSingleObject(process, uint.MaxValue);
        lock (_gate)
        {
            if (_disposed || _process != process) return;
            CloseHandle(_process);
            _process = IntPtr.Zero;
            if (_pseudoConsole != IntPtr.Zero)
            {
                ClosePseudoConsole(_pseudoConsole);
                _pseudoConsole = IntPtr.Zero;
            }
        }
    }

    private static string QuoteWindowsArgument(string value)
    {
        // The shell path is the sole argument passed to CreateProcess. Quote it using the
        // Windows command-line escaping rules; user terminal input is sent only to the PTY.
        if (value.Length == 0) return "\"\"";
        if (!value.Any(char.IsWhiteSpace) && !value.Contains('"')) return value;
        var result = new System.Text.StringBuilder("\"");
        var slashes = 0;
        foreach (var character in value)
        {
            if (character == '\\') { slashes++; continue; }
            if (character == '"')
            {
                result.Append('\\', slashes * 2 + 1).Append('"');
                slashes = 0;
                continue;
            }
            result.Append('\\', slashes).Append(character);
            slashes = 0;
        }
        result.Append('\\', slashes * 2).Append('"');
        return result.ToString();
    }

    internal static string BuildEnvironmentBlock(IReadOnlyDictionary<string, string> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var entries = environment
            .Select(pair =>
            {
                if (string.IsNullOrEmpty(pair.Key) || pair.Key.Contains('\0') || pair.Value.Contains('\0') ||
                    (pair.Key.Contains('=') && !(pair.Key[0] == '=' && pair.Key.IndexOf('=', 1) < 0)))
                    throw new ArgumentException("Environment variable names and values must be valid Windows environment entries.", nameof(environment));
                return pair;
            })
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => $"{pair.Key}={pair.Value}");

        return string.Join('\0', entries) + "\0\0";
    }

    private static IntPtr AllocateEnvironmentBlock(string block)
    {
        var bytes = Encoding.Unicode.GetBytes(block);
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            return pointer;
        }
        catch
        {
            Marshal.FreeHGlobal(pointer);
            throw;
        }
    }

    private static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void Check(int hresult)
    {
        if (hresult < 0) Marshal.ThrowExceptionForHR(hresult);
    }

    private const uint WaitTimeout = 0x00000102;

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Coord(short x, short y) { public readonly short X = x; public readonly short Y = y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2;
        public IntPtr Reserved2Pointer, StdInput, StdOutput, StdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx { public StartupInfo StartupInfo; public IntPtr AttributeList; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out IntPtr readPipe, out IntPtr writePipe, IntPtr attributes, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int CreatePseudoConsole(Coord size, IntPtr input, IntPtr output, uint flags, out IntPtr pseudoConsole);
    [DllImport("kernel32.dll")]
    private static extern void ClosePseudoConsole(IntPtr pseudoConsole);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int ResizePseudoConsole(IntPtr pseudoConsole, Coord size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref nuint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, nuint size, IntPtr previous, IntPtr returned);
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateProcessW")]
    private static extern bool CreateProcess(string application, IntPtr commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        bool inheritHandles, uint creationFlags, IntPtr environment, string currentDirectory, IntPtr startupInfo, out ProcessInformation processInformation);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
}

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Devkit.Remote;

/// <summary>
/// Windows file operations rooted at NT directory handles. Every untrusted path component is
/// opened with RootDirectory set to its already-open parent; no full-path check/open sequence is
/// used for workspace descendants.
/// </summary>
internal static class WindowsWorkspaceFileSystem
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileReadAttributes = 0x80;
    private const uint FileAddFile = 0x2;
    private const uint FileDeleteChild = 0x40;
    private const uint FileDelete = 0x00010000;
    private const uint FileTraverse = 0x20;
    private const uint Synchronize = 0x00100000;
    private const uint ShareAll = 1 | 2 | 4;
    private const uint OpenExisting = 3;
    private const uint FileOpen = 1;
    private const uint FileCreate = 2;
    private const uint FileDirectoryFile = 0x1;
    private const uint FileNonDirectoryFile = 0x40;
    private const uint FileSynchronousIoNonAlert = 0x20;
    private const uint FileOpenForBackupIntent = 0x4000;
    private const uint FileOpenReparsePoint = 0x00200000;
    private const uint ObjCaseInsensitive = 0x40;
    private const uint ObjDontReparse = 0x1000;
    private const uint AttributeDirectory = 0x10;
    private const uint AttributeReparsePoint = 0x400;
    private const uint AttributeDevice = 0x40;
    private const int FileIdBothDirectoryInfo = 10;
    private const int FileIdBothDirectoryRestartInfo = 11;
    private const int FileRenameInformation = 10;
    private const int FileDispositionInformation = 13;
    private const int ErrorNoMoreFiles = 18;
    private const int StatusNoMoreFiles = unchecked((int)0x80000006);

    internal static SafeFileHandle? OpenDirectory(string root, string relative, bool forWrite = false)
    {
        var current = OpenRoot(root);
        if (current is null) return null;
        if (relative.Length == 0)
        {
            if (!forWrite) return current;
            current.Dispose();
            return OpenRoot(root, forWrite: true);
        }
        var parts = relative.Split('/');
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            if (!ValidName(part)) { current.Dispose(); return null; }
            var next = OpenDirectoryAt(current, part, forWrite && index == parts.Length - 1);
            current.Dispose();
            if (next is null) return null;
            current = next;
        }
        return current;
    }

    internal static SafeFileHandle? OpenParent(string root, string relative, out string? leaf)
    {
        leaf = null;
        var parts = relative.Split('/');
        if (parts.Length == 0 || parts.Any(part => !ValidName(part))) return null;
        leaf = parts[^1];
        return OpenDirectory(root, string.Join('/', parts[..^1]), forWrite: true);
    }

    internal static SafeFileHandle? OpenRegularFile(string root, string relative)
    {
        using var parent = OpenParent(root, relative, out var leaf);
        return parent is null || leaf is null ? null : OpenRegularFileAt(parent, leaf);
    }

    internal static bool ValidRelativePath(string relative) =>
        relative.Length == 0 || relative.Split('/').All(ValidName);

    internal static SafeFileHandle? OpenDirectoryAt(SafeFileHandle parent, string name, bool forWrite = false)
    {
        var handle = OpenRelative(parent, name, GenericRead | FileReadAttributes | FileTraverse |
            (forWrite ? FileAddFile | FileDeleteChild : 0) | Synchronize,
            FileDirectoryFile | FileOpenReparsePoint | FileSynchronousIoNonAlert | FileOpenForBackupIntent,
            FileOpen, ObjDontReparse);
        if (handle is null) return null;
        if (GetAttributes(handle, out var attributes) &&
            (attributes & (AttributeDirectory | AttributeReparsePoint | AttributeDevice)) == AttributeDirectory)
            return handle;
        handle.Dispose();
        return null;
    }

    internal static SafeFileHandle? OpenRegularFileAt(SafeFileHandle parent, string name)
    {
        var handle = OpenRelative(parent, name, GenericRead | FileReadAttributes | Synchronize,
            FileNonDirectoryFile | FileOpenReparsePoint | FileSynchronousIoNonAlert | FileOpenForBackupIntent,
            FileOpen, ObjDontReparse);
        if (handle is null) return null;
        if (GetAttributes(handle, out var attributes) &&
            (attributes & (AttributeDirectory | AttributeReparsePoint | AttributeDevice)) == 0)
            return handle;
        handle.Dispose();
        return null;
    }

    // Opens the final object itself, including a reparse point, for safe type inspection.
    internal static SafeFileHandle? OpenPathAt(SafeFileHandle parent, string name) =>
        OpenRelative(parent, name, FileReadAttributes | Synchronize,
            FileOpenReparsePoint | FileSynchronousIoNonAlert | FileOpenForBackupIntent,
            FileOpen, 0);

    internal static bool IsRegularFile(SafeFileHandle handle) =>
        GetAttributes(handle, out var attributes) &&
        (attributes & (AttributeDirectory | AttributeReparsePoint | AttributeDevice)) == 0;

    internal static bool DirectoryExistsAt(SafeFileHandle parent, string name)
    {
        using var handle = OpenPathAt(parent, name);
        return handle is not null && GetAttributes(handle, out var attributes) &&
            (attributes & AttributeDirectory) != 0;
    }

    internal static Task<IReadOnlyList<(string Name, bool IsDirectory, bool Readable)>?> ListAsync(
        SafeFileHandle directory, CancellationToken token)
    {
        var results = new List<(string, bool, bool)>();
        var buffer = Marshal.AllocHGlobal(64 * 1024);
        try
        {
            var restart = true;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!GetFileInformationByHandleEx(directory,
                        restart ? FileIdBothDirectoryRestartInfo : FileIdBothDirectoryInfo,
                        buffer, 64 * 1024))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreFiles) break;
                    return Task.FromResult<IReadOnlyList<(string, bool, bool)>?>(null);
                }
                restart = false;
                var offset = 0;
                do
                {
                    var next = Marshal.ReadInt32(buffer, offset);
                    var attributes = unchecked((uint)Marshal.ReadInt32(buffer, offset + 56));
                    var nameLength = Marshal.ReadInt32(buffer, offset + 60);
                    if (nameLength < 0 || nameLength % 2 != 0 || nameLength > 32760 * 2)
                        return Task.FromResult<IReadOnlyList<(string, bool, bool)>?>(null);
                    var name = Marshal.PtrToStringUni(IntPtr.Add(buffer, offset + 104), nameLength / 2);
                    if (name is not "." and not ".." && name is not null)
                    {
                        var isDirectory = (attributes & AttributeDirectory) != 0;
                        var opened = !isDirectory && (attributes & (AttributeReparsePoint | AttributeDevice)) == 0
                            ? OpenRegularFileAt(directory, name) : null;
                        var isReadable = opened is not null;
                        opened?.Dispose();
                        results.Add((name, isDirectory, isReadable));
                        if (results.Count > 300)
                            return Task.FromResult<IReadOnlyList<(string, bool, bool)>?>(results);
                    }
                    if (next == 0) break;
                    if (next < 104 || offset + next >= 64 * 1024)
                        return Task.FromResult<IReadOnlyList<(string, bool, bool)>?>(null);
                    offset += next;
                } while (true);
            }
            return Task.FromResult<IReadOnlyList<(string, bool, bool)>?>(results);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal static async Task<bool> WriteAtomicAsync(
        SafeFileHandle parent, string leaf, byte[] bytes, CancellationToken token)
    {
        var name = $".devkit-{Guid.NewGuid():N}.tmp";
        using var temp = OpenRelative(parent, name,
            GenericRead | GenericWrite | FileReadAttributes | FileDelete | Synchronize,
            FileNonDirectoryFile | FileOpenReparsePoint | FileSynchronousIoNonAlert | FileOpenForBackupIntent,
            FileCreate, ObjDontReparse, out var openStatus);
        if (temp is null)
            throw new IOException($"Could not create the atomic replacement file (NTSTATUS 0x{openStatus:X8}).");
        if (!IsRegularFile(temp)) return false;
        var renamed = false;
        try
        {
            using (var streamHandle = new SafeFileHandle(temp.DangerousGetHandle(), ownsHandle: false))
            await using (var stream = new FileStream(streamHandle, FileAccess.Write, 8192, isAsync: false))
            {
                await stream.WriteAsync(bytes, token);
                await stream.FlushAsync(token);
                if (!FlushFileBuffers(temp)) return false;
            }
            if (!RenameRelative(temp, parent, leaf, replace: true, out var renameStatus))
                throw new IOException($"Could not atomically rename the replacement file (NTSTATUS 0x{renameStatus:X8}).");
            renamed = true;
            return true;
        }
        finally
        {
            if (!renamed) _ = MarkDelete(temp);
        }
    }

    private static SafeFileHandle? OpenRoot(string root, bool forWrite = false)
    {
        var path = Path.GetFullPath(root);
        var anchorPath = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(anchorPath)) return null;
        var handle = CreateFileW(anchorPath, FileReadAttributes | GenericRead | FileTraverse |
            (forWrite && path.Length == anchorPath.Length ? FileAddFile | FileDeleteChild : 0) | Synchronize, ShareAll,
            IntPtr.Zero, OpenExisting, 0x02000000 | 0x00200000, IntPtr.Zero); // BACKUP_SEMANTICS | OPEN_REPARSE_POINT
        if (handle.IsInvalid) { handle.Dispose(); return null; }
        if (GetAttributes(handle, out var attributes) &&
            (attributes & (AttributeDirectory | AttributeReparsePoint | AttributeDevice)) == AttributeDirectory)
        {
            var relative = path[anchorPath.Length..].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (relative.Length == 0) return handle;
            var components = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            for (var index = 0; index < components.Length; index++)
            {
                var next = OpenDirectoryAt(handle, components[index],
                    forWrite && index == components.Length - 1);
                handle.Dispose();
                if (next is null) return null;
                handle = next;
            }
            return handle;
        }
        handle.Dispose();
        return null;
    }

    private static SafeFileHandle? OpenRelative(SafeFileHandle parent, string name, uint access,
        uint options, uint disposition, uint objectAttributes) =>
        OpenRelative(parent, name, access, options, disposition, objectAttributes, out _);

    private static SafeFileHandle? OpenRelative(SafeFileHandle parent, string name, uint access,
        uint options, uint disposition, uint objectAttributes, out int status)
    {
        status = 0;
        if (!ValidName(name)) return null;
        var nameBytes = Encoding.Unicode.GetBytes(name);
        var unicodeName = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        var namePointer = Marshal.AllocHGlobal(nameBytes.Length);
        try
        {
            Marshal.Copy(nameBytes, 0, namePointer, nameBytes.Length);
            Marshal.StructureToPtr(new UnicodeString
            {
                Length = checked((ushort)nameBytes.Length),
                MaximumLength = checked((ushort)nameBytes.Length),
                Buffer = namePointer
            }, unicodeName, false);
            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(),
                RootDirectory = parent.DangerousGetHandle(),
                ObjectName = unicodeName,
                Attributes = ObjCaseInsensitive | objectAttributes
            };
            status = NtCreateFile(out var result, access, ref attributes, out _,
                IntPtr.Zero, 0, ShareAll, disposition, options, IntPtr.Zero, 0);
            return status < 0 ? null : new SafeFileHandle(result, ownsHandle: true);
        }
        finally
        {
            Marshal.FreeHGlobal(namePointer);
            Marshal.FreeHGlobal(unicodeName);
        }
    }

    private static bool GetAttributes(SafeFileHandle handle, out uint attributes)
    {
        var buffer = Marshal.AllocHGlobal(8);
        try
        {
            if (!GetFileInformationByHandleEx(handle, 9, buffer, 8))
            {
                attributes = 0;
                return false;
            }
            attributes = unchecked((uint)Marshal.ReadInt32(buffer));
            return true;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static bool RenameRelative(
        SafeFileHandle source, SafeFileHandle parent, string leaf, bool replace, out int status)
    {
        status = 0;
        if (!ValidName(leaf)) return false;
        var name = Encoding.Unicode.GetBytes(leaf);
        var nameOffset = IntPtr.Size == 8 ? 20 : 12;
        var buffer = Marshal.AllocHGlobal(nameOffset + name.Length);
        try
        {
            for (var index = 0; index < nameOffset + name.Length; index++) Marshal.WriteByte(buffer, index, 0);
            Marshal.WriteByte(buffer, 0, replace ? (byte)1 : (byte)0);
            var rootOffset = IntPtr.Size == 8 ? 8 : 4;
            var lengthOffset = IntPtr.Size == 8 ? 16 : 8;
            Marshal.WriteIntPtr(buffer, rootOffset, parent.DangerousGetHandle());
            Marshal.WriteInt32(buffer, lengthOffset, name.Length);
            Marshal.Copy(name, 0, IntPtr.Add(buffer, nameOffset), name.Length);
            status = NtSetInformationFile(source, out _, buffer, checked((uint)(nameOffset + name.Length)),
                FileRenameInformation);
            return status >= 0;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static bool MarkDelete(SafeFileHandle handle)
    {
        var buffer = Marshal.AllocHGlobal(1);
        try
        {
            Marshal.WriteByte(buffer, 1);
            return NtSetInformationFile(handle, out _, buffer, 1, FileDispositionInformation) >= 0;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static bool ValidName(string name)
    {
        if (string.IsNullOrEmpty(name) || name is "." or ".." || name.Length > 255 ||
            name.EndsWith(' ') || name.EndsWith('.') || name.Any(ch =>
                ch < 32 || ch is '/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*' or '\0'))
            return false;
        var stem = name.Split('.')[0].TrimEnd(' ', '.');
        return !stem.Equals("CON", StringComparison.OrdinalIgnoreCase) &&
            !stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) &&
            !stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) &&
            !stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) &&
            !stem.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) &&
            !stem.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase) &&
            !new[] { "¹", "²", "³" }.Any(suffix =>
                stem.Equals($"COM{suffix}", StringComparison.OrdinalIgnoreCase) ||
                stem.Equals($"LPT{suffix}", StringComparison.OrdinalIgnoreCase)) &&
            !Enumerable.Range(1, 9).Any(i => stem.Equals($"COM{i}", StringComparison.OrdinalIgnoreCase) ||
                                               stem.Equals($"LPT{i}", StringComparison.OrdinalIgnoreCase));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString { public ushort Length; public ushort MaximumLength; public IntPtr Buffer; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length; public IntPtr RootDirectory; public IntPtr ObjectName; public uint Attributes;
        public IntPtr SecurityDescriptor; public IntPtr SecurityQualityOfService;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock { public IntPtr Status; public IntPtr Information; }

    [DllImport("ntdll.dll")] private static extern int NtCreateFile(out IntPtr fileHandle, uint desiredAccess,
        ref ObjectAttributes objectAttributes, out IoStatusBlock ioStatusBlock, IntPtr allocationSize,
        uint fileAttributes, uint shareAccess, uint createDisposition, uint createOptions,
        IntPtr eaBuffer, uint eaLength);
    [DllImport("ntdll.dll")] private static extern int NtSetInformationFile(SafeFileHandle fileHandle,
        out IoStatusBlock ioStatusBlock, IntPtr fileInformation, uint length, int fileInformationClass);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle fileHandle, int fileInformationClass,
        IntPtr fileInformation, int bufferSize);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FlushFileBuffers(SafeFileHandle handle);
}

using System.Text;
using Devkit.Remote;
using PtySharp;
using PtySharp.Linux;

namespace Devkit.Remote.Tests;

public sealed class RemotePtyTests
{
    [Fact]
    public async Task LinuxPtyResizeIsReflectedByForegroundProcess()
    {
        if (!OperatingSystem.IsLinux()) return;

        PtyNativeLibraryResolver.EnsureInitialized();
        using var pty = new PtySession<LinuxPtySyscalls>(
            "/bin/bash", ["--noprofile", "--norc", "-c", "sleep 0.1; stty size"],
            Environment.CurrentDirectory, rows: 24, columns: 80);
        pty.Resize(41, 123);

        var buffer = new byte[256];
        using var output = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!timeout.IsCancellationRequested)
        {
            var count = await Task.Run(() => pty.ReaderStream!.Read(buffer, 0, buffer.Length), timeout.Token);
            if (count <= 0) break;
            output.Write(buffer, 0, count);
            if (Encoding.UTF8.GetString(output.ToArray()).Contains("41 123", StringComparison.Ordinal)) break;
        }

        Assert.Contains("41 123", Encoding.UTF8.GetString(output.ToArray()), StringComparison.Ordinal);
    }
}

using System.Collections;
using System.Runtime.InteropServices;
using Velopack.Locators;

namespace FwLiteMaui;

/// <summary>
/// Velopack starts UpdateMac with Process.Start, which .NET on Mac Catalyst refuses with ENOTSUP
/// ("Operation not supported") without asking macOS. macOS itself allows it, so call posix_spawn directly.
/// </summary>
internal sealed class PosixSpawnProcessImpl : IProcessImpl
{
    public string GetCurrentProcessPath() =>
        Path.GetFullPath(Environment.ProcessPath ?? throw new InvalidOperationException("No process path"));

    public uint GetCurrentProcessId() => (uint)Environment.ProcessId;

    public void Exit(int exitCode) => Environment.Exit(exitCode);

    //workDir is ignored: posix_spawn has no working directory, and Velopack passes UpdateMac absolute paths
    public void StartProcess(string exePath, IEnumerable<string> args, string? workDir, bool showWindow)
    {
        string[] argv = [exePath, ..args];
        var envp = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Select(e => $"{e.Key}={e.Value}").ToArray();
        var argvPtrs = ToNullTerminated(argv);
        var envpPtrs = ToNullTerminated(envp);
        try
        {
            Console.Error.WriteLine($"posix_spawn: {string.Join(' ', argv)}");
            var result = posix_spawn(out var pid, exePath, IntPtr.Zero, IntPtr.Zero, argvPtrs, envpPtrs);
            if (result != 0)
                throw new InvalidOperationException($"posix_spawn of '{exePath}' failed with errno {result}");
            Console.Error.WriteLine($"posix_spawn started pid {pid}");
        }
        finally
        {
            foreach (var p in argvPtrs) Marshal.FreeCoTaskMem(p);
            foreach (var p in envpPtrs) Marshal.FreeCoTaskMem(p);
        }
    }

    private static IntPtr[] ToNullTerminated(string[] values) =>
        [..values.Select(Marshal.StringToCoTaskMemUTF8), IntPtr.Zero];

    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern int posix_spawn(out int pid,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        IntPtr fileActions,
        IntPtr attributes,
        IntPtr[] argv,
        IntPtr[] envp);
}

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GameShelf.App.Launching;

internal sealed class WindowsLaunchExecutor : ILaunchEvidenceExecutor
{
    public Task ExecuteAsync(LaunchRequest request, CancellationToken cancellationToken)
        => ExecuteWithEvidenceAsync(request, cancellationToken);

    public Task<LaunchProcessEvidence?> ExecuteWithEvidenceAsync(LaunchRequest request, CancellationToken cancellationToken)
        => Task.Run<LaunchProcessEvidence?>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (request)
            {
                case LaunchRequest.Protocol protocol:
                    using (var key = Registry.ClassesRoot.OpenSubKey(protocol.Scheme))
                    using (var command = key?.OpenSubKey(@"shell\open\command"))
                        if (key?.GetValue("URL Protocol") is not string || command is null)
                            throw new Win32Exception(1155);
                    cancellationToken.ThrowIfCancellationRequested();
                    // This is a fixed, validated URI; no registry command strings are read or interpreted.
                    // Protocol dispatch starts a platform launcher, not a verified game process; report no game identity.
                    using (Process.Start(new ProcessStartInfo(protocol.Uri) { UseShellExecute = true, Verb = "open", ErrorDialog = false })) { }
                    return null;
                case LaunchRequest.Executable { Elevated: true } elevated:
                    // Same validated path, no arguments. Only the shell can show the UAC prompt; Game Shelf stays unelevated.
                    using (var started = Process.Start(new ProcessStartInfo(elevated.Path)
                    {
                        UseShellExecute = true, Verb = "runas", WorkingDirectory = elevated.WorkingDirectory, ErrorDialog = false
                    }))
                        return started is null ? null : new LaunchProcessEvidence(started.Id, elevated.Path,
                            WindowsRunningProcessProbe.TryReadStartTimeUtcTicks(started.Id));
                case LaunchRequest.Executable executable:
                    using (var started = Process.Start(new ProcessStartInfo(executable.Path)
                    {
                        UseShellExecute = false, WorkingDirectory = executable.WorkingDirectory
                        // No user argument editor yet. ArgumentList is empty, separate from FileName.
                    }) ?? throw new InvalidOperationException("Process creation did not return a process."))
                    {
                        var startTicks = TryStartTicks(started);
                        return new LaunchProcessEvidence(started.Id, executable.Path, startTicks);
                    }
                case LaunchRequest.StoreApplication application:
                    return Activate(application.Aumid, cancellationToken);
                default: throw new ArgumentException("Unsupported launch request.");
            }
        }, cancellationToken);

    private static long? TryStartTicks(Process process)
    {
        try { return process.StartTime.ToUniversalTime().Ticks; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        { return null; }
    }

    private static LaunchProcessEvidence? Activate(string aumid, CancellationToken token)
    {
        var type = Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"), throwOnError: true)!;
        var instance = Activator.CreateInstance(type)!;
        try
        {
            token.ThrowIfCancellationRequested();
            var result = ((IApplicationActivationManager)instance).ActivateApplication(aumid, "", 0, out var processId);
            if (result == unchecked((int)0x80070005)) throw new UnauthorizedAccessException();
            if (result < 0) throw new LaunchValidationException(LaunchOutcome.Unavailable);
            if (processId == 0) return null;
            var pid = checked((int)processId);
            long? startTicks = null;
            try { using var process = Process.GetProcessById(pid); startTicks = TryStartTicks(process); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
            return new LaunchProcessEvidence(pid, null, startTicks);
        }
        finally { Marshal.FinalReleaseComObject(instance); }
    }

    [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
        [PreserveSig]
        int ActivateForFile([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, nint itemArray,
            [MarshalAs(UnmanagedType.LPWStr)] string verb, out uint processId);
        [PreserveSig]
        int ActivateForProtocol([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, nint itemArray, out uint processId);
    }
}

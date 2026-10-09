using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GameShelf.App.Launching;

internal sealed class WindowsLaunchExecutor : ILaunchExecutor
{
    public Task ExecuteAsync(LaunchRequest request, CancellationToken cancellationToken)
        => Task.Run(() =>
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
                    using (Process.Start(new ProcessStartInfo(protocol.Uri) { UseShellExecute = true, Verb = "open", ErrorDialog = false })) { }
                    break;
                case LaunchRequest.Executable executable:
                    using (Process.Start(new ProcessStartInfo(executable.Path)
                    {
                        UseShellExecute = false, WorkingDirectory = executable.WorkingDirectory
                        // No user argument editor yet. ArgumentList is empty, separate from FileName.
                    }) ?? throw new InvalidOperationException("Process creation did not return a process.")) { }
                    break;
                case LaunchRequest.StoreApplication application:
                    Activate(application.Aumid, cancellationToken);
                    break;
                default: throw new ArgumentException("Unsupported launch request.");
            }
        }, cancellationToken);

    private static void Activate(string aumid, CancellationToken token)
    {
        var type = Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"), throwOnError: true)!;
        var instance = Activator.CreateInstance(type)!;
        try
        {
            token.ThrowIfCancellationRequested();
            var result = ((IApplicationActivationManager)instance).ActivateApplication(aumid, "", 0, out _);
            if (result == unchecked((int)0x80070005)) throw new UnauthorizedAccessException();
            if (result < 0) throw new LaunchValidationException(LaunchOutcome.Unavailable);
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

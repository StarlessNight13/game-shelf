using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using GameShelf.App.Hosting;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static void DescribeResourceCheckpoint(Process process, int cycle)
    {
        var windows = new List<object>();
        DesktopNative.EnumWindows((window, _) =>
        {
            DesktopNative.GetWindowThreadProcessId(window, out var owner);
            if (owner == (uint)Environment.ProcessId)
                windows.Add(new { Class = DesktopNative.ClassName(window), Visible = DesktopNative.IsWindowVisible(window) });
            return true;
        }, 0);
        Console.WriteLine("Resident diagnostics: " + JsonSerializer.Serialize(new
        {
            Cycle = cycle,
            UserObjects = GetGuiResources(process.Handle, 1),
            Threads = process.Threads.Count,
            ManagedWindows = Application.Current.Windows.Count,
            Windows = windows,
            NativeModules = process.Modules.Cast<ProcessModule>().Select(module => module.ModuleName).Order().ToArray()
        }));
    }
}

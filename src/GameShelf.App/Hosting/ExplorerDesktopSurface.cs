using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;

namespace GameShelf.App.Hosting;

/// <summary>Read-only detection of Explorer internals; never creates or hides WorkerW windows.</summary>
internal sealed record ExplorerDesktopSurface(nint Root, nint IconView, nint IconList, uint ProcessId)
{
    private static readonly Lazy<bool> Win32Providers = new(() =>
    {
        ClientSettings.RegisterClientSideProviders(UIAutomationClientsideProviders.UIAutomationClientSideProviders.ClientSideProviderDescriptionTable);
        return true;
    });
    internal bool IsAlive => DesktopNative.IsWindow(Root) && DesktopNative.IsWindow(IconView) && DesktopNative.IsWindow(IconList)
        && DesktopNative.IsWindowVisible(Root) && DesktopNative.IsWindowVisible(IconView)
        && DesktopNative.GetParent(IconView) == Root && DesktopNative.GetParent(IconList) == IconView;

    internal static ExplorerDesktopSurface? Find()
    {
        ExplorerDesktopSurface? surface = null;
        DesktopNative.EnumWindows((root, _) =>
        {
            if (DesktopNative.ClassName(root) is not ("Progman" or "WorkerW") || !DesktopNative.IsWindowVisible(root)) return true;
            var view = DesktopNative.FindWindowEx(root, 0, "SHELLDLL_DefView", null);
            var list = DesktopNative.FindWindowEx(view, 0, "SysListView32", null);
            if (view == 0 || list == 0 || !DesktopNative.IsWindowVisible(view)) return true;
            DesktopNative.GetWindowThreadProcessId(root, out var processId);
            try
            {
                using var process = Process.GetProcessById((int)processId);
                if (!process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (ArgumentException) { return true; }
            surface = new(root, view, list, processId);
            return false;
        }, 0);
        return surface;
    }

    internal Rect[] ReadIconBounds()
    {
        if (!DesktopNative.IsWindowVisible(IconList)) return [];
        _ = Win32Providers.Value;
        if (DesktopNative.SendMessageTimeout(IconList, 0x1004, 0, 0, 2 | 0x20, 1000, out var count) == 0)
            throw new InvalidOperationException("Explorer's desktop icon count is unavailable."); // LVM_GETITEMCOUNT, no remote pointers.
        // UI Automation avoids reading/writing Explorer memory for LVM_GETITEMRECT.
        // Run off the WPF dispatcher; a slow/unavailable provider results in Preview.
        var list = AutomationElement.FromHandle(IconList);
        var icons = list.FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
        if ((nuint)icons.Count != count) throw new InvalidOperationException("Desktop icon enumeration is incomplete; keeping Preview mode.");
        var bounds = new List<Rect>();
        foreach (AutomationElement icon in icons)
        {
            var rect = icon.Current.BoundingRectangle;
            if (!icon.Current.IsOffscreen && (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0))
                throw new InvalidOperationException("A visible desktop icon's position is unavailable.");
            if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0)
            {
                rect.Inflate(4, 4);
                bounds.Add(rect);
            }
        }
        return bounds.ToArray();
    }
}

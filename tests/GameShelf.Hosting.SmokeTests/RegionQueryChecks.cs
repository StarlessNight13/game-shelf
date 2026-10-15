using System.Runtime.InteropServices;
using GameShelf.App.Hosting;

namespace GameShelf.Hosting.SmokeTests;

internal static partial class Program
{
    private static async Task CheckRegionQueryAsync(int queries = 0)
    {
        var child = new DesktopShelfWindow(await CreateShelfAsync());
        child.CreateHandle();
        try
        {
            child.Show(); child.UpdateLayout(); await Task.Delay(150);
            Require(Describe("Valid shelf region") > 0, "The valid-region control has no readable native region.");
            for (var query = 0; query < queries; query++)
            {
                // A fixed, already-rendered source region isolates destination
                // allocation/query failures from animated production invalidation.
                _ = InRegion(child, new System.Windows.Point(1, 1));
            }
            if (queries > 0) Console.WriteLine($"PASS: {queries} fresh-destination queries against one fixed shelf region.");
            Require(DesktopNative.SetWindowRgn(child.Handle, 0, false) != 0, "Could not clear the owned test window region.");
            Require(Describe("Deliberately absent region") == 0, "The cleared-region control unexpectedly retained a region.");
            // The characterization does not repair the native state or claim recovery.
        }
        finally { child.Release(); }

        int Describe(string label)
        {
            var destination = DesktopNative.CreateRectRgn(0, 0, 0, 0);
            Require(destination != 0, "Could not allocate query characterization destination.");
            try
            {
                var kind = GetWindowRgn(child.Handle, destination);
                var error = Marshal.GetLastPInvokeError();
                var destinationType = GetObjectType(destination);
                var boxKind = GetWindowRgnBox(child.Handle, out var bounds);
                var boxError = Marshal.GetLastPInvokeError();
                Console.WriteLine($"{label}: kind={kind}, error={error}, destinationType={destinationType}, "
                    + $"HWND alive={DesktopNative.IsWindow(child.Handle)}, boxKind={boxKind}, boxError={boxError}, bounds={bounds.ToRect()}");
                return kind;
            }
            finally { DesktopNative.DeleteObject(destination); }
        }
    }
}

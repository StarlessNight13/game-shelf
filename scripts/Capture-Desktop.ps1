# Run on an interactive Windows desktop after a Release build. No Explorer restart/settings changes.
[CmdletBinding()]
param(
    [string]$ApplicationPath,
    [string]$OutputDirectory,
    [int]$MonitorIndex = 0
)
$ErrorActionPreference = 'Stop'
if (!$ApplicationPath) { $ApplicationPath = Join-Path $PSScriptRoot '..\src\GameShelf.App\bin\Release\net10.0-windows\GameShelf.App.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-02' }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition 'public class ShelfOutsideClickForm : System.Windows.Forms.Form { protected override bool ShowWithoutActivation { get { return true; } } }'
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class ShelfDesktopCapture {
 public delegate bool Callback(IntPtr window, IntPtr parameter);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left,Top,Right,Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
 [DllImport("user32.dll")] public static extern bool EnumWindows(Callback callback, IntPtr parameter);
 [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr window, Callback callback, IntPtr parameter);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr window, StringBuilder text, int count);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
 [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr window);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string className,string title);
 [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window,uint flags);
 [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr wParam,IntPtr lParam,uint flags,uint timeout,out UIntPtr result);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out RECT rect);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int cx,int cy,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
 [DllImport("user32.dll",EntryPoint="GetWindowLongW")] public static extern int GetWindowStyle(IntPtr window,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongW")] public static extern int SetWindowStyle(IntPtr window,int index,int value);
 [DllImport("user32.dll")] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
 [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr window,ref POINT point);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
 [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
 public static IntPtr FindDialog(uint process) {
  return FindWindow(process,"Game Shelf");
 }
 public static IntPtr FindWindow(uint process,string title) {
  IntPtr found=IntPtr.Zero;
  EnumWindows((w,p)=> { uint id; GetWindowThreadProcessId(w,out id); var t=new StringBuilder(256); GetWindowText(w,t,256);
   if (id==process && t.ToString()==title) { found=w; return false; } return true;
  },IntPtr.Zero); return found;
 }
 public static IntPtr FindShelf(uint process) {
  IntPtr found=IntPtr.Zero;
  EnumWindows((w,p)=> { EnumChildWindows(w,(c,q)=> {
   uint id; GetWindowThreadProcessId(c,out id); var t=new StringBuilder(256); GetWindowText(c,t,256);
   if (id==process && t.ToString()=="Game Shelf - Desktop") { found=c; return false; } return true;
  },IntPtr.Zero); return found==IntPtr.Zero; },IntPtr.Zero); return found;
 }
 public static string ClassName(IntPtr window) { var t=new StringBuilder(256); GetClassName(window,t,256); return t.ToString(); }
 public static ulong IconCount(IntPtr parent) {
  var list=FindWindowEx(parent,IntPtr.Zero,"SysListView32",null); UIntPtr count;
  if(SendMessageTimeout(list,0x1004,IntPtr.Zero,IntPtr.Zero,2,1000,out count)==IntPtr.Zero) throw new InvalidOperationException("Desktop icon count is unavailable.");
  return count.ToUInt64();
 }
}
'@
[ShelfDesktopCapture]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$originalCursor = New-Object ShelfDesktopCapture+POINT
[ShelfDesktopCapture]::GetCursorPos([ref]$originalCursor) | Out-Null
# Local staging avoids Windows UNC executable trust dialogs; no global SDK/PATH changes.
$stage = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-desktop-capture-' + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $stage | Out-Null
Copy-Item (Join-Path (Split-Path (Resolve-Path $ApplicationPath).Path) '*') $stage -Recurse
$process = $null
$backdrop = $null
$probe = $null
$shell = $null
$desktopMinimized = $false
try {
    $captureData = Join-Path $stage 'user-data'
    $process = Start-Process -FilePath (Join-Path $stage 'GameShelf.App.exe') -ArgumentList @('--demo','--desktop','--monitor',"$MonitorIndex",'--data-directory',('"' + $captureData + '"')) -PassThru
    $handle = [IntPtr]::Zero
    for ($i=0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) { throw 'Application exited before desktop capture.' }
        $handle = [ShelfDesktopCapture]::FindShelf($process.Id)
        if ($handle -ne [IntPtr]::Zero) { break }
    }
    if ($handle -eq [IntPtr]::Zero) { throw 'Desktop attachment failed; inspect the Preview fallback status.' }
    Start-Sleep -Milliseconds 600
    $parent = [ShelfDesktopCapture]::GetParent($handle)
    if ([ShelfDesktopCapture]::ClassName($parent) -ne 'SHELLDLL_DefView') { throw 'Shelf is not parented to the Explorer icon view.' }
    $rect = New-Object ShelfDesktopCapture+RECT
    [ShelfDesktopCapture]::GetWindowRect($handle,[ref]$rect) | Out-Null
    $dpi = [ShelfDesktopCapture]::GetDpiForWindow($handle)
    $iconCount = [ShelfDesktopCapture]::IconCount($parent)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    $condition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty),([System.Windows.Automation.ControlType]::Button)
    $cases = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition) |
        Where-Object { $_.Current.AutomationId -like 'demo-*' } | Sort-Object { $_.Current.BoundingRectangle.Left })
    if ($cases.Count -ne 8) { throw "Expected eight demo cases, found $($cases.Count)." }

    # Temporarily show the desktop; the paired undo in finally restores other windows.
    [ShelfDesktopCapture]::SetForegroundWindow($process.MainWindowHandle) | Out-Null
    $shell = New-Object -ComObject Shell.Application
    $shell.MinimizeAll()
    $desktopMinimized = $true
    Start-Sleep -Milliseconds 600
    # Exercise both directions of the shell's Show desktop command, then return to the desktop.
    $shell.ToggleDesktop()
    Start-Sleep -Milliseconds 400
    $shell.ToggleDesktop()
    Start-Sleep -Milliseconds 400

    # A neutral child behind the shelf keeps unrelated wallpaper/content out of screenshots.
    # CopyFromScreen still captures the real Explorer-hosted shelf; no offscreen rendering/compositing.
    $previousDpi = [ShelfDesktopCapture]::SetThreadDpiAwarenessContext([ShelfDesktopCapture]::GetWindowDpiAwarenessContext($parent))
    try {
        $backdrop = New-Object System.Windows.Forms.Form
        $backdrop.FormBorderStyle = 'None'
        $backdrop.ShowInTaskbar = $false
        $backdrop.StartPosition = 'Manual'
        $backdrop.BackColor = [System.Drawing.Color]::FromArgb(32,37,44)
        $backdrop.Size = New-Object System.Drawing.Size ($rect.Right-$rect.Left),($rect.Bottom-$rect.Top)
        $backdropHandle = $backdrop.Handle
        $style = [ShelfDesktopCapture]::GetWindowStyle($backdropHandle,-16)
        [ShelfDesktopCapture]::SetWindowStyle($backdropHandle,-16,($style -band 0x7FFFFFFF) -bor 0x40000000) | Out-Null
        [ShelfDesktopCapture]::SetParent($backdrop.Handle,$parent) | Out-Null
    } finally { [ShelfDesktopCapture]::SetThreadDpiAwarenessContext($previousDpi) | Out-Null }
    $origin = New-Object ShelfDesktopCapture+POINT
    $origin.X = $rect.Left; $origin.Y = $rect.Top
    [ShelfDesktopCapture]::ScreenToClient($parent,[ref]$origin) | Out-Null
    [ShelfDesktopCapture]::SetWindowPos($backdrop.Handle,$handle,$origin.X,$origin.Y,$rect.Right-$rect.Left,$rect.Bottom-$rect.Top,0x50) | Out-Null
    [System.Windows.Forms.Application]::DoEvents()

    function Save-Capture([string]$State) {
        [System.Windows.Forms.Application]::DoEvents()
        $bitmap = New-Object System.Drawing.Bitmap ($rect.Right-$rect.Left),($rect.Bottom-$rect.Top)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try { $graphics.CopyFromScreen($rect.Left,$rect.Top,0,0,$bitmap.Size); $bitmap.Save((Join-Path $OutputDirectory "after-$State.png"),[System.Drawing.Imaging.ImageFormat]::Png) }
        finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
    [ShelfDesktopCapture]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
    Start-Sleep -Milliseconds 500
    Save-Capture 'desktop-idle'
    $idle = $cases[0].Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($idle.Left+$idle.Width/2),[int]($idle.Top+$idle.Height/2)) | Out-Null
    Start-Sleep -Milliseconds 600
    Save-Capture 'desktop-hover'
    $hover = $cases[0].Current.BoundingRectangle
    if ([Math]::Abs($hover.Width-294*$dpi/96) -gt 2) { throw 'Desktop hover did not expand the first cover.' }
    if ([Math]::Abs($hover.Top-$idle.Top) -gt 1 -or [Math]::Abs($hover.Bottom-$idle.Bottom) -gt 1) {
        throw 'Desktop hover changed the case height or vertical position.'
    }
    Start-Sleep -Milliseconds 1000
    if ([Math]::Abs($cases[0].Current.BoundingRectangle.Width-$hover.Width) -gt 1) { throw 'Native region changes lost stationary hover.' }
    foreach ($case in $cases) {
        $bounds = $case.Current.BoundingRectangle
        [ShelfDesktopCapture]::SetCursorPos([int]($bounds.Left+$bounds.Width/2),[int]($bounds.Top+$bounds.Height/2)) | Out-Null
        Start-Sleep -Milliseconds 400
        if ([Math]::Abs($case.Current.BoundingRectangle.Width-294*$dpi/96) -gt 2) { throw 'Desktop mouse sweep failed.' }
    }
    Save-Capture 'desktop-last-hover'
    [ShelfDesktopCapture]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
    Start-Sleep -Milliseconds 500
    if (@($cases | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Width-50*$dpi/96) -gt 2 }).Count -ne 0) { throw 'Desktop exit did not collapse the cases.' }
    for ($pass=0; $pass -lt 12; $pass++) {
        $positions = @($cases | ForEach-Object { [int]($_.Current.BoundingRectangle.Left+12*$dpi/96) })
        if ($pass % 2) { [array]::Reverse($positions) }
        foreach ($sweepX in $positions) {
            [ShelfDesktopCapture]::SetCursorPos($sweepX,[int]($rect.Bottom-150*$dpi/96)) | Out-Null
            Start-Sleep -Milliseconds 20
        }
        [ShelfDesktopCapture]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 350
        if (@($cases | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Width-50*$dpi/96) -gt 2 }).Count) { throw "Rapid desktop sweep $pass left a case expanded." }
    }
    $menuCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'Shelf menu'
    $menu = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$menuCondition)
    if ($null -eq $menu) { throw 'Desktop shelf has no menu spine.' }
    $menuBounds = $menu.Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($menuBounds.Left+$menuBounds.Width/2),[int]($menuBounds.Top+$menuBounds.Height/2)) | Out-Null
    Start-Sleep -Milliseconds 600
    if ([Math]::Abs($menu.Current.BoundingRectangle.Width-294*$dpi/96) -gt 2) { throw 'Native desktop menu hover did not expand.' }
    $expandedMenu = $menu.Current.BoundingRectangle
    if ([Math]::Abs($expandedMenu.Top-$idle.Top) -gt 1 -or [Math]::Abs($expandedMenu.Bottom-$idle.Bottom) -gt 1) {
        throw 'Expanded desktop menu changed the case height or alignment.'
    }
    Save-Capture 'desktop-menu-hover'
    [ShelfDesktopCapture]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
    Start-Sleep -Milliseconds 500

    $probe = New-Object System.Windows.Forms.Form
    $probe.FormBorderStyle = 'None'; $probe.StartPosition = 'Manual'; $probe.ShowInTaskbar = $false
    $probe.Location = New-Object System.Drawing.Point ([int]$idle.Left),([int]$idle.Top+100)
    $probe.Size = New-Object System.Drawing.Size 220,140
    $probe.BackColor = [System.Drawing.Color]::FromArgb(62,69,80)
    $label = New-Object System.Windows.Forms.Label
    $label.Text = 'NORMAL WINDOW'; $label.ForeColor = [System.Drawing.Color]::White
    $label.Dock = 'Fill'; $label.TextAlign = 'MiddleCenter'; $probe.Controls.Add($label)
    $probe.Show(); [System.Windows.Forms.Application]::DoEvents()
    Start-Sleep -Milliseconds 300
    $point = New-Object ShelfDesktopCapture+POINT
    $point.X = [int]$idle.Left+20; $point.Y = [int]$idle.Top+120
    if ([ShelfDesktopCapture]::GetAncestor([ShelfDesktopCapture]::WindowFromPoint($point),2) -ne $probe.Handle) { throw 'Normal-window occlusion did not reach the test window.' }
    Save-Capture 'desktop-occluded'
    $probe.Close(); $probe.Dispose(); $probe = $null
    $backdrop.Close(); $backdrop.Dispose(); $backdrop = $null

    $point.X = $rect.Left+1; $point.Y = $rect.Top+1
    if ([ShelfDesktopCapture]::WindowFromPoint($point) -eq $handle) { throw 'Transparent padding captures desktop input.' }
    # Right-click opens actions without invoking the inert demo.
    $bounds = $cases[0].Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($bounds.Left+$bounds.Width/2),[int]($bounds.Top+$bounds.Height/2)) | Out-Null
    Start-Sleep -Milliseconds 400
    [ShelfDesktopCapture]::mouse_event(8,0,0,0,[UIntPtr]::Zero)
    [ShelfDesktopCapture]::mouse_event(16,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    if ([ShelfDesktopCapture]::FindDialog($process.Id) -ne [IntPtr]::Zero) { throw 'Desktop right-click launched before choosing Play.' }
    $playName = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'Play'
    $ownedProcess = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty),([int]$process.Id)
    $playCondition = New-Object System.Windows.Automation.AndCondition $playName,$ownedProcess
    $play = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$playCondition)
    if ($null -eq $play) { throw 'Desktop right-click did not open game actions.' }
    # Empty desktop input bypasses the shelf HWND and must still dismiss its popup.
    [ShelfDesktopCapture]::SetCursorPos($rect.Left+2,$rect.Top+2) | Out-Null
    [ShelfDesktopCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [ShelfDesktopCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
    if ($null -ne [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$playCondition)) { throw 'Empty desktop click did not dismiss game actions.' }
    function Open-DesktopGameActions {
        $face = $cases[0].Current.BoundingRectangle
        [ShelfDesktopCapture]::SetCursorPos([int]($face.Left+$face.Width/2),[int]($face.Top+$face.Height/2)) | Out-Null
        Start-Sleep -Milliseconds 400
        [ShelfDesktopCapture]::mouse_event(8,0,0,0,[UIntPtr]::Zero)
        [ShelfDesktopCapture]::mouse_event(16,0,0,0,[UIntPtr]::Zero)
        Start-Sleep -Milliseconds 400
        $action = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$playCondition)
        if ($null -eq $action) { throw 'Cannot reopen desktop game actions.' }
        return $action
    }
    Open-DesktopGameActions | Out-Null
    $probe = New-Object ShelfOutsideClickForm
    $probe.FormBorderStyle = 'None'; $probe.ShowInTaskbar = $false; $probe.StartPosition = 'Manual'
    $probe.Bounds = New-Object System.Drawing.Rectangle ($rect.Left+8),($rect.Top+8),150,32
    $outsideButton = New-Object System.Windows.Forms.Button
    $outsideButton.Text = 'Outside click probe'; $outsideButton.Dock = 'Fill'
    $script:outsideClicks = 0
    $outsideButton.Add_Click({ $script:outsideClicks++ })
    $probe.Controls.Add($outsideButton); $probe.Show()
    [ShelfDesktopCapture]::SetWindowPos($probe.Handle,[IntPtr](-1),0,0,0,0,0x13) | Out-Null
    if ($null -eq [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$playCondition)) { throw 'Nonactivating probe unexpectedly dismissed the menu before input.' }
    $outsidePoint = $outsideButton.PointToScreen((New-Object System.Drawing.Point 30,16))
    [ShelfDesktopCapture]::SetCursorPos($outsidePoint.X,$outsidePoint.Y) | Out-Null
    [ShelfDesktopCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [ShelfDesktopCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    for ($i=0; $i -lt 30; $i++) {
        [System.Windows.Forms.Application]::DoEvents()
        if ($null -eq [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$playCondition) -and $script:outsideClicks -eq 1) { break }
        Start-Sleep -Milliseconds 100
    }
    if ($null -ne [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$playCondition) -or $script:outsideClicks -ne 1) { throw 'Outside click did not dismiss the desktop menu and reach its target exactly once.' }
    $probe.Close(); $probe.Dispose(); $probe = $null
    $play = Open-DesktopGameActions
    $playBounds = $play.Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($playBounds.Left+$playBounds.Width/2),[int]($playBounds.Top+$playBounds.Height/2)) | Out-Null
    [ShelfDesktopCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [ShelfDesktopCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    $dialogHandle = [ShelfDesktopCapture]::FindDialog($process.Id)
    if ($dialogHandle -eq [IntPtr]::Zero) { throw 'Desktop Play did not reach the inert demo action.' }
    $dialog = [System.Windows.Automation.AutomationElement]::FromHandle($dialogHandle)
    $texts = @($dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' '
    if (!$texts.Contains('visual demo only')) { throw 'Demo click did not show the expected inert preview message.' }
    # Framework PowerShell may expose native buttons as panes without InvokePattern.
    # Use the verified dialog's button bounds for the same physical click path.
    $okClass = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'OK'
    $ok = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$okClass)
    if ($null -eq $ok) { throw 'The demo message has no native button.' }
    $okBounds = $ok.Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($okBounds.Left+$okBounds.Width/2),[int]($okBounds.Top+$okBounds.Height/2)) | Out-Null
    [ShelfDesktopCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [ShelfDesktopCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
    if ([ShelfDesktopCapture]::IsWindow($dialogHandle)) { throw 'The demo message did not close.' }

    # Direct left-click uses the same validated launch path after the repeat guard expires.
    Start-Sleep -Milliseconds 2200
    $bounds = $cases[0].Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($bounds.Left+$bounds.Width/2),[int]($bounds.Top+$bounds.Height/2)) | Out-Null
    Start-Sleep -Milliseconds 400
    [ShelfDesktopCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [ShelfDesktopCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    $directDialogHandle = [IntPtr]::Zero
    for ($i=0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 100
        $directDialogHandle = [ShelfDesktopCapture]::FindDialog($process.Id)
        if ($directDialogHandle -ne [IntPtr]::Zero) { break }
    }
    if ($directDialogHandle -eq [IntPtr]::Zero) { throw 'Desktop left-click did not play directly.' }
    $directDialog = [System.Windows.Automation.AutomationElement]::FromHandle($directDialogHandle)
    $directTexts = @($directDialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' '
    if (!$directTexts.Contains('visual demo only')) { throw 'Direct click did not show the inert demo result.' }
    if ($null -ne [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$playCondition)) {
        throw 'Desktop left-click opened actions instead of playing directly.'
    }
    ([System.Windows.Automation.WindowPattern]$directDialog.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)).Close()
    Start-Sleep -Milliseconds 300
    if ([ShelfDesktopCapture]::IsWindow($directDialogHandle)) { throw 'The direct-play demo message did not close.' }
    [ShelfDesktopCapture]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null

    # Open Settings from the actual shelf, save Preview mode and verify the Explorer child is gone.
    $menuBounds = $menu.Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($menuBounds.Left+$menuBounds.Width/2),[int]($menuBounds.Top+$menuBounds.Height/2)) | Out-Null
    Start-Sleep -Milliseconds 600
    $settingsCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'Settings'
    $settingsButtonCondition = New-Object System.Windows.Automation.AndCondition $settingsCondition,$condition
    $settings = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$settingsButtonCondition)
    if ($null -eq $settings) { throw 'The shelf menu has no Settings button.' }
    $settingsBounds = $settings.Current.BoundingRectangle
    [ShelfDesktopCapture]::SetCursorPos([int]($settingsBounds.Left+$settingsBounds.Width/2),[int]($settingsBounds.Top+$settingsBounds.Height/2)) | Out-Null
    [ShelfDesktopCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [ShelfDesktopCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    $settingsHandle = [IntPtr]::Zero
    for ($i=0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 100
        $settingsHandle = [ShelfDesktopCapture]::FindWindow($process.Id,'Game Shelf settings')
        if ($settingsHandle -ne [IntPtr]::Zero) { break }
    }
    if ($settingsHandle -eq [IntPtr]::Zero) { throw 'Physical menu click did not open Settings.' }
    $settingsRoot = [System.Windows.Automation.AutomationElement]::FromHandle($settingsHandle)
    $desktopCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'Open on the desktop'
    $desktop = $settingsRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$desktopCondition)
    if ($null -eq $desktop) { throw 'Desktop setting is missing.' }
    $toggle = [System.Windows.Automation.TogglePattern]$desktop.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) { throw 'Desktop mode is not reflected in Settings.' }
    $toggle.Toggle()
    $saveCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'Save'
    $save = $settingsRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$saveCondition)
    if ($null -eq $save) { throw 'Settings Save button is missing.' }
    ([System.Windows.Automation.InvokePattern]$save.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
    for ($i=0; $i -lt 40 -and [ShelfDesktopCapture]::IsWindow($handle); $i++) { Start-Sleep -Milliseconds 100 }
    if ([ShelfDesktopCapture]::IsWindow($handle)) { throw 'Runtime Preview switch left an Explorer child alive.' }
    $evidence = [ordered]@{
        Windows = [Environment]::OSVersion.Version.ToString(); Dpi = $dpi
        ParentClass = [ShelfDesktopCapture]::ClassName($parent)
        RootClass = [ShelfDesktopCapture]::ClassName([ShelfDesktopCapture]::GetParent($parent))
        MonitorIndex = $MonitorIndex; Left = $rect.Left; Top = $rect.Top
        WindowWidth = $rect.Right-$rect.Left; WindowHeight = $rect.Bottom-$rect.Top
        CaseCount = $cases.Count; IdleWidth = $idle.Width; IdleHeight = $idle.Height
        DesktopIconCount = $iconCount
        HoverWidth = $hover.Width; HoverHeight = $hover.Height
        IdleTop = $idle.Top; HoverTop = $hover.Top
        MenuHeight = $expandedMenu.Height; MenuTop = $expandedMenu.Top
        VerticalBounds = 'PASS: idle/expanded cases and expanded menu share the same top and bottom'
        OutsideClick = 'PASS: empty desktop click closes game actions; one click on a nonactivating owned ordinary button closes the menu and reaches its target once'
        Interaction = 'PASS: actual Explorer child, Show desktop toggle in both directions, stationary hover, full sweep, twelve alternating 20ms sweeps with exit collapse, native menu hover, normal-window occlusion, transparent padding, physical right-click opens actions without invoking, menu Play and direct left-click reach the inert demo result, physical shelf-menu Settings click and saved Preview switch'
        Capture = 'CopyFromScreen over a temporary neutral Explorer child; backdrop removed for input check'
    }
    $json = ($evidence | ConvertTo-Json).Replace("`r`n", "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'after-evidence.json'),$json,[Text.UTF8Encoding]::new($false))
    $evidence | ConvertTo-Json
} finally {
    if ($null -ne $probe) { $probe.Close(); $probe.Dispose() }
    if ($null -ne $backdrop) { $backdrop.Close(); $backdrop.Dispose() }
    if ($desktopMinimized) { $shell.UndoMinimizeALL() }
    if ($null -ne $process -and !$process.HasExited) { $process.CloseMainWindow() | Out-Null; $process.WaitForExit(3000) | Out-Null; if (!$process.HasExited) { $process.Kill(); $process.WaitForExit(3000) | Out-Null } }
    [ShelfDesktopCapture]::SetCursorPos($originalCursor.X,$originalCursor.Y) | Out-Null
    if ($null -ne $shell) { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    Remove-Item $stage -Recurse -Force
}

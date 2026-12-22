# Run in Windows PowerShell on an interactive Windows desktop after a Release build.
[CmdletBinding()]
param(
    [string]$ApplicationPath,
    [string]$OutputDirectory,
    [string]$Prefix = 'after',
    [string]$ApplicationArguments,
    [int]$MonitorIndex = 0,
    [ValidateRange(50,150)][int]$ItemSizePercent = 100,
    [switch]$CheckLibrary,
    [switch]$CheckArtwork,
    [switch]$CheckArtworkUpdates,
    [switch]$CheckMenu,
    [switch]$CheckRapidHover,
    [switch]$CheckGameActions,
    [ValidateSet('Demo', 'Missing')][string]$CheckInvocation,
    [switch]$IsolateDesktop,
    [switch]$CheckInteraction
)
$ErrorActionPreference = 'Stop'
if ($CheckArtworkUpdates -and !$CheckArtwork) { throw 'Artwork update checks require -CheckArtwork.' }
if (!$ApplicationPath) { $ApplicationPath = Join-Path $PSScriptRoot '..\src\GameShelf.App\bin\Release\net10.0-windows\GameShelf.App.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-01' }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class PreviewDesktop {
 public delegate bool Callback(IntPtr window,IntPtr parameter);
 [DllImport("user32.dll")] public static extern bool EnumWindows(Callback callback,IntPtr parameter);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr window,StringBuilder text,int count);
 public static IntPtr FindOwnedWindow(uint process,string title) {
  IntPtr found=IntPtr.Zero;
  EnumWindows((w,p)=> { uint id; GetWindowThreadProcessId(w,out id); var text=new StringBuilder(256); GetWindowText(w,text,256);
   if(id==process && text.ToString()==title) { found=w; return false; } return true;
  },IntPtr.Zero); return found;
 }
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left,Top,Right,Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x,int y,int cx,int cy,uint flags);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd,int command);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string className,string title);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
 [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
 [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort Key,Scan; public uint Flags,Time; public UIntPtr Extra; }
 [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int X,Y; public uint Data,Flags,Time; public UIntPtr Extra; }
 [StructLayout(LayoutKind.Explicit)] public struct INPUTDATA { [FieldOffset(0)] public KEYBDINPUT Keyboard; [FieldOffset(0)] public MOUSEINPUT Mouse; }
 [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint Type; public INPUTDATA Data; }
 [DllImport("user32.dll",SetLastError=true)] private static extern uint SendInput(uint count,INPUT[] inputs,int size);
 public static void SendKey(ushort key,bool release) {
  var input=new INPUT { Type=1,Data=new INPUTDATA { Keyboard=new KEYBDINPUT { Key=key,Flags=release ? 2u : 0u } } };
  if(SendInput(1,new[]{input},Marshal.SizeOf(typeof(INPUT)))!=1) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),"Owned preview key input could not be sent.");
 }
 [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr window,uint attribute,out RECT value,int size);
 [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
}
'@
[PreviewDesktop]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$originalCursor = New-Object PreviewDesktop+POINT
[PreviewDesktop]::GetCursorPos([ref]$originalCursor) | Out-Null
# Direct process creation avoids Explorer's UNC executable security prompt when run from WSL.
$startOptions = New-Object System.Diagnostics.ProcessStartInfo
$startOptions.FileName = (Resolve-Path $ApplicationPath).ProviderPath
$startOptions.UseShellExecute = $false
$captureData = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-preview-capture-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $captureData | Out-Null
$itemScale = $ItemSizePercent / 100
[IO.File]::WriteAllText((Join-Path $captureData 'settings.json'), (@{ version = 1; desktopMode = $false; shelfItemScale = $itemScale } | ConvertTo-Json))
$startOptions.Arguments = '--demo --preview --data-directory "' + $captureData + '" ' + $ApplicationArguments
$process = [System.Diagnostics.Process]::Start($startOptions)
$backdrop = $null
$shell = $null
$desktopMinimized = $false
try {
    for ($i=0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) { throw 'Preview exited before capture.' }
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { break }
    }
    $handle = $process.MainWindowHandle
    if ($handle -eq [IntPtr]::Zero) { throw 'Preview window was not created.' }
    if ($IsolateDesktop) {
        # Paired undo in finally restores normal windows, including an obstructing video window.
        $shell = New-Object -ComObject Shell.Application
        $shell.MinimizeAll()
        $desktopMinimized = $true
        Start-Sleep -Milliseconds 500
    }
    $screen = [System.Windows.Forms.Screen]::AllScreens[$MonitorIndex]
    $rect = New-Object PreviewDesktop+RECT
    [PreviewDesktop]::GetWindowRect($handle,[ref]$rect) | Out-Null
    $x = $screen.WorkingArea.Left + [int](($screen.WorkingArea.Width - ($rect.Right-$rect.Left))/2)
    $y = $screen.WorkingArea.Bottom - ($rect.Bottom-$rect.Top) - 12
    [PreviewDesktop]::ShowWindow($handle,9) | Out-Null
    [PreviewDesktop]::SetWindowPos($handle,[IntPtr](-1),$x,$y,0,0,0x41) | Out-Null
    Start-Sleep -Milliseconds 800
    [PreviewDesktop]::GetWindowRect($handle,[ref]$rect) | Out-Null

    # A neutral temporary Windows window hides unrelated desktop content.
    # The captures below are CopyFromScreen, not offscreen renders or composites.
    $backdrop = New-Object System.Windows.Forms.Form
    $backdrop.FormBorderStyle = 'None'
    $backdrop.StartPosition = 'Manual'
    $backdrop.Location = New-Object System.Drawing.Point $rect.Left,$rect.Top
    $backdrop.Size = New-Object System.Drawing.Size ($rect.Right-$rect.Left),($rect.Bottom-$rect.Top)
    $backdrop.BackColor = [System.Drawing.Color]::FromArgb(32,37,44)
    $backdrop.ShowInTaskbar = $false
    $backdrop.TopMost = $true
    $backdrop.Show()
    [System.Windows.Forms.Application]::DoEvents()
    [PreviewDesktop]::SetWindowPos($handle,[IntPtr](-1),0,0,0,0,0x43) | Out-Null
    [PreviewDesktop]::SetForegroundWindow($handle) | Out-Null
    Start-Sleep -Milliseconds 800

    function Save-Capture([string]$State, $Bounds = $rect, [IntPtr]$CaptureHandle = $handle, [switch]$Popup) {
        # Raise only our target above transient notifications and let desktop fade-in finish.
        [System.Windows.Forms.Application]::DoEvents()
        $captureOwner = [uint32]0
        [PreviewDesktop]::GetWindowThreadProcessId($CaptureHandle,[ref]$captureOwner) | Out-Null
        if ($captureOwner -ne $process.Id) { throw "Capture target does not belong to the preview: target $CaptureHandle, main $handle, owner $captureOwner." }
        if (!$Popup -and ![PreviewDesktop]::SetWindowPos($CaptureHandle,[IntPtr](-1),0,0,0,0,0x43)) { throw 'Could not raise the capture target.' }
        if ($CaptureHandle -eq $handle) {
            [PreviewDesktop]::SetWindowPos($backdrop.Handle,$CaptureHandle,0,0,0,0,0x13) | Out-Null
        }
        if (!$Popup) { [PreviewDesktop]::SetForegroundWindow($CaptureHandle) | Out-Null }
        Start-Sleep -Milliseconds 500
        # Reject obscured captures before reading pixels from unrelated applications.
        foreach ($xFraction in @(0.05,0.25,0.5,0.75,0.95)) {
            foreach ($yFraction in @(0.05,0.25,0.5,0.75,0.95)) {
                $probePoint = New-Object PreviewDesktop+POINT
                $probePoint.X = [int]($Bounds.Left+($Bounds.Right-$Bounds.Left)*$xFraction)
                $probePoint.Y = [int]($Bounds.Top+($Bounds.Bottom-$Bounds.Top)*$yFraction)
                $hitRoot = [PreviewDesktop]::GetAncestor([PreviewDesktop]::WindowFromPoint($probePoint),2)
                if ($hitRoot -ne $CaptureHandle -and $hitRoot -ne $backdrop.Handle) {
                    throw 'An unrelated window obscures the capture. Use -IsolateDesktop on an uninterrupted interactive desktop.'
                }
            }
        }
        $bitmap = New-Object System.Drawing.Bitmap ($Bounds.Right-$Bounds.Left),($Bounds.Bottom-$Bounds.Top)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.CopyFromScreen($Bounds.Left,$Bounds.Top,0,0,$bitmap.Size)
            $bitmap.Save((Join-Path $OutputDirectory "$Prefix-$State.png"),[System.Drawing.Imaging.ImageFormat]::Png)
        } finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
    [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
    Start-Sleep -Milliseconds 500
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    function Find-Control([string]$Name) {
        $nameCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$Name
        return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$nameCondition)
    }
    function Open-ShelfMenu {
        $menu = Find-Control 'Shelf menu'
        if ($null -eq $menu) { throw 'Shelf menu is unavailable.' }
        $bounds = $menu.Current.BoundingRectangle
        [PreviewDesktop]::SetCursorPos([int]($bounds.Left+$bounds.Width/2),[int]($bounds.Top+$bounds.Height/2)) | Out-Null
        Start-Sleep -Milliseconds 600
        return $menu
    }
    function Find-GameAction([string]$Name) {
        $nameCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$Name
        $processCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty),([int]$process.Id)
        $actionCondition = New-Object System.Windows.Automation.AndCondition $nameCondition,$processCondition
        return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$actionCondition)
    }
    function Click-Owned($Element, [switch]$Right) {
        if ($null -eq $Element -or !$Element.Current.IsEnabled) { throw 'Owned control is unavailable.' }
        $bounds = $Element.Current.BoundingRectangle
        $point = New-Object PreviewDesktop+POINT
        $point.X = [int]($bounds.Left+$bounds.Width/2); $point.Y = [int]($bounds.Top+$bounds.Height/2)
        [PreviewDesktop]::SetCursorPos($point.X,$point.Y) | Out-Null
        Start-Sleep -Milliseconds 200
        # Fluent popup opening can move an item's automation bounds. Wait for its
        # actual hit area before sending physical input to the owned control.
        for ($settle=0; $settle -lt 8; $settle++) {
            $currentBounds = $Element.Current.BoundingRectangle
            if ([Math]::Abs($currentBounds.Left-$bounds.Left) -lt 1 -and [Math]::Abs($currentBounds.Top-$bounds.Top) -lt 1 -and
                [Math]::Abs($currentBounds.Width-$bounds.Width) -lt 1 -and [Math]::Abs($currentBounds.Height-$bounds.Height) -lt 1) { break }
            $bounds = $currentBounds
            $point.X = [int]($bounds.Left+$bounds.Width/2); $point.Y = [int]($bounds.Top+$bounds.Height/2)
            [PreviewDesktop]::SetCursorPos($point.X,$point.Y) | Out-Null
            Start-Sleep -Milliseconds 150
        }
        $hitOwner = [uint32]0
        [PreviewDesktop]::GetWindowThreadProcessId([PreviewDesktop]::WindowFromPoint($point),[ref]$hitOwner) | Out-Null
        if ($hitOwner -ne $process.Id) { throw 'Owned click is obstructed.' }
        $down = if ($Right) { 8 } else { 2 }
        $up = if ($Right) { 16 } else { 4 }
        [PreviewDesktop]::mouse_event($down,0,0,0,[UIntPtr]::Zero)
        [PreviewDesktop]::mouse_event($up,0,0,0,[UIntPtr]::Zero)
        Start-Sleep -Milliseconds 250
    }
    function Open-GameActions($Case) {
        Click-Owned $Case -Right
        for ($i=0; $i -lt 40; $i++) {
            $play = Find-GameAction 'Play'
            if ($null -ne $play) { return $play }
            Start-Sleep -Milliseconds 100
        }
        throw 'Game click did not open its action menu.'
    }
    $condition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty),([System.Windows.Automation.ControlType]::Button)
    $cases = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition) | Where-Object { $_.Current.BoundingRectangle.Height -gt 100 } | Sort-Object { $_.Current.BoundingRectangle.Left })
    if ($cases.Count -eq 0) { throw 'No preview cases found.' }
    [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
    Start-Sleep -Milliseconds 500
    Save-Capture 'idle'
    $idle = $cases[0].Current.BoundingRectangle
    $dpi = [PreviewDesktop]::GetDpiForWindow($handle)
    [PreviewDesktop]::SetCursorPos([int]($idle.Left+$idle.Width/2),[int]($idle.Top+$idle.Height/2)) | Out-Null
    for ($i=0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 100
        if ([Math]::Abs($cases[0].Current.BoundingRectangle.Width - 294*$dpi/96*$itemScale) -lt 2) { break }
    }
    if ([Math]::Abs($cases[0].Current.BoundingRectangle.Width - 294*$dpi/96*$itemScale) -ge 2) {
        throw 'Initial physical hover did not expand the first cover.'
    }
    Save-Capture 'hover'
    $hover = $cases[0].Current.BoundingRectangle
    if ([Math]::Abs($hover.Top-$idle.Top) -gt 1 -or [Math]::Abs($hover.Bottom-$idle.Bottom) -gt 1) {
        throw 'Hover changed the case height or vertical position.'
    }
    $dpi = [PreviewDesktop]::GetDpiForWindow($handle)
    $evidence = [ordered]@{
        Windows = [Environment]::OSVersion.Version.ToString()
        Dpi = $dpi
        ItemSizePercent = $ItemSizePercent
        Monitor = $screen.DeviceName
        WindowWidth = $rect.Right-$rect.Left
        WindowHeight = $rect.Bottom-$rect.Top
        CaseCount = $cases.Count
        IdleWidth = $idle.Width
        IdleHeight = $idle.Height
        HoverWidth = $hover.Width
        HoverHeight = $hover.Height
        IdleTop = $idle.Top
        HoverTop = $hover.Top
        VerticalBounds = 'PASS: idle and expanded case have the same top and bottom'
        Interaction = 'Not requested'
    }
    if ($CheckRapidHover) {
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 400
        $sweepY = [int]($rect.Bottom-150*$dpi/96*$itemScale)
        for ($pass=0; $pass -lt 12; $pass++) {
            $positions = @($cases | ForEach-Object { [int]($_.Current.BoundingRectangle.Left+12*$dpi/96*$itemScale) })
            if ($pass % 2) { [array]::Reverse($positions) }
            foreach ($sweepX in $positions) {
                [PreviewDesktop]::SetCursorPos($sweepX,$sweepY) | Out-Null
                Start-Sleep -Milliseconds 20
            }
            [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
            Start-Sleep -Milliseconds 350
            $stuck = @($cases | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Width-50*$dpi/96*$itemScale) -gt 2 })
            if ($stuck.Count) {
                Save-Capture 'rapid-hover-failure'
                throw "Fast sweep $pass left expanded cases: $(@($stuck | ForEach-Object { $_.Current.Name + ':' + $_.Current.BoundingRectangle.Width }) -join ', ')."
            }
        }
        Save-Capture 'rapid-hover-idle'
        $evidence.RapidHover = 'PASS: twelve alternating 20ms pointer sweeps; all cases collapsed after each exit'
    }
    if ($CheckInteraction) {
        [PreviewDesktop]::SetCursorPos([int]($idle.Left+$idle.Width/2),[int]($idle.Top+$idle.Height/2)) | Out-Null
        Start-Sleep -Milliseconds 600
        Start-Sleep -Milliseconds 1200
        if ([Math]::Abs($cases[0].Current.BoundingRectangle.Width-$hover.Width) -gt 1) {
            Save-Capture 'stationary-failure'
            $observedCursor = New-Object PreviewDesktop+POINT
            [PreviewDesktop]::GetCursorPos([ref]$observedCursor) | Out-Null
            throw "Stationary pointer lost the expanded case: width $($cases[0].Current.BoundingRectangle.Width), expected $($hover.Width); cursor $($observedCursor.X),$($observedCursor.Y)."
        }
        foreach ($case in $cases) {
            $bounds = $case.Current.BoundingRectangle
            [PreviewDesktop]::SetCursorPos([int]($bounds.Left+$bounds.Width/2),[int]($bounds.Top+$bounds.Height/2)) | Out-Null
            Start-Sleep -Milliseconds 400
            if ([Math]::Abs($case.Current.BoundingRectangle.Width-294*$dpi/96*$itemScale) -gt 2) {
                Save-Capture 'failure'
                $failedCursor = New-Object PreviewDesktop+POINT
                [PreviewDesktop]::GetCursorPos([ref]$failedCursor) | Out-Null
                $hitWindow = [PreviewDesktop]::GetAncestor([PreviewDesktop]::WindowFromPoint($failedCursor),2)
                $sizes = @($cases | ForEach-Object { "$($_.Current.Name):$($_.Current.BoundingRectangle.Width)" }) -join ', '
                throw "Mouse sweep failed to expand $($case.Current.Name), width $($case.Current.BoundingRectangle.Width). Hit $hitWindow; preview $handle; backdrop $($backdrop.Handle); cursor $($failedCursor.X),$($failedCursor.Y). All: $sizes"
            }
        }
        Save-Capture 'last-hover'
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 500
        if (@($cases | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Width-50*$dpi/96*$itemScale) -gt 2 }).Count -ne 0) {
            throw 'Mouse exit left a case expanded.'
        }
        $cases[0].SetFocus()
        Start-Sleep -Milliseconds 500
        Save-Capture 'focus'
        if ([Math]::Abs($cases[0].Current.BoundingRectangle.Width-294*$dpi/96*$itemScale) -gt 2) {
            throw 'Keyboard focus failed to expand the first case.'
        }
        $evidence.Interaction = 'PASS: stationary hover, full mouse sweep, last cover, exit collapse and keyboard focus'
    }
    function Settings-Control($Dialog, [string]$Name) {
        $c = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$Name
        $item = $Dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$c)
        if ($null -eq $item) { throw "Settings control missing: $Name" }; return $item
    }
    function Settings-Category($Dialog, [string]$Name) {
        $nav = Settings-Control $Dialog 'Settings categories'
        ([System.Windows.Automation.SelectionItemPattern](Settings-Control $nav $Name).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
        Start-Sleep -Milliseconds 200
    }
    function Reveal-GameRow($Row) {
        $pattern = $null
        if ($Row.TryGetCurrentPattern([System.Windows.Automation.VirtualizedItemPattern]::Pattern,[ref]$pattern)) {
            ([System.Windows.Automation.VirtualizedItemPattern]$pattern).Realize()
        }
        $pattern = $null
        if ($Row.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern,[ref]$pattern)) {
            ([System.Windows.Automation.ScrollItemPattern]$pattern).ScrollIntoView()
        }
        Start-Sleep -Milliseconds 100
    }
    function Game-Rows($List) {
        # The Games list virtualizes rows. The item-container pattern enumerates
        # logical entries, including those whose controls have not yet been realized.
        $container = [System.Windows.Automation.ItemContainerPattern]$List.GetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern)
        $previous = $null
        for ($i=0; $i -lt 10000; $i++) {
            $row = $container.FindItemByProperty($previous,$null,$null)
            if ($null -eq $row) { return }
            Write-Output $row
            $previous = $row
        }
        throw 'Game row enumeration exceeded its bound.'
    }
    function Find-GameRow($List, [string]$AutomationId) {
        $rows = @(Game-Rows $List)
        foreach ($row in $rows) {
            if ($row.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::AutomationIdProperty) -eq $AutomationId) { return $row }
        }
        # AutomationId can be empty until a virtualized row is realized.
        foreach ($row in $rows) {
            Reveal-GameRow $row
            if ($row.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::AutomationIdProperty) -eq $AutomationId) { return $row }
        }
        throw "Game row unavailable: $AutomationId"
    }
    function Click-GameVisibility($Dialog, [string]$AutomationId, [string]$ButtonName) {
        $row = Find-GameRow (Settings-Control $Dialog 'Case order and visibility') $AutomationId
        Reveal-GameRow $row
        $button = $null
        for ($i=0; $i -lt 80; $i++) {
            $nameCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$ButtonName
            $button = $row.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$nameCondition)
            if ($null -ne $button -and $button.Current.IsEnabled -and !$button.Current.IsOffscreen) { break }
            if ($i % 10 -eq 9) { Reveal-GameRow $row }
            Start-Sleep -Milliseconds 100
        }
        if ($null -eq $button -or !$button.Current.IsEnabled -or $button.Current.IsOffscreen) {
            throw "Visibility button unavailable for ${AutomationId}: $ButtonName"
        }
        Click-Owned $button
        $expectedName = if ($ButtonName -like 'Hide *') { 'Show ' + $ButtonName.Substring(5) } else { 'Hide ' + $ButtonName.Substring(5) }
        for ($i=0; $i -lt 80; $i++) {
            $nameCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$expectedName
            if ($null -ne $row.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$nameCondition)) { return }
            Start-Sleep -Milliseconds 100
        }
        throw "Visibility change did not apply for $AutomationId."
    }
    if ($CheckLibrary) {
        Open-ShelfMenu | Out-Null
        function Find-NamedControl([string]$Name) {
            $nameCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$Name
            return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$nameCondition)
        }
        $expectedNames = @($cases | ForEach-Object { $_.Current.Name })
        $refreshButton = Find-NamedControl 'Refresh library'
        ([System.Windows.Automation.InvokePattern]$refreshButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
        Start-Sleep -Milliseconds 250
        for ($i=0; $i -lt 160 -and !$refreshButton.Current.IsEnabled; $i++) { Start-Sleep -Milliseconds 250 }
        if (!$refreshButton.Current.IsEnabled) { throw 'Library refresh did not finish.' }
        $refreshedCases = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition) | Where-Object { $_.Current.BoundingRectangle.Height -gt 100 } | Sort-Object { $_.Current.BoundingRectangle.Left })
        $refreshedNames = @($refreshedCases | ForEach-Object { $_.Current.Name })
        if (($expectedNames -join '|') -ne ($refreshedNames -join '|')) { throw 'Refresh changed stable fixture ordering.' }
        $sources = Find-NamedControl 'Settings'
        ([System.Windows.Automation.InvokePattern]$sources.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
        $dialogHandle = [IntPtr]::Zero
        for ($i=0; $i -lt 40; $i++) {
            Start-Sleep -Milliseconds 100
            $dialogHandle = [PreviewDesktop]::FindOwnedWindow($process.Id,'Game Shelf settings')
            if ($dialogHandle -ne [IntPtr]::Zero) { break }
        }
        $ownerProcess = [uint32]0
        [PreviewDesktop]::GetWindowThreadProcessId($dialogHandle,[ref]$ownerProcess) | Out-Null
        if ($dialogHandle -eq [IntPtr]::Zero -or $ownerProcess -ne $process.Id) { throw 'Provider details dialog was not found.' }
        $dialog = [System.Windows.Automation.AutomationElement]::FromHandle($dialogHandle)
        Settings-Category $dialog 'Library & sources'
        $description = @($dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' '
        if ($description -notlike '*STEAM: 4 entries*' -or $description -notlike '*EPIC: 4 entries*' -or $description -notlike '*Epic manifest was skipped*' -or $description -notlike '*Xbox/Store discovery covers*') {
            throw 'Provider details omitted fixture counts, partial failure or Xbox coverage.'
        }
        $dialogBounds = New-Object PreviewDesktop+RECT
        # GetWindowRect includes invisible resize borders; capture only the visible owned dialog.
        if ([PreviewDesktop]::DwmGetWindowAttribute($dialogHandle,9,[ref]$dialogBounds,16) -ne 0) { throw 'Could not read visible dialog bounds.' }
        $neutralLeft = [Math]::Min($rect.Left,$dialogBounds.Left)
        $neutralTop = [Math]::Min($rect.Top,$dialogBounds.Top)
        $neutralWidth = [Math]::Max($rect.Right,$dialogBounds.Right)-$neutralLeft
        $neutralHeight = [Math]::Max($rect.Bottom,$dialogBounds.Bottom)-$neutralTop
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$dialogHandle,$neutralLeft,$neutralTop,$neutralWidth,$neutralHeight,0x10) | Out-Null
        Save-Capture 'sources' $dialogBounds $dialogHandle
        # Close only the verified owned dialog; do not send a keystroke to another foreground app.
        [PreviewDesktop]::SendMessage($dialogHandle,0x0010,[IntPtr]::Zero,[IntPtr]::Zero) | Out-Null
        Start-Sleep -Milliseconds 300
        $evidence.Library = 'PASS: actual Refresh preserves ordering; Settings Library & sources reports partial Epic failure and limited Xbox coverage'
    }
    if ($CheckArtwork) {
        $artworkCaseIds = @($cases | ForEach-Object { ($_.GetRuntimeId() -join ',') })
        Open-ShelfMenu | Out-Null
        $settings = Find-Control 'Settings'
        ([System.Windows.Automation.InvokePattern]$settings.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
        Start-Sleep -Milliseconds 300
        $settingsHandle = [PreviewDesktop]::FindOwnedWindow($process.Id,'Game Shelf settings')
        $settingsDialog = [System.Windows.Automation.AutomationElement]::FromHandle($settingsHandle)
        Settings-Category $settingsDialog 'Artwork'
        ([System.Windows.Automation.InvokePattern](Settings-Control $settingsDialog ('Edit artwork'+[char]0x2026)).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
        Start-Sleep -Milliseconds 400
        $dialogHandle = [PreviewDesktop]::FindOwnedWindow($process.Id,'Game artwork')
        if ($dialogHandle -eq [IntPtr]::Zero) { throw 'Artwork picker was not found.' }
        $dialog = [System.Windows.Automation.AutomationElement]::FromHandle($dialogHandle)
        $dialogHandle = [IntPtr]$dialog.Current.NativeWindowHandle
        $dialogBounds = New-Object PreviewDesktop+RECT
        if ([PreviewDesktop]::DwmGetWindowAttribute($dialogHandle,9,[ref]$dialogBounds,16) -ne 0) { throw 'Could not read artwork picker bounds.' }
        $neutralLeft = [Math]::Min($rect.Left,$dialogBounds.Left)
        $neutralTop = [Math]::Min($rect.Top,$dialogBounds.Top)
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$dialogHandle,$neutralLeft,$neutralTop,[Math]::Max($rect.Right,$dialogBounds.Right)-$neutralLeft,[Math]::Max($rect.Bottom,$dialogBounds.Bottom)-$neutralTop,0x10) | Out-Null
        Start-Sleep -Milliseconds 500
        $gameCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'Artwork game'
        if ($null -eq $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$gameCondition)) { throw 'Artwork game selector missing.' }
        Save-Capture 'artwork-picker' $dialogBounds $dialogHandle
        $keyCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'SteamGridDB API key'
        if ($null -ne $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$keyCondition)) { throw 'Per-game editor still contains credential entry.' }
        ([System.Windows.Automation.SelectionItemPattern](Settings-Control $dialog 'Spine').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
        Start-Sleep -Milliseconds 500
        Save-Capture 'artwork-spine' $dialogBounds $dialogHandle
        if ($CheckArtworkUpdates) {
            # Only the owned cache supplied by Capture-Artwork.ps1 may be edited.
            if (!$ApplicationArguments -or $ApplicationArguments -notmatch '^--artwork-cache "([^"]+)"$') {
                throw 'Artwork update checks require the isolated owned cache fixture.'
            }
            $ownedCache = [IO.Path]::GetFullPath($Matches[1])
            if ((Split-Path $ownedCache -Leaf) -notmatch '^GameShelf-artwork-capture-[a-f0-9]{32}$' -or
                ![string]::Equals((Split-Path $ownedCache -Parent),[IO.Path]::GetTempPath().TrimEnd('\'),[StringComparison]::OrdinalIgnoreCase)) {
                throw 'Artwork update checks may edit only the temporary Capture-Artwork.ps1 fixture.'
            }
            ([System.Windows.Automation.SelectionItemPattern](Settings-Control $dialog 'Cover').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
            Start-Sleep -Milliseconds 400
            ([Windows.Automation.SelectionItemPattern](Settings-Control $dialog 'Fit').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)).Select()
            ([Windows.Automation.InvokePattern](Settings-Control $dialog 'Apply fit').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)).Invoke()
            $savedFit = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),'Image fit saved for this face.'
            for ($i=0; $i -lt 50; $i++) {
                if ($null -ne $dialog.FindFirst([Windows.Automation.TreeScope]::Descendants,$savedFit)) { break }
                Start-Sleep -Milliseconds 100
            }
            if ($i -eq 50) { throw 'Owned fit edit did not complete.' }
            ([Windows.Automation.InvokePattern](Settings-Control $dialog 'More artwork actions').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)).Invoke()
            $resetName = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),'Reset this face'
            $owned = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty),([int]$process.Id)
            $resetMatch = New-Object Windows.Automation.AndCondition $resetName,$owned
            $resetItem = $null
            for ($i=0; $i -lt 50; $i++) {
                $resetItem = $dialog.FindFirst([Windows.Automation.TreeScope]::Descendants,$resetMatch)
                if ($null -eq $resetItem -or $resetItem.Current.IsOffscreen) {
                    $roots = [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$owned)
                    foreach ($ownedRoot in $roots) {
                        $resetItem = $ownedRoot.FindFirst([Windows.Automation.TreeScope]::Descendants,$resetMatch)
                        if ($null -ne $resetItem -and !$resetItem.Current.IsOffscreen) { break }
                    }
                }
                if ($null -ne $resetItem -and !$resetItem.Current.IsOffscreen) { break }
                Start-Sleep -Milliseconds 100
            }
            if ($i -eq 50) { throw 'Owned artwork actions menu did not open.' }
            ([Windows.Automation.InvokePattern]$resetItem.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)).Invoke()
            $resetDone = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),'This face was reset. Its placeholder or explicit sample image is shown on the shelf.'
            for ($i=0; $i -lt 50; $i++) {
                if ($null -ne $dialog.FindFirst([Windows.Automation.TreeScope]::Descendants,$resetDone)) { break }
                Start-Sleep -Milliseconds 100
            }
            if ($i -eq 50) { throw 'Owned face reset did not complete.' }
        }
        ([System.Windows.Automation.WindowPattern]$dialog.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)).Close()
        ([System.Windows.Automation.WindowPattern]$settingsDialog.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)).Close()
        $evidence.Artwork = 'PASS: Settings opens the per-game editor; cover and derived spine previews work without credential entry or network requests'
        if ($CheckArtworkUpdates) {
            $currentCaseType = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::Button)
            $currentCases = @($root.FindAll([Windows.Automation.TreeScope]::Descendants,$currentCaseType) |
                Where-Object { $_.Current.AutomationId -like 'demo-*' })
            if ($currentCases.Count -ne $cases.Count) { throw 'A manual artwork edit changed the case count.' }
            for ($i=0; $i -lt $cases.Count; $i++) {
                $current = @($currentCases | Where-Object { $_.Current.AutomationId -eq $cases[$i].Current.AutomationId })
                if ($current.Count -ne 1 -or ($current[0].GetRuntimeId() -join ',') -ne $artworkCaseIds[$i]) {
                    throw 'A manual artwork edit replaced a shelf case.'
                }
            }
            $cases[0].SetFocus(); Start-Sleep -Milliseconds 500
            Save-Capture 'artwork-reset'
            # Button automation exposes the case name, not decorative template text.
            # Sample the unobstructed face margin, away from its centered title.
            $fixtureTints = @{ 'demo-01'='#384F63'; 'demo-02'='#754B67'; 'demo-03'='#7B343B'; 'demo-04'='#8E583A';
                'demo-05'='#46716C'; 'demo-06'='#496B43'; 'demo-07'='#564C7B'; 'demo-08'='#465F82' }
            $expectedTint = [Drawing.ColorTranslator]::FromHtml($fixtureTints[$cases[0].Current.AutomationId])
            $resetImage = [Drawing.Bitmap]::FromFile((Join-Path $OutputDirectory ($Prefix+'-artwork-reset.png')))
            try {
                $faceBounds = $cases[0].Current.BoundingRectangle
                $actualTint = $resetImage.GetPixel([int]($faceBounds.Left-$rect.Left+15*$dpi/96*$itemScale),[int]($faceBounds.Top-$rect.Top+40*$dpi/96*$itemScale))
                if ($actualTint.ToArgb() -ne $expectedTint.ToArgb()) { throw 'The saved face reset did not render the expected fixture fallback.' }
            } finally { $resetImage.Dispose() }
            $evidence.ArtworkUpdates = 'PASS: isolated manual fit/save and face reset update the shelf; all case runtime identities remain stable; selected cover shows fallback'
        }
    }
    if ($CheckMenu) {
        # Clear the case's keyboard ownership before checking pointer-only menu behavior.
        $menu = Open-ShelfMenu
        $menu.SetFocus()
        $cases[0].SetFocus()
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 500
        $menu = Open-ShelfMenu
        if ([Math]::Abs($menu.Current.BoundingRectangle.Width-294*$dpi/96*$itemScale) -gt 2) { throw 'Hover did not reveal the menu.' }
        $menuBounds = $menu.Current.BoundingRectangle
        if ([Math]::Abs($menuBounds.Top-$idle.Top) -gt 1 -or [Math]::Abs($menuBounds.Bottom-$idle.Bottom) -gt 1) {
            throw 'Expanded menu does not retain the case height and alignment.'
        }
        $evidence.MenuHeight = $menuBounds.Height
        $evidence.MenuTop = $menuBounds.Top
        Save-Capture 'menu-hover'
        Start-Sleep -Milliseconds 1200
        if ([Math]::Abs($menu.Current.BoundingRectangle.Width-294*$dpi/96*$itemScale) -gt 2) { throw 'Stationary menu hover collapsed.' }
        foreach ($name in @('Refresh library',('Add game (.exe)'+[char]0x2026),'Settings','Exit Game Shelf')) {
            $control = Find-Control $name
            if ($null -eq $control -or $control.Current.IsOffscreen -or $control.Current.BoundingRectangle.Height -lt 1) { throw "Menu item is hidden or clipped: $name" }
        }
        foreach ($removed in @('Game library','Shelf monitor','Sources','Use desktop','Artwork')) {
            if ($null -ne (Find-Control $removed)) { throw "Infrequent control remains in quick menu: $removed" }
        }
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        $cases[0].SetFocus()
        Start-Sleep -Milliseconds 500
        if ([Math]::Abs($menu.Current.BoundingRectangle.Width-50*$dpi/96*$itemScale) -gt 2) { throw 'Leaving the menu controls did not restore its spine.' }
        $menu.SetFocus()
        Start-Sleep -Milliseconds 500
        if ([Math]::Abs($menu.Current.BoundingRectangle.Width-294*$dpi/96*$itemScale) -gt 2) { throw 'Keyboard focus did not reveal the menu.' }
        Save-Capture 'menu-focus'
        [PreviewDesktop]::SendKey(9,$false)
        [PreviewDesktop]::SendKey(9,$true)
        Start-Sleep -Milliseconds 300
        if (!(Find-Control 'Refresh library').Current.HasKeyboardFocus) { throw 'Tab did not enter the visible menu controls.' }
        $evidence.Menu = 'PASS: physical/stationary hover reveals exactly four quick actions; focus/Tab enters controls; focus exit restores spine'
    }
    if ($CheckInvocation) {
        # Only inert demos or deliberately missing synthetic installations may use this check.
        # An installed user game must never be selected by the capture helper.
        $expected = if ($CheckInvocation -eq 'Demo') { 'visual demo only' } else { 'This game is missing' }
        $title = if ($CheckInvocation -eq 'Demo') { 'Game Shelf' } else { 'Could not launch game' }
        $invocationCase = if ($CheckInvocation -eq 'Demo') {
            $cases | Where-Object { $_.Current.AutomationId -like 'demo-*' } | Select-Object -First 1
        } else {
            $cases | Where-Object { $_.Current.AutomationId -eq 'steam:101' -and $_.Current.Name -eq 'AAA MISSING LAUNCH FIXTURE' } | Select-Object -First 1
        }
        if ($null -eq $invocationCase) { throw 'Only the expected inert demo or missing synthetic case may be invoked.' }
        foreach ($inputMode in @('Click', 'Enter', 'Space', 'Menu Play')) {
            # The launch guard retains an attempted ID for two seconds after completion.
            Start-Sleep -Milliseconds 2200
            [PreviewDesktop]::SetWindowPos($handle,[IntPtr](-1),0,0,0,0,0x43) | Out-Null
            [PreviewDesktop]::SetForegroundWindow($handle) | Out-Null
            $invocationCase.SetFocus()
            Start-Sleep -Milliseconds 500
            if ([PreviewDesktop]::GetForegroundWindow() -ne $handle) { throw 'The owned preview must have keyboard focus.' }
            if ($inputMode -eq 'Menu Play') {
                $play = Open-GameActions $invocationCase
                if ([PreviewDesktop]::FindOwnedWindow($process.Id,$title) -ne [IntPtr]::Zero) { throw 'Right-click launched before choosing Play.' }
                Click-Owned $play
            } elseif ($inputMode -eq 'Click') {
                $face = $invocationCase.Current.BoundingRectangle
                $point = New-Object PreviewDesktop+POINT
                $point.X = [int]($face.Left+$face.Width/2); $point.Y = [int]($face.Top+$face.Height/2)
                [PreviewDesktop]::SetCursorPos($point.X,$point.Y) | Out-Null
                Start-Sleep -Milliseconds 400
                if ([PreviewDesktop]::GetAncestor([PreviewDesktop]::WindowFromPoint($point),2) -ne $handle) { throw 'Case click is obstructed.' }
                [PreviewDesktop]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
                [PreviewDesktop]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
            } else {
                if (!$invocationCase.Current.HasKeyboardFocus) { throw 'The owned case must have keyboard focus.' }
                # Native down/up avoids SendKeys journal-hook differences in Windows PowerShell 5.1.
                $key = if ($inputMode -eq 'Enter') { 0x0d } else { 0x20 }
                [PreviewDesktop]::SendKey($key,$false)
                try { Start-Sleep -Milliseconds 50 } finally { [PreviewDesktop]::SendKey($key,$true) }
            }
            $dialogHandle = [IntPtr]::Zero
            for ($i=0; $i -lt 100; $i++) {
                Start-Sleep -Milliseconds 100
                $dialogHandle = [PreviewDesktop]::FindOwnedWindow($process.Id,$title)
                if ($dialogHandle -ne [IntPtr]::Zero) { break }
            }
            $owner = [uint32]0
            [PreviewDesktop]::GetWindowThreadProcessId($dialogHandle,[ref]$owner) | Out-Null
            if ($dialogHandle -eq [IntPtr]::Zero -or $owner -ne $process.Id) {
                $remaining = Find-GameAction 'Play'
                if ($null -ne $remaining) {
                    $probePoint = New-Object PreviewDesktop+POINT
                    $probePoint.X = [int]($remaining.Current.BoundingRectangle.Left+20); $probePoint.Y = [int]($remaining.Current.BoundingRectangle.Top+10)
                    $probeWindow = [PreviewDesktop]::GetAncestor([PreviewDesktop]::WindowFromPoint($probePoint),2)
                    $probeBounds = New-Object PreviewDesktop+RECT
                    [PreviewDesktop]::GetWindowRect($probeWindow,[ref]$probeBounds) | Out-Null
                    [PreviewDesktop]::SetWindowPos($backdrop.Handle,$probeWindow,$probeBounds.Left,$probeBounds.Top,$probeBounds.Right-$probeBounds.Left,$probeBounds.Bottom-$probeBounds.Top,0x10) | Out-Null
                    Save-Capture 'play-failure' $probeBounds $probeWindow -Popup
                }
                throw "$inputMode did not produce the owned invocation dialog."
            }
            if ($inputMode -ne 'Menu Play' -and $null -ne (Find-GameAction 'Play')) { throw "$inputMode opened actions instead of playing directly." }
            $dialog = [System.Windows.Automation.AutomationElement]::FromHandle($dialogHandle)
            $texts = @($dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' '
            if (!$texts.Contains($expected)) { throw "$inputMode did not show the expected inert or missing-target result." }
            $feedbackLabel = if ($CheckInvocation -eq 'Demo') { 'Demo only' } else { 'Launch failed' }
            if ($invocationCase.Current.ItemStatus -ne $feedbackLabel) { throw "$inputMode did not display the selected case's $feedbackLabel feedback." }
            if ($inputMode -eq 'Click') {
                $dialogBounds = New-Object PreviewDesktop+RECT
                if ([PreviewDesktop]::DwmGetWindowAttribute($dialogHandle,9,[ref]$dialogBounds,16) -ne 0) { throw 'Could not read invocation dialog bounds.' }
                [PreviewDesktop]::SetWindowPos($backdrop.Handle,$dialogHandle,$dialogBounds.Left,$dialogBounds.Top,($dialogBounds.Right-$dialogBounds.Left),($dialogBounds.Bottom-$dialogBounds.Top),0x10) | Out-Null
                Save-Capture 'invocation' $dialogBounds $dialogHandle
            }
            [PreviewDesktop]::SendMessage($dialogHandle,0x0010,[IntPtr]::Zero,[IntPtr]::Zero) | Out-Null
            Start-Sleep -Milliseconds 300
        }
        $evidence.Invocation = "PASS: physical left-click, Enter and Space play directly; right-click opens actions without invoking; menu Play produces the same $CheckInvocation result through the Fluent dialog"
        $evidence.LaunchFeedback = "PASS: each input displays '$feedbackLabel' on the selected case; demos and missing targets never show successful dispatch"
    }
    if ($CheckGameActions) {
        $idCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty),'demo-01'
        $firstCase = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$idCondition)
        if ($null -eq $firstCase) { throw 'Game action checks require the isolated inert demo library.' }
        # Let any terminal launch feedback finish before checking mouse-only popup collapse.
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 2500
        $play = Open-GameActions $firstCase
        foreach ($label in @('Play',('Edit metadata'+[char]0x2026),('Artwork'+[char]0x2026),'Move left','Move right','Remove from shelf')) {
            if ($null -eq (Find-GameAction $label)) { throw "Game action is missing: $label" }
        }
        $point = New-Object PreviewDesktop+POINT
        $point.X = [int]$play.Current.BoundingRectangle.Left+10; $point.Y = [int]$play.Current.BoundingRectangle.Top+10
        $popupHandle = [PreviewDesktop]::GetAncestor([PreviewDesktop]::WindowFromPoint($point),2)
        $popupBounds = New-Object PreviewDesktop+RECT
        [PreviewDesktop]::GetWindowRect($popupHandle,[ref]$popupBounds) | Out-Null
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$popupHandle,$popupBounds.Left,$popupBounds.Top,$popupBounds.Right-$popupBounds.Left,$popupBounds.Bottom-$popupBounds.Top,0x10) | Out-Null
        Save-Capture 'game-actions' $popupBounds $popupHandle -Popup
        # An outside click must dismiss the menu and reach an ordinary owned window.
        $outsideButton = New-Object System.Windows.Forms.Button
        $outsideButton.Text = 'Outside click probe'
        $outsideButton.Bounds = New-Object System.Drawing.Rectangle 4,4,150,32
        $script:outsideClicks = 0
        $outsideButton.Add_Click({ $script:outsideClicks++ })
        $backdrop.Controls.Add($outsideButton)
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,[IntPtr](-1),$rect.Left,$rect.Top,$rect.Right-$rect.Left,$rect.Bottom-$rect.Top,0x10) | Out-Null
        $outsidePoint = $outsideButton.PointToScreen((New-Object System.Drawing.Point 30,16))
        [PreviewDesktop]::SetCursorPos($outsidePoint.X,$outsidePoint.Y) | Out-Null
        [PreviewDesktop]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
        [PreviewDesktop]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
        for ($i=0; $i -lt 30; $i++) {
            [System.Windows.Forms.Application]::DoEvents()
            if ($null -eq (Find-GameAction 'Play') -and $script:outsideClicks -eq 1) { break }
            Start-Sleep -Milliseconds 100
        }
        if ($null -ne (Find-GameAction 'Play') -or $script:outsideClicks -ne 1) { throw 'Outside click did not dismiss the menu and reach its target exactly once.' }
        $backdrop.Controls.Remove($outsideButton); $outsideButton.Dispose()
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$handle,$rect.Left,$rect.Top,$rect.Right-$rect.Left,$rect.Bottom-$rect.Top,0x10) | Out-Null
        $evidence.OutsideClick = 'PASS: one physical outside click closes the game menu and reaches an owned ordinary button once'
        Open-GameActions $firstCase | Out-Null
        # Dismiss a mouse-opened popup and verify it does not pin a focused cover open.
        [PreviewDesktop]::SendKey(0x1b,$false); [PreviewDesktop]::SendKey(0x1b,$true)
        Start-Sleep -Milliseconds 250
        if ($null -ne (Find-GameAction 'Play')) { throw 'Escape did not dismiss game actions.' }
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 600
        if ([Math]::Abs($firstCase.Current.BoundingRectangle.Width-50*$dpi/96*$itemScale) -gt 2) { throw 'Dismissing mouse-opened actions left the case expanded.' }
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$handle,$rect.Left,$rect.Top,$rect.Right-$rect.Left,$rect.Bottom-$rect.Top,0x10) | Out-Null
        Open-GameActions $firstCase | Out-Null
        Click-Owned (Find-GameAction ('Edit metadata'+[char]0x2026))
        $metadataHandle = [PreviewDesktop]::FindOwnedWindow($process.Id,'Edit game metadata')
        if ($metadataHandle -eq [IntPtr]::Zero) { throw 'Metadata action did not open its editor.' }
        $metadataRoot = [System.Windows.Automation.AutomationElement]::FromHandle($metadataHandle)
        function Metadata-Control([string]$Name) {
            $match = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$Name
            return $metadataRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$match)
        }
        ([System.Windows.Automation.ValuePattern](Metadata-Control 'Game title').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue('My Hollow Knight')
        ([System.Windows.Automation.ValuePattern](Metadata-Control 'Game notes').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue('Local notes from the isolated demo check.')
        $metadataBounds = New-Object PreviewDesktop+RECT
        [PreviewDesktop]::DwmGetWindowAttribute($metadataHandle,9,[ref]$metadataBounds,16) | Out-Null
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$metadataHandle,$metadataBounds.Left,$metadataBounds.Top,$metadataBounds.Right-$metadataBounds.Left,$metadataBounds.Bottom-$metadataBounds.Top,0x10) | Out-Null
        Save-Capture 'metadata-editor' $metadataBounds $metadataHandle
        Click-Owned (Metadata-Control 'Save')
        Start-Sleep -Milliseconds 800
        if ([PreviewDesktop]::FindOwnedWindow($process.Id,'Edit game metadata') -ne [IntPtr]::Zero) { throw 'Metadata save did not close the editor.' }
        $saved = Get-Content (Join-Path $captureData 'settings.json') -Raw | ConvertFrom-Json
        if ($saved.metadata.'demo-01'.title -ne 'My Hollow Knight' -or $saved.metadata.'demo-01'.notes -notlike 'Local notes*') { throw 'Metadata was not saved locally.' }
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$handle,$rect.Left,$rect.Top,$rect.Right-$rect.Left,$rect.Bottom-$rect.Top,0x10) | Out-Null
        $firstCase = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$idCondition)
        if ($firstCase.Current.Name -ne 'My Hollow Knight') { throw 'Metadata title did not apply to the shelf.' }
        Open-GameActions $firstCase | Out-Null
        Click-Owned (Find-GameAction 'Move right')
        Start-Sleep -Milliseconds 600
        $saved = Get-Content (Join-Path $captureData 'settings.json') -Raw | ConvertFrom-Json
        if ($saved.gameOrder[0] -ne 'demo-02' -or $saved.gameOrder[1] -ne 'demo-01') { throw 'Move right did not persist the neighbor swap.' }
        $firstCase = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$idCondition)
        Open-GameActions $firstCase | Out-Null
        Click-Owned (Find-GameAction 'Remove from shelf')
        Start-Sleep -Milliseconds 600
        if ($null -ne $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$idCondition)) { throw 'Removed case remains visible.' }
        $saved = Get-Content (Join-Path $captureData 'settings.json') -Raw | ConvertFrom-Json
        if ('demo-01' -notin $saved.hiddenGames -or $saved.metadata.'demo-01'.title -ne 'My Hollow Knight') { throw 'Removal failed to persist or discarded metadata.' }
        Open-ShelfMenu | Out-Null
        Click-Owned (Find-Control 'Settings')
        $settingsHandle = [PreviewDesktop]::FindOwnedWindow($process.Id,'Game Shelf settings')
        $settingsRoot = [System.Windows.Automation.AutomationElement]::FromHandle($settingsHandle)
        # --preview is a session override; retain it explicitly when saving unrelated preferences.
        $desktopToggle = [System.Windows.Automation.TogglePattern](Settings-Control $settingsRoot 'Open on the desktop').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($desktopToggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) { $desktopToggle.Toggle() }
        Settings-Category $settingsRoot 'Library & sources'
        ([Windows.Automation.SelectionItemPattern](Settings-Control $settingsRoot 'Games').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)).Select()
        Click-GameVisibility $settingsRoot 'demo-01' 'Show My Hollow Knight'
        $saveCondition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),'Save'
        Click-Owned ($settingsRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$saveCondition))
        Start-Sleep -Milliseconds 600
        for ($i=0; $i -lt 80; $i++) {
            if ($null -ne $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$idCondition)) { break }
            Start-Sleep -Milliseconds 150
        }
        if ($null -eq $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$idCondition)) { throw 'Settings did not restore the removed case.' }
        # Restart the isolated app, preserving only this capture's temporary data.
        [PreviewDesktop]::SendMessage($handle,0x0010,[IntPtr]::Zero,[IntPtr]::Zero) | Out-Null
        if (!$process.WaitForExit(5000)) { throw 'Owned app did not stop for the metadata restart check.' }
        $process = [Diagnostics.Process]::Start($startOptions)
        $handle = [IntPtr]::Zero
        for ($i=0; $i -lt 60; $i++) {
            Start-Sleep -Milliseconds 200
            $handle = [PreviewDesktop]::FindOwnedWindow($process.Id,'Game Shelf - Preview')
            if ($handle -ne [IntPtr]::Zero) { break }
        }
        if ($handle -eq [IntPtr]::Zero) { throw 'Owned metadata restart did not create a preview.' }
        [PreviewDesktop]::SetWindowPos($handle,[IntPtr](-1),0,0,0,0,0x43) | Out-Null
        [PreviewDesktop]::GetWindowRect($handle,[ref]$rect) | Out-Null
        [PreviewDesktop]::SetWindowPos($backdrop.Handle,$handle,$rect.Left,$rect.Top,$rect.Right-$rect.Left,$rect.Bottom-$rect.Top,0x10) | Out-Null
        [PreviewDesktop]::SetForegroundWindow($handle) | Out-Null
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 1000
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
        $firstCase = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$idCondition)
        if ($null -eq $firstCase -or $firstCase.Current.Name -ne 'My Hollow Knight') { throw 'Metadata title was lost on process restart.' }
        Save-Capture 'metadata-restarted'
        Open-GameActions $firstCase | Out-Null
        Click-Owned (Find-GameAction ('Edit metadata'+[char]0x2026))
        $metadataRoot = [System.Windows.Automation.AutomationElement]::FromHandle([PreviewDesktop]::FindOwnedWindow($process.Id,'Edit game metadata'))
        $notes = [System.Windows.Automation.ValuePattern](Metadata-Control 'Game notes').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        if ($notes.Current.Value -ne 'Local notes from the isolated demo check.') { throw 'Metadata notes were lost on process restart.' }
        ([System.Windows.Automation.WindowPattern]$metadataRoot.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)).Close()
        $evidence.GameActions = 'PASS: physical right-click opens expected actions without Play; Escape/exit collapses mouse focus; edit title/notes saves/applies; Move right persists; Remove hides while preserving metadata; Settings restores the case; fresh process/editor restore title and notes'
    }
    $json = ($evidence | ConvertTo-Json).Replace("`r`n", "`n") + "`n"
    [System.IO.File]::WriteAllText((Join-Path $OutputDirectory "$Prefix-evidence.json"), $json, [System.Text.UTF8Encoding]::new($false))
    $evidence | ConvertTo-Json
} finally {
    if (!$process.HasExited) {
        # Dialog activation can change Process.MainWindowHandle. Close the original owned HWND.
        $cleanupOwner = [uint32]0
        [PreviewDesktop]::GetWindowThreadProcessId($handle,[ref]$cleanupOwner) | Out-Null
        if ($cleanupOwner -eq $process.Id) { [PreviewDesktop]::SendMessage($handle,0x0010,[IntPtr]::Zero,[IntPtr]::Zero) | Out-Null }
        $process.WaitForExit(3000) | Out-Null
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit(3000) | Out-Null }
    }
    if ($null -ne $backdrop) { $backdrop.Close(); $backdrop.Dispose() }
    if ($desktopMinimized) { $shell.UndoMinimizeAll() }
    [PreviewDesktop]::SetCursorPos($originalCursor.X,$originalCursor.Y) | Out-Null
    if ($null -ne $shell) { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    Remove-Item $captureData -Recurse -Force
}

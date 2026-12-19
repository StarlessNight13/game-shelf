# Run after a Release build on an uninterrupted interactive Windows desktop.
[CmdletBinding()]
param(
    [string]$ApplicationPath,
    [string]$OutputDirectory,
    [switch]$Desktop,
    [switch]$Baseline
)
$ErrorActionPreference = 'Stop'
if ($Baseline -and $Desktop) { throw 'The unrestricted baseline check is preview-only.' }
if (!$ApplicationPath) { $ApplicationPath = Join-Path $PSScriptRoot '..\src\GameShelf.App\bin\Release\net10.0-windows\GameShelf.App.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-08\movement' }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class MovementCapture {
 public delegate bool Callback(IntPtr window,IntPtr parameter);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left,Top,Right,Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
 [DllImport("user32.dll")] public static extern bool EnumWindows(Callback callback,IntPtr parameter);
 [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent,Callback callback,IntPtr parameter);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr window,StringBuilder text,int count);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window,out RECT rect);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr window);
 [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr window,IntPtr parent);
 [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr window,ref POINT point);
 [DllImport("user32.dll",EntryPoint="GetWindowLongW")] public static extern int GetStyle(IntPtr window,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongW")] public static extern int SetStyle(IntPtr window,int index,int value);
 [DllImport("user32.dll")] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
 [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
 public static IntPtr Find(uint process,string title) {
  IntPtr found=IntPtr.Zero;
  Callback check=(w,p)=> { uint id; GetWindowThreadProcessId(w,out id); var t=new StringBuilder(256); GetWindowText(w,t,256);
   if(id==process && t.ToString()==title) { found=w; return false; } return true;
  };
  EnumWindows((w,p)=> { check(w,p); if(found==IntPtr.Zero) EnumChildWindows(w,check,p); return found==IntPtr.Zero; },IntPtr.Zero);
  return found;
 }
}
'@
[MovementCapture]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$original = New-Object MovementCapture+POINT
[MovementCapture]::GetCursorPos([ref]$original) | Out-Null
$data = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-movement-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $data | Out-Null
$process = $null; $backdrop = $null; $shell = $null; $minimized = $false
$prefix = if ($Baseline) { 'before' } elseif ($Desktop) { 'desktop' } else { 'preview' }
$start = New-Object Diagnostics.ProcessStartInfo
$start.FileName = (Resolve-Path $ApplicationPath).ProviderPath
$start.UseShellExecute = $false
$mode = if ($Desktop) { '--desktop' } else { '--preview' }
$start.Arguments = '--demo ' + $mode + ' --data-directory "' + $data + '"'
function Wait-Shelf {
    $title = if ($Desktop) { 'Game Shelf - Desktop' } else { 'Game Shelf - Preview' }
    for ($i=0; $i -lt 80; $i++) {
        $script:handle = [MovementCapture]::Find($process.Id,$title)
        if ($handle -ne [IntPtr]::Zero) {
            $script:root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
            Start-Sleep -Milliseconds 600
            return
        }
        if ($process.HasExited) { throw 'Owned app exited before its shelf was ready.' }
        Start-Sleep -Milliseconds 100
    }
    throw "Owned shelf did not appear: $title"
}
function Find-Control($Root,[string]$Name) {
    $match = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$Name
    return $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$match)
}
function Move-Pointer([int]$X,[int]$Y) {
    [MovementCapture]::SetCursorPos($X,$Y) | Out-Null
    Start-Sleep -Milliseconds 180
}
function Bounds {
    $r = New-Object MovementCapture+RECT
    if (![MovementCapture]::GetWindowRect($handle,[ref]$r)) { throw 'Owned shelf bounds unavailable.' }
    return $r
}
function Same-Bounds($A,$B) { return $A.Left -eq $B.Left -and $A.Top -eq $B.Top -and $A.Right -eq $B.Right -and $A.Bottom -eq $B.Bottom }
function Check-Bounds($R) {
    if ($R.Left -lt $work.Left -or $R.Top -lt $work.Top -or $R.Right -gt $work.Right -or $R.Bottom -gt $work.Bottom) {
        throw "Shelf escaped its work area: $($R | ConvertTo-Json -Compress)"
    }
}
function Open-Menu {
    $menu = Find-Control $root 'Shelf menu'
    if ($null -eq $menu) { throw 'Owned shelf menu unavailable.' }
    $r = $menu.Current.BoundingRectangle
    Move-Pointer ([int]($r.Left+$r.Width/2)) ([int]($r.Top+$r.Height/2))
    Start-Sleep -Milliseconds 600
}
function Press-Grip {
    Open-Menu
    $grip = Find-Control $root 'Shelf movement handle'
    if ($null -eq $grip -and $Baseline) {
        $textType = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty),([System.Windows.Automation.ControlType]::Text)
        $grip = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,$textType) | Where-Object {
            $_.Current.Name -like 'GAME SHELF*' -and $_.Current.BoundingRectangle.Height -lt 40 -and $_.Current.BoundingRectangle.Width -gt 100
        } | Select-Object -First 1
    }
    if ($null -eq $grip) { throw 'Owned movement handle unavailable.' }
    $r = $grip.Current.BoundingRectangle
    $point = New-Object MovementCapture+POINT
    $point.X = [int]($r.Left+$r.Width/2); $point.Y = [int]($r.Top+$r.Height/2)
    Move-Pointer $point.X $point.Y
    $owner = [uint32]0
    [MovementCapture]::GetWindowThreadProcessId([MovementCapture]::WindowFromPoint($point),[ref]$owner) | Out-Null
    if ($owner -ne $process.Id) { throw 'Owned movement handle is obstructed.' }
    [MovementCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 150
}
function Release-Grip { [MovementCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 250 }
function Set-Dragging([bool]$Enabled) {
    Open-Menu
    ([System.Windows.Automation.InvokePattern](Find-Control $root 'Settings').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
    for ($i=0; $i -lt 50; $i++) {
        $dialog = [MovementCapture]::Find($process.Id,'Game Shelf settings')
        if ($dialog -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 100
    }
    if ($dialog -eq [IntPtr]::Zero) { throw 'Owned settings dialog unavailable.' }
    $dialogRoot = [System.Windows.Automation.AutomationElement]::FromHandle($dialog)
    foreach ($choice in @(@('Open on the desktop',[bool]$Desktop),@('Enable shelf dragging',$Enabled))) {
        if ($choice[0] -eq 'Enable shelf dragging') {
            $nav = Find-Control $dialogRoot 'Settings categories'
            ([System.Windows.Automation.SelectionItemPattern](Find-Control $nav 'Shelf options').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
            Start-Sleep -Milliseconds 150
        }
        $toggle = [System.Windows.Automation.TogglePattern](Find-Control $dialogRoot $choice[0]).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if (($toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) -ne $choice[1]) { $toggle.Toggle() }
    }
    if ($Enabled) {
        [MovementCapture]::SetForegroundWindow($dialog) | Out-Null
        Start-Sleep -Milliseconds 500
        $r = New-Object MovementCapture+RECT
        [MovementCapture]::GetWindowRect($dialog,[ref]$r) | Out-Null
        Save-Image 'movement-setting' $r
    }
    ([System.Windows.Automation.InvokePattern](Find-Control $dialogRoot 'Save').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
    for ($i=0; $i -lt 80 -and [MovementCapture]::Find($process.Id,'Game Shelf settings') -ne [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 100 }
    Wait-Shelf
    if ((Get-Content (Join-Path $data 'settings.json') -Raw | ConvertFrom-Json).enableShelfDragging -ne $Enabled) { throw 'Movement preference was not saved.' }
}
function Save-Image([string]$State,$R=$work) {
    [System.Windows.Forms.Application]::DoEvents()
    # Reject unrelated overlays before capturing pixels from the neutral backdrop/app.
    foreach ($xFraction in @(0.05,0.25,0.5,0.75,0.95)) {
        foreach ($yFraction in @(0.05,0.25,0.5,0.75,0.95)) {
            $point = New-Object MovementCapture+POINT
            $point.X = [int]($R.Left+($R.Right-$R.Left)*$xFraction)
            $point.Y = [int]($R.Top+($R.Bottom-$R.Top)*$yFraction)
            $hit = [MovementCapture]::WindowFromPoint($point)
            $owner = [uint32]0
            [MovementCapture]::GetWindowThreadProcessId($hit,[ref]$owner) | Out-Null
            if ($hit -ne $backdrop.Handle -and $owner -ne $process.Id) { throw 'An unrelated window obscures the movement capture.' }
        }
    }
    $bitmap = New-Object Drawing.Bitmap ($R.Right-$R.Left),($R.Bottom-$R.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen($R.Left,$R.Top,0,0,$bitmap.Size); $bitmap.Save((Join-Path $OutputDirectory "$prefix-$State.png"),[Drawing.Imaging.ImageFormat]::Png) }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}
try {
    $shell = New-Object -ComObject Shell.Application
    $shell.MinimizeAll(); $minimized = $true
    Start-Sleep -Milliseconds 500
    $process = [Diagnostics.Process]::Start($start)
    Wait-Shelf
    $work = [System.Windows.Forms.Screen]::FromHandle($handle).WorkingArea
    $parent = [MovementCapture]::GetParent($handle)
    $previousContext = [IntPtr]::Zero
    if ($Desktop) { $previousContext = [MovementCapture]::SetThreadDpiAwarenessContext([MovementCapture]::GetWindowDpiAwarenessContext($parent)) }
    try {
        $backdrop = New-Object System.Windows.Forms.Form
        $backdrop.FormBorderStyle = 'None'; $backdrop.StartPosition = 'Manual'; $backdrop.ShowInTaskbar = $false
        $backdrop.BackColor = [Drawing.Color]::FromArgb(32,37,44)
        $backdrop.Bounds = $work
        if ($Desktop) {
            $style = [MovementCapture]::GetStyle($backdrop.Handle,-16)
            [MovementCapture]::SetStyle($backdrop.Handle,-16,($style -band 0x7FFFFFFF) -bor 0x40000000) | Out-Null
            [MovementCapture]::SetParent($backdrop.Handle,$parent) | Out-Null
            $point = New-Object MovementCapture+POINT
            $point.X = $work.Left; $point.Y = $work.Top
            [MovementCapture]::ScreenToClient($parent,[ref]$point) | Out-Null
            [MovementCapture]::SetWindowPos($backdrop.Handle,$handle,$point.X,$point.Y,$work.Width,$work.Height,0x50) | Out-Null
        } else {
            $backdrop.Show(); [MovementCapture]::SetWindowPos($handle,[IntPtr](-1),0,0,0,0,0x43) | Out-Null
            [MovementCapture]::SetForegroundWindow($handle) | Out-Null
        }
    } finally { if ($Desktop) { [MovementCapture]::SetThreadDpiAwarenessContext($previousContext) | Out-Null } }
    Start-Sleep -Milliseconds 700
    $initial = Bounds
    Press-Grip
    Move-Pointer ($work.Left+1) ($work.Top+1)
    Release-Grip
    $locked = Bounds
    if ($Baseline) {
        if (Same-Bounds $initial $locked) { throw 'Baseline no longer reproduces unrestricted title dragging.' }
        if ($locked.Left -ge $work.Left -and $locked.Top -ge $work.Top) { throw 'Baseline did not cross the screen edge.' }
        Save-Image 'unrestricted-edge'
        $result = 'Baseline reproduced: title dragging is enabled by default and moves the shelf beyond a work-area edge.'
    } else {
        if (!(Same-Bounds $initial $locked)) { throw 'Default-locked shelf moved during physical dragging.' }
        Save-Image 'locked'
        Set-Dragging $true
        if ($Desktop) { [MovementCapture]::SetWindowPos($backdrop.Handle,$handle,0,0,0,0,0x13) | Out-Null }
        Press-Grip
        $corners = @(@(($work.Left+1),($work.Top+1),'top-left'),@(($work.Right-1),($work.Top+1),'top-right'),
            @(($work.Right-1),($work.Bottom+30),'bottom-right'),@(($work.Left+1),($work.Bottom+30),'bottom-left'))
        foreach ($corner in $corners) {
            Move-Pointer $corner[0] $corner[1]
            $r = Bounds; Check-Bounds $r
            if (($corner[2] -like '*left' -and $r.Left -ne $work.Left) -or ($corner[2] -like '*right' -and $r.Right -ne $work.Right) -or
                ($corner[2] -like 'top-*' -and $r.Top -ne $work.Top) -or ($corner[2] -like 'bottom-*' -and $r.Bottom -ne $work.Bottom)) { throw "Shelf did not stop at $($corner[2])." }
            Save-Image $corner[2]
        }
        $edge = Bounds
        Move-Pointer ($work.Left+13) ($work.Bottom+18)
        $reversed = Bounds
        if ($reversed.Left -ne $edge.Left+12 -or $reversed.Top -ne $edge.Top-12) { throw 'Reversing from the edge did not move immediately.' }
        Release-Grip
        Move-Pointer ($work.Right-1) ($work.Top+1)
        if (!(Same-Bounds $reversed (Bounds))) { throw 'Shelf kept moving after mouse-up.' }
        Set-Dragging $false
        $beforeRelock = Bounds
        Press-Grip; Move-Pointer ($work.Right-1) ($work.Top+1); Release-Grip
        if (!(Same-Bounds $beforeRelock (Bounds))) { throw 'Explicitly locked shelf still moves.' }
        Set-Dragging $true
        # Restart only our isolated demo process and check the persisted option physically.
        $owner = [MovementCapture]::Find($process.Id, $(if ($Desktop) { 'Game Shelf - Desktop controls' } else { 'Game Shelf - Preview' }))
        [MovementCapture]::SendMessage($owner,0x0010,[IntPtr]::Zero,[IntPtr]::Zero) | Out-Null
        if (!$process.WaitForExit(5000)) { throw 'Owned app did not exit for the restart check.' }
        $process = [Diagnostics.Process]::Start($start); Wait-Shelf
        if ($Desktop) { [MovementCapture]::SetWindowPos($backdrop.Handle,$handle,0,0,0,0,0x13) | Out-Null }
        else { [MovementCapture]::SetWindowPos($handle,[IntPtr](-1),0,0,0,0,0x43) | Out-Null; [MovementCapture]::SetForegroundWindow($handle) | Out-Null }
        $restarted = Bounds
        Press-Grip
        Move-Pointer ($work.Left+1) ($work.Top+1)
        Release-Grip
        if (Same-Bounds $restarted (Bounds)) { throw 'Restart lost explicitly enabled dragging.' }
        Check-Bounds (Bounds)
        Save-Image 'restarted-edge'
        $result = 'PASS: default lock, explicit Fluent setting/save, all four physical edge stops, immediate reversal, mouse-up release, relock and fresh-process enabled movement.'
    }
    $evidence = [ordered]@{ Windows=[Environment]::OSVersion.Version.ToString(); Dpi=[MovementCapture]::GetDpiForWindow($handle);
        Mode=$prefix; WorkArea=$work; Initial=$initial; DefaultDrag=$locked; Final=(Bounds); Result=$result;
        Capture='Actual CopyFromScreen over an owned neutral backdrop; isolated inert demo data; user startup and games untouched.' }
    [IO.File]::WriteAllText((Join-Path $OutputDirectory "$prefix-evidence.json"),(($evidence | ConvertTo-Json -Depth 4).Replace("`r`n","`n")+"`n"),[Text.UTF8Encoding]::new($false))
    $evidence | ConvertTo-Json -Depth 4
} finally {
    Release-Grip
    if ($null -ne $process -and !$process.HasExited) {
        $owner = [MovementCapture]::Find($process.Id, $(if ($Desktop) { 'Game Shelf - Desktop controls' } else { 'Game Shelf - Preview' }))
        if ($owner -ne [IntPtr]::Zero) { [MovementCapture]::SendMessage($owner,0x0010,[IntPtr]::Zero,[IntPtr]::Zero) | Out-Null }
        if (!$process.WaitForExit(3000)) { $process.Kill(); $process.WaitForExit(3000) | Out-Null }
    }
    if ($null -ne $backdrop) { $backdrop.Close(); $backdrop.Dispose() }
    if ($minimized) { $shell.UndoMinimizeAll() }
    [MovementCapture]::SetCursorPos($original.X,$original.Y) | Out-Null
    if ($null -ne $shell) { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    Remove-Item $data -Recurse -Force
}

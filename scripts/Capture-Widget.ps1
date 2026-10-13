# Interactive Windows verification. Uses inert demos, temporary data and owned probe windows.
[CmdletBinding()]
param([string]$ApplicationPath, [string]$BaselinePath, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
if (!$ApplicationPath) { $ApplicationPath = Join-Path $PSScriptRoot '..\src\GameShelf.App\bin\Release\net10.0-windows\GameShelf.App.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-08\widget' }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class WidgetCapture {
 public delegate bool Callback(IntPtr w,IntPtr p);
 public delegate void EventCallback(IntPtr hook,uint ev,IntPtr w,int obj,int child,uint thread,uint time);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left,Top,Right,Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
 [DllImport("user32.dll")] public static extern bool EnumWindows(Callback cb,IntPtr p);
 [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr w,Callback cb,IntPtr p);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr w,StringBuilder t,int n);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w,out uint id);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w,out RECT r);
 [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr w);
 [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr w,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int cx,int cy,uint flags);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
 [DllImport("user32.dll")] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr w);
 [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr w,IntPtr parent);
 [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr w,ref POINT p);
 [DllImport("user32.dll",EntryPoint="GetWindowLongW")] public static extern int GetStyle(IntPtr w,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongW")] public static extern int SetStyle(IntPtr w,int index,int value);
 [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,EventCallback cb,uint process,uint thread,uint flags);
 [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
 public static List<uint> ShownOwners = new List<uint>();
 public static EventCallback Shown = (h,e,w,o,c,t,ms) => {
  if(o!=0 || c!=0 || GetAncestor(w,2)!=w) return;
  var title=new StringBuilder(256); GetWindowText(w,title,256);
  if(!title.ToString().StartsWith("Game Shelf - ")) return;
  uint id; GetWindowThreadProcessId(w,out id); ShownOwners.Add(id);
 };
 public static IntPtr Find(uint process,string title) {
  IntPtr found=IntPtr.Zero;
  Callback check=(w,p)=> { uint id; GetWindowThreadProcessId(w,out id); var text=new StringBuilder(256); GetWindowText(w,text,256);
   if(id==process && text.ToString()==title) {found=w; return false;} return true; };
  EnumWindows((w,p)=> {check(w,p); if(found==IntPtr.Zero) EnumChildWindows(w,check,IntPtr.Zero); return found==IntPtr.Zero;},IntPtr.Zero);
  return found;
 }
}
'@
[WidgetCapture]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$stage = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-widget-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $stage | Out-Null
$process = $null; $duplicate = $null; $backdrop = $null; $probe = $null; $overlay = $null; $shell = $null; $minimized = $false
$cursor = New-Object WidgetCapture+POINT
[WidgetCapture]::GetCursorPos([ref]$cursor) | Out-Null
$oldForeground = [WidgetCapture]::GetForegroundWindow()
$hook = [WidgetCapture]::SetWinEventHook(0x8002,0x8002,[IntPtr]::Zero,[WidgetCapture]::Shown,0,0,0)
if ($hook -eq [IntPtr]::Zero) { throw 'Could not observe startup visibility.' }
$evidence = [ordered]@{ os = [Environment]::OSVersion.VersionString; checks = @(); cpuSamples = @() }
function Pump([int]$Milliseconds) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.ElapsedMilliseconds -lt $Milliseconds) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 25 }
}
function Wait-For([scriptblock]$Condition, [string]$Failure) {
    for ($i=0; $i -lt 100; $i++) { if (& $Condition) { return }; Pump 100 }
    throw $Failure
}
function Check([bool]$Condition, [string]$Name) {
    if (!$Condition) { throw $Name }; $evidence.checks += $Name; Write-Output ('PASS: ' + $Name)
}
function Start-Owned([string]$Path, [string]$Arguments) {
    $folder = Join-Path $stage ([Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $folder | Out-Null
    Copy-Item (Join-Path (Split-Path (Resolve-Path $Path).ProviderPath) '*') $folder -Recurse
    $options = New-Object Diagnostics.ProcessStartInfo
    $options.FileName = Join-Path $folder 'GameShelf.App.exe'; $options.UseShellExecute = $false
    $options.Arguments = '--demo --data-directory "' + (Join-Path $folder 'user-data') + '" ' + $Arguments
    [Diagnostics.Process]::Start($options)
}
function Stop-Owned {
    if ($null -ne $process -and !$process.HasExited) { $process.Kill(); $process.WaitForExit(5000) | Out-Null }
}
function Capture([string]$Name) {
    Pump 100
    $bitmap = New-Object Drawing.Bitmap ($rect.Right-$rect.Left),($rect.Bottom-$rect.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen($rect.Left,$rect.Top,0,0,$bitmap.Size); $bitmap.Save((Join-Path $OutputDirectory ($Name + '.png')),[Drawing.Imaging.ImageFormat]::Png) }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}
function Measure-Cpu([string]$State) {
    $process.Refresh(); $before = $process.TotalProcessorTime.TotalMilliseconds
    $timer = [Diagnostics.Stopwatch]::StartNew(); Pump 10000; $process.Refresh()
    $cpu = $process.TotalProcessorTime.TotalMilliseconds-$before
    $evidence.cpuSamples += [ordered]@{ state = $State; durationMilliseconds = $timer.ElapsedMilliseconds;
        cpuMilliseconds = $cpu; percentOfOneCore = [Math]::Round(100*$cpu/$timer.ElapsedMilliseconds,3);
        workingSetBytes = $process.WorkingSet64 }
}
function Make-Probe([string]$Text, [Drawing.Rectangle]$Bounds) {
    $form = New-Object Windows.Forms.Form
    $form.Text = 'Owned widget capture probe'; $form.FormBorderStyle = 'None'; $form.StartPosition = 'Manual'
    $form.ShowInTaskbar = $false; $form.Bounds = $Bounds; $form.BackColor = [Drawing.Color]::FromArgb(62,69,80)
    $label = New-Object Windows.Forms.Label
    $label.Text = $Text; $label.Dock = 'Fill'; $label.TextAlign = 'MiddleCenter'; $label.ForeColor = [Drawing.Color]::White
    $form.Controls.Add($label); return $form
}
try {
    $shell = New-Object -ComObject Shell.Application; $shell.MinimizeAll(); $minimized = $true; Pump 600
    [WidgetCapture]::SetCursorPos(200,200) | Out-Null
    if ($BaselinePath) {
        $process = Start-Owned $BaselinePath '--preview'
        Wait-For { [WidgetCapture]::Find($process.Id,'Game Shelf - Preview') -ne [IntPtr]::Zero } 'Baseline preview did not start.'
        $baseline = [WidgetCapture]::Find($process.Id,'Game Shelf - Preview'); Pump 1200
        $rect = New-Object WidgetCapture+RECT; [WidgetCapture]::GetWindowRect($baseline,[ref]$rect) | Out-Null
        $backdrop = Make-Probe '' (New-Object Drawing.Rectangle $rect.Left,$rect.Top,($rect.Right-$rect.Left),($rect.Bottom-$rect.Top))
        $backdrop.BackColor = [Drawing.Color]::FromArgb(32,37,44)
        [WidgetCapture]::SetWindowPos($backdrop.Handle,$baseline,$rect.Left,$rect.Top,($rect.Right-$rect.Left),($rect.Bottom-$rect.Top),0x50) | Out-Null
        Capture 'before-preview'; Measure-Cpu 'baseline-preview-idle'; Stop-Owned
        $backdrop.Close(); $backdrop.Dispose(); $backdrop=$null
    }
    # No mode flag: verify the executable's fresh desktop default, not just --desktop.
    $process = Start-Owned $ApplicationPath ''
    Wait-For { [WidgetCapture]::Find($process.Id,'Game Shelf - Desktop') -ne [IntPtr]::Zero } 'Default launch did not attach the desktop widget.'
    $child = [WidgetCapture]::Find($process.Id,'Game Shelf - Desktop'); Pump 900
    $owner = [WidgetCapture]::Find($process.Id,'Game Shelf - Desktop controls')
    Check (![WidgetCapture]::IsWindowVisible($owner) -and ![WidgetCapture]::ShownOwners.Contains([uint32]$process.Id)) 'Fresh desktop startup never showed a foreground preview owner'
    $rect = New-Object WidgetCapture+RECT; [WidgetCapture]::GetWindowRect($child,[ref]$rect) | Out-Null
    $evidence.shelfBounds = [ordered]@{ left = $rect.Left; top = $rect.Top; right = $rect.Right; bottom = $rect.Bottom }
    $parent = [WidgetCapture]::GetParent($child)
    $previousDpi = [WidgetCapture]::SetThreadDpiAwarenessContext([WidgetCapture]::GetWindowDpiAwarenessContext($parent))
    try {
        $backdrop = Make-Probe '' (New-Object Drawing.Rectangle $rect.Left,$rect.Top,($rect.Right-$rect.Left),($rect.Bottom-$rect.Top))
        $backdrop.BackColor = [Drawing.Color]::FromArgb(32,37,44)
        $backdropHandle = $backdrop.Handle
        [WidgetCapture]::SetStyle($backdropHandle,-16,([WidgetCapture]::GetStyle($backdropHandle,-16) -band 0x7FFFFFFF) -bor 0x40000000) | Out-Null
        [WidgetCapture]::SetParent($backdropHandle,$parent) | Out-Null
    } finally { [WidgetCapture]::SetThreadDpiAwarenessContext($previousDpi) | Out-Null }
    $origin = New-Object WidgetCapture+POINT; $origin.X=$rect.Left; $origin.Y=$rect.Top
    # Map the neutral backdrop into the real Explorer parent's coordinates.
    [WidgetCapture]::ScreenToClient($parent,[ref]$origin) | Out-Null
    [WidgetCapture]::SetWindowPos($backdropHandle,$child,$origin.X,$origin.Y,($rect.Right-$rect.Left),($rect.Bottom-$rect.Top),0x50) | Out-Null
    Pump 600; Capture 'after-desktop-idle'; Measure-Cpu 'desktop-idle'
    $root = [Windows.Automation.AutomationElement]::FromHandle($child)
    $buttons = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::Button)
    $cases = @($root.FindAll([Windows.Automation.TreeScope]::Descendants,$buttons) | Where-Object { $_.Current.AutomationId -like 'demo-*' } | Sort-Object { $_.Current.BoundingRectangle.Left })
    if ($cases.Count -ne 8) { throw 'Expected eight inert demo cases.' }
    $first = $cases[0].Current.BoundingRectangle
    $probe = Make-Probe 'NORMAL WINDOW' (New-Object Drawing.Rectangle ([int]$first.Left),([int]$first.Top+70),330,180)
    $probe.Show(); Pump 300
    $point = New-Object WidgetCapture+POINT; $point.X=[int]$first.Left+15; $point.Y=[int]$first.Top+120
    Wait-For { [WidgetCapture]::GetAncestor([WidgetCapture]::WindowFromPoint($point),2) -eq $probe.Handle } 'Ordinary probe never covered the shelf hit point.'
    Check ([WidgetCapture]::GetAncestor([WidgetCapture]::WindowFromPoint($point),2) -eq $probe.Handle) 'An ordinary window covers the widget and receives input'
    Check ([WidgetCapture]::IsWindowVisible($child)) 'An ordinary window leaves the widget beneath it'
    Capture 'after-ordinary-window'
    $probe.WindowState = 'Minimized'; Pump 400
    Wait-For { [WidgetCapture]::WindowFromPoint($point) -eq $child } 'Minimized probe never exposed the shelf hit point.'
    Check ([WidgetCapture]::WindowFromPoint($point) -eq $child) 'Minimizing the ordinary window exposes the shelf'
    $probe.WindowState = 'Normal'; Pump 300
    $screen = [Windows.Forms.Screen]::FromHandle($child)
    $evidence.monitorBounds = $screen.Bounds.ToString(); $evidence.workArea = $screen.WorkingArea.ToString()
    $probe.Controls[0].Text = 'FULLSCREEN APP - SHELF PAUSED'
    $probe.Controls[0].Dock = 'None'
    $probe.Controls[0].Bounds = New-Object Drawing.Rectangle 0,($rect.Top-$screen.Bounds.Top+40),$screen.Bounds.Width,80
    $probe.Bounds = $screen.Bounds; [WidgetCapture]::SetForegroundWindow($probe.Handle) | Out-Null
    Wait-For { ![WidgetCapture]::IsWindowVisible($child) } 'Fullscreen app did not pause/hide the widget.'
    Capture 'after-fullscreen-paused'; Measure-Cpu 'fullscreen-paused'
    $overlay = Make-Probe 'ORDINARY WINDOW OVER FULLSCREEN' (New-Object Drawing.Rectangle ([int]$first.Left),([int]$first.Top+70),330,180)
    $overlay.Show(); [WidgetCapture]::SetForegroundWindow($overlay.Handle) | Out-Null; Pump 400
    Check (![WidgetCapture]::IsWindowVisible($child)) 'Fullscreen remains paused when an ordinary window takes foreground'
    $overlay.Close(); $overlay.Dispose(); $overlay=$null
    $probe.Bounds = $screen.WorkingArea
    Wait-For { [WidgetCapture]::IsWindowVisible($child) } 'Leaving fullscreen did not resume the widget.'
    Check ([WidgetCapture]::GetForegroundWindow() -ne $child) 'Leaving fullscreen resumes without activating the shelf'
    $probe.Bounds = $screen.Bounds
    Wait-For { ![WidgetCapture]::IsWindowVisible($child) } 'Reentering fullscreen did not pause the widget.'
    $duplicateOptions = New-Object Diagnostics.ProcessStartInfo
    $duplicateOptions.FileName = $process.MainModule.FileName; $duplicateOptions.UseShellExecute=$false
    $duplicateOptions.Arguments = '--data-directory "' + (Join-Path (Split-Path $process.MainModule.FileName) 'user-data') + '"'
    $duplicate = [Diagnostics.Process]::Start($duplicateOptions)
    Check ($duplicate.WaitForExit(5000) -and ![WidgetCapture]::IsWindowVisible($owner) -and ![WidgetCapture]::IsWindowVisible($child)) 'Duplicate activation cannot raise a paused widget'
    $probe.WindowState='Minimized'
    Wait-For { [WidgetCapture]::IsWindowVisible($child) } 'Minimizing fullscreen did not resume the widget.'
    Capture 'after-resumed'
    $after = New-Object WidgetCapture+RECT; [WidgetCapture]::GetWindowRect($child,[ref]$after) | Out-Null
    Check ($after.Left -eq $rect.Left -and $after.Top -eq $rect.Top) 'Resume preserves widget placement'
    $probe.WindowState='Normal'; [WidgetCapture]::SetForegroundWindow($probe.Handle) | Out-Null
    Wait-For { ![WidgetCapture]::IsWindowVisible($child) } 'Restoring fullscreen did not pause again.'
    Stop-Owned
    $process = Start-Owned $ApplicationPath ''
    Wait-For { [WidgetCapture]::Find($process.Id,'Game Shelf - Desktop') -ne [IntPtr]::Zero } 'Startup behind fullscreen failed.'
    $child = [WidgetCapture]::Find($process.Id,'Game Shelf - Desktop'); Pump 900
    Check (![WidgetCapture]::IsWindowVisible($child) -and ![WidgetCapture]::ShownOwners.Contains([uint32]$process.Id) -and
        [WidgetCapture]::GetForegroundWindow() -eq $probe.Handle) 'Startup behind fullscreen stays paused without taking focus'
    $probe.Close(); $probe.Dispose(); $probe=$null
    Wait-For { [WidgetCapture]::IsWindowVisible($child) } 'Closing fullscreen did not resume the widget.'
    Check (![WidgetCapture]::ShownOwners.Contains([uint32]$process.Id)) 'Fullscreen close resumes only the Explorer widget'
    Capture 'after-fullscreen-closed'
    $evidence | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $OutputDirectory 'evidence.json') -Encoding UTF8
} finally {
    Stop-Owned
    if ($duplicate -and !$duplicate.HasExited) { $duplicate.Kill(); $duplicate.WaitForExit(5000) | Out-Null }
    if ($probe) { $probe.Close(); $probe.Dispose() }
    if ($overlay) { $overlay.Close(); $overlay.Dispose() }
    if ($backdrop) { $backdrop.Close(); $backdrop.Dispose() }
    [WidgetCapture]::UnhookWinEvent($hook) | Out-Null
    if ($minimized) { $shell.UndoMinimizeAll() }
    [WidgetCapture]::SetCursorPos($cursor.X,$cursor.Y) | Out-Null
    [WidgetCapture]::SetForegroundWindow($oldForeground) | Out-Null
    Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
}

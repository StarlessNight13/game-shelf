# External process sampling on an interactive Windows desktop. Only isolated inert demos.
[CmdletBinding()]
param(
    [string]$ApplicationPath,
    [ValidateRange(0,32)][int]$MonitorIndex = 0,
    [switch]$Background,
    [Parameter(Mandatory)][ValidateSet('Preview', 'Desktop', 'Occluded', 'Fullscreen', 'Resumed')][string]$Scenario,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateRange(1,3600)][int]$DurationSeconds = 60,
    [ValidateRange(0,300)][int]$WarmupSeconds = 10,
    [ValidateRange(1,10)][int]$Repetitions = 3,
    [ValidateRange(100,10000)][int]$SampleMilliseconds = 1000
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Run on an interactive Windows desktop.' }
if (!$ApplicationPath) { $ApplicationPath = Join-Path $PSScriptRoot '..\src\GameShelf.App\bin\Release\net10.0-windows\GameShelf.App.exe' }
$ApplicationPath = (Resolve-Path $ApplicationPath).ProviderPath
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
foreach ($extension in @('csv','json')) {
    if (Test-Path (Join-Path $OutputDirectory ($Scenario + '.' + $extension))) {
        throw 'Samples already exist for this scenario. Choose a fresh output directory.'
    }
}
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
if ($Background -and $Scenario -eq 'Preview') { throw 'Background preview sampling is unavailable: preview startup activates its window. Use a desktop scenario.' }
Add-Type -ReferencedAssemblies System.Windows.Forms -WarningAction SilentlyContinue -TypeDefinition @'
public class ShelfBackgroundProbe : System.Windows.Forms.Form {
 protected override bool ShowWithoutActivation { get { return true; } }
 protected override System.Windows.Forms.CreateParams CreateParams {
  get { var p=base.CreateParams; p.ExStyle |= 0x08000000; return p; }
 }
}
'@
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class ShelfPerformanceCapture {
 public delegate bool Callback(IntPtr w, IntPtr p);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
 [DllImport("user32.dll")] public static extern bool EnumWindows(Callback c, IntPtr p);
 [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr w, Callback c, IntPtr p);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr w, StringBuilder t, int n);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w, out uint id);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out RECT r);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr w);
 [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr p, uint flags);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w, uint message, IntPtr wp, IntPtr lp);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
 public static IntPtr Find(uint process, string title) {
  IntPtr found=IntPtr.Zero;
  Callback check=(w,p)=> { uint id; GetWindowThreadProcessId(w,out id); var t=new StringBuilder(256); GetWindowText(w,t,256);
   if(id==process && t.ToString()==title) { found=w; return false; } return true; };
  EnumWindows((w,p)=> { check(w,p); if(found==IntPtr.Zero) EnumChildWindows(w,check,IntPtr.Zero); return found==IntPtr.Zero; },IntPtr.Zero);
  return found;
 }
}
'@
[ShelfPerformanceCapture]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$screens = @([Windows.Forms.Screen]::AllScreens | Sort-Object @{ Expression = { !$_.Primary } }, DeviceName)
if ($MonitorIndex -ge $screens.Count) { throw 'The selected monitor is unavailable.' }
$selectedScreen = $screens[$MonitorIndex]
if ($Background -and $selectedScreen.Primary) { throw 'Select a secondary display for background sampling.' }
$cursor = New-Object ShelfPerformanceCapture+POINT
[ShelfPerformanceCapture]::GetCursorPos([ref]$cursor) | Out-Null
$foreground = [ShelfPerformanceCapture]::GetForegroundWindow()
$shell = $null; $process = $null; $probe = $null; $minimized = $false
$stage = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-performance-' + [Guid]::NewGuid().ToString('N'))
$samples = New-Object 'Collections.Generic.List[object]'
$runs = New-Object 'Collections.Generic.List[object]'
function Pump([int]$Milliseconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.ElapsedMilliseconds -lt $Milliseconds) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 25 }
}
function Wait-For([scriptblock]$Condition, [string]$Failure) {
    for ($i=0; $i -lt 100; $i++) { if (& $Condition) { return }; Pump 100 }
    throw $Failure
}
function Require-State {
    if ($process.HasExited) { throw 'The measured process exited.' }
    $currentBounds = New-Object ShelfPerformanceCapture+RECT
    if (![ShelfPerformanceCapture]::GetWindowRect($handle,[ref]$currentBounds) -or !$selectedScreen.WorkingArea.Contains([Drawing.Rectangle]::FromLTRB($currentBounds.Left,$currentBounds.Top,$currentBounds.Right,$currentBounds.Bottom))) { throw 'The shelf left the selected monitor.' }
    $visible = [ShelfPerformanceCapture]::IsWindowVisible($handle)
    if ($visible -eq ($Scenario -eq 'Fullscreen')) { throw 'Shelf visibility changed during the sample.' }
    if ($null -ne $probe -and !$probe.Visible) { throw 'The owned occlusion/fullscreen probe disappeared.' }
    if ($null -ne $probe) {
        $center = New-Object ShelfPerformanceCapture+POINT
        $center.X = [int](($rect.Left+$rect.Right)/2); $center.Y = [int](($rect.Top+$rect.Bottom)/2)
        if ([ShelfPerformanceCapture]::WindowFromPoint($center) -ne $probe.Handle) { throw 'The owned probe no longer covers the shelf.' }
    }
}
try {
    New-Item -ItemType Directory $stage | Out-Null
    # Local staging also permits sampling a build stored on a WSL/network share.
    $binaries = Join-Path $stage 'binaries'
    New-Item -ItemType Directory $binaries | Out-Null
    Copy-Item (Join-Path (Split-Path $ApplicationPath) '*') $binaries -Recurse
    $executableHash = (Get-FileHash (Join-Path $binaries 'GameShelf.App.exe') -Algorithm SHA256).Hash
    $assemblyHash = (Get-FileHash (Join-Path $binaries 'GameShelf.App.dll') -Algorithm SHA256).Hash
    if (!$Background) {
        $shell = New-Object -ComObject Shell.Application
        $shell.MinimizeAll(); $minimized = $true; Pump 600
        [ShelfPerformanceCapture]::SetCursorPos(($selectedScreen.WorkingArea.Left+100),($selectedScreen.WorkingArea.Top+100)) | Out-Null
    }
    for ($repetition=1; $repetition -le $Repetitions; $repetition++) {
        $data = Join-Path $stage ('run-' + $repetition)
        $options = New-Object Diagnostics.ProcessStartInfo
        $options.FileName = Join-Path $binaries 'GameShelf.App.exe'; $options.UseShellExecute = $false
        $options.WorkingDirectory = $binaries
        $mode = if ($Scenario -eq 'Preview') { '--preview' } else { '--desktop' }
        $options.Arguments = '--demo ' + $mode + ' --monitor ' + $MonitorIndex + ' --data-directory "' + $data + '"'
        $process = [Diagnostics.Process]::Start($options)
        $title = if ($Scenario -eq 'Preview') { 'Game Shelf - Preview' } else { 'Game Shelf - Desktop' }
        $handle = [IntPtr]::Zero
        Wait-For {
            if ($Background) {
                $fallback = [ShelfPerformanceCapture]::Find($process.Id,'Game Shelf - Preview')
                if ($fallback -ne [IntPtr]::Zero -and [ShelfPerformanceCapture]::IsWindowVisible($fallback)) { throw 'Desktop attachment fell back to preview; background sampling stopped.' }
            }
            $script:handle = [ShelfPerformanceCapture]::Find($process.Id,$title)
            $handle -ne [IntPtr]::Zero -and [ShelfPerformanceCapture]::IsWindowVisible($handle)
        } 'Requested shelf mode did not start.'
        $rect = New-Object ShelfPerformanceCapture+RECT
        if (![ShelfPerformanceCapture]::GetWindowRect($handle,[ref]$rect)) { throw 'Cannot read shelf placement.' }
        $screen = [Windows.Forms.Screen]::FromHandle($handle)
        if ($screen.DeviceName -ne $selectedScreen.DeviceName -or !$selectedScreen.WorkingArea.Contains([Drawing.Rectangle]::FromLTRB($rect.Left,$rect.Top,$rect.Right,$rect.Bottom))) { throw 'The shelf is outside the selected monitor work area.' }
        if ($Scenario -in @('Occluded','Fullscreen','Resumed')) {
            $probe = if ($Background) { New-Object ShelfBackgroundProbe } else { New-Object Windows.Forms.Form }
            $probe.Text = 'Owned Game Shelf performance probe'; $probe.ShowInTaskbar = $false
            $probe.FormBorderStyle = 'None'; $probe.StartPosition = 'Manual'; $probe.BackColor = [Drawing.Color]::FromArgb(62,69,80)
            $probe.Bounds = if ($Scenario -eq 'Occluded') { New-Object Drawing.Rectangle ($rect.Left-10),($rect.Top-10),($rect.Right-$rect.Left+20),($rect.Bottom-$rect.Top+20) } else { $screen.Bounds }
            $probe.Show()
            if (!$Background) { [ShelfPerformanceCapture]::SetForegroundWindow($probe.Handle) | Out-Null }
            if ($Scenario -ne 'Occluded') {
                Wait-For { ![ShelfPerformanceCapture]::IsWindowVisible($handle) } 'Fullscreen did not suspend the shelf.'
                if ($Scenario -eq 'Resumed') {
                    $probe.Close(); $probe.Dispose(); $probe = $null
                    Wait-For { [ShelfPerformanceCapture]::IsWindowVisible($handle) } 'Shelf did not resume.'
                }
            }
        }
        Pump ($WarmupSeconds*1000); Require-State
        $process.Refresh(); $cpuBefore = $process.TotalProcessorTime.TotalMilliseconds
        $cpuPrevious = $cpuBefore
        $watch = [Diagnostics.Stopwatch]::StartNew(); $previousTime = 0.0
        while ($watch.Elapsed.TotalSeconds -lt $DurationSeconds) {
            Pump ([int][Math]::Min($SampleMilliseconds,[Math]::Ceiling($DurationSeconds*1000-$watch.Elapsed.TotalMilliseconds)))
            Require-State; $process.Refresh()
            $now = $watch.Elapsed.TotalMilliseconds; $cpu = $process.TotalProcessorTime.TotalMilliseconds
            $samples.Add([pscustomobject][ordered]@{
                scenario=$Scenario; repetition=$repetition; processId=$process.Id; elapsedMilliseconds=$now
                intervalMilliseconds=($now-$previousTime); cpuMilliseconds=($cpu-$cpuPrevious)
                wholeSystemCpuPercent=(100*($cpu-$cpuPrevious)/($now-$previousTime)/[Environment]::ProcessorCount)
                privateBytes=$process.PrivateMemorySize64; workingSetBytes=$process.WorkingSet64
                handles=$process.HandleCount; gdiObjects=[ShelfPerformanceCapture]::GetGuiResources($process.Handle,0)
                userObjects=[ShelfPerformanceCapture]::GetGuiResources($process.Handle,1)
            })
            $cpuPrevious = $cpu; $previousTime = $now
        }
        $runs.Add([pscustomobject][ordered]@{ repetition=$repetition; processId=$process.Id; durationMilliseconds=$previousTime
            cpuMilliseconds=($cpuPrevious-$cpuBefore); wholeSystemCpuPercent=(100*($cpuPrevious-$cpuBefore)/$previousTime/[Environment]::ProcessorCount)
            dpi=[ShelfPerformanceCapture]::GetDpiForWindow($handle) })
        Write-Output ("Measured {0}, repetition {1}: {2:N4}% whole-system CPU" -f $Scenario,$repetition,$runs[$runs.Count-1].wholeSystemCpuPercent)
        if ($null -ne $probe) { $probe.Close(); $probe.Dispose(); $probe = $null }
        # WM_CLOSE reaches the real app's shutdown/dispose paths; kill only as a cleanup fallback.
        $controllerTitle = if ($Scenario -eq 'Preview') { 'Game Shelf - Preview' } else { 'Game Shelf - Desktop controls' }
        $controller = [ShelfPerformanceCapture]::Find($process.Id,$controllerTitle)
        if ($controller -eq [IntPtr]::Zero -or ![ShelfPerformanceCapture]::PostMessage($controller,0x10,[IntPtr]::Zero,[IntPtr]::Zero)) { throw 'Cannot close the measured controller.' }
        if (!$process.WaitForExit(5000)) { $process.Kill(); $process.WaitForExit(); throw 'Measured app did not exit normally.' }
        $process.Dispose(); $process = $null
    }
    $samples | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $OutputDirectory ($Scenario + '.csv'))
    [ordered]@{
        capturedUtc=[DateTime]::UtcNow.ToString('o'); os=[Environment]::OSVersion.VersionString
        logicalProcessors=[Environment]::ProcessorCount; executableSha256=$executableHash
        applicationAssemblySha256=$assemblyHash
        scenario=$Scenario; warmupSeconds=$WarmupSeconds; requestedDurationSeconds=$DurationSeconds
        monitorIndex=$MonitorIndex; monitor=$selectedScreen.DeviceName; background=[bool]$Background
        sampleMilliseconds=$SampleMilliseconds; displays=@([Windows.Forms.Screen]::AllScreens | ForEach-Object { [ordered]@{ bounds=$_.Bounds.ToString(); primary=$_.Primary } })
        notes='External sampler; fresh isolated demos per run, no saved credential or installed-library scan. CPU is process CPU-time delta / wall time / logical processors. Memory/handles are snapshots. No frame pacing, GPU, managed allocation, network trace or in-process timer count is measured. Owned ordinary/fullscreen windows; no exclusive game. Background mode uses a secondary monitor without minimizing, cursor movement or activation/restoration; primary user activity can cause native event work and is uncontrolled. Interactive mode temporarily minimizes/restores windows. AC/power/background load must be recorded separately. CSV without JSON is an incomplete run.'
        runs=@($runs.ToArray())
    } | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 (Join-Path $OutputDirectory ($Scenario + '.json'))
} finally {
    # Preserve completed raw samples even if a later run is interrupted or fails.
    try {
        if ($samples.Count -gt 0) { $samples | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $OutputDirectory ($Scenario + '.csv')) }
    } finally {
        if ($null -ne $probe) { $probe.Close(); $probe.Dispose() }
        if ($null -ne $process) { if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }; $process.Dispose() }
        if ($minimized) { $shell.UndoMinimizeALL() }
        if (!$Background) {
            [ShelfPerformanceCapture]::SetCursorPos($cursor.X,$cursor.Y) | Out-Null
            if ($foreground -ne [IntPtr]::Zero) { [ShelfPerformanceCapture]::SetForegroundWindow($foreground) | Out-Null }
        }
        if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
        if ($null -ne $shell) { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    }
}

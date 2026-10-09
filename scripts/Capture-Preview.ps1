# Run in Windows PowerShell on an interactive Windows desktop after a Release build.
[CmdletBinding()]
param(
    [string]$ApplicationPath,
    [string]$OutputDirectory,
    [string]$Prefix = 'after',
    [int]$MonitorIndex = 0,
    [switch]$CheckInteraction
)
$ErrorActionPreference = 'Stop'
if (!$ApplicationPath) { $ApplicationPath = Join-Path $PSScriptRoot '..\src\GameShelf.App\bin\Release\net10.0-windows\GameShelf.App.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-01' }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PreviewDesktop {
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
}
'@
[PreviewDesktop]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$originalCursor = New-Object PreviewDesktop+POINT
[PreviewDesktop]::GetCursorPos([ref]$originalCursor) | Out-Null
$process = Start-Process -FilePath (Resolve-Path $ApplicationPath).Path -PassThru
$backdrop = $null
try {
    for ($i=0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) { throw 'Preview exited before capture.' }
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { break }
    }
    $handle = $process.MainWindowHandle
    if ($handle -eq [IntPtr]::Zero) { throw 'Preview window was not created.' }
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

    function Save-Capture([string]$State) {
        [System.Windows.Forms.Application]::DoEvents()
        $bitmap = New-Object System.Drawing.Bitmap ($rect.Right-$rect.Left),($rect.Bottom-$rect.Top)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.CopyFromScreen($rect.Left,$rect.Top,0,0,$bitmap.Size)
            $bitmap.Save((Join-Path $OutputDirectory "$Prefix-$State.png"),[System.Drawing.Imaging.ImageFormat]::Png)
        } finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
    [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
    Start-Sleep -Milliseconds 500
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    $condition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty),([System.Windows.Automation.ControlType]::Button)
    $cases = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition) | Where-Object { $_.Current.BoundingRectangle.Height -gt 100 } | Sort-Object { $_.Current.BoundingRectangle.Left })
    if ($cases.Count -eq 0) { throw 'No preview cases found.' }
    [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
    Start-Sleep -Milliseconds 500
    Save-Capture 'idle'
    $idle = $cases[0].Current.BoundingRectangle
    [PreviewDesktop]::SetCursorPos([int]($idle.Left+$idle.Width/2),[int]($idle.Top+$idle.Height/2)) | Out-Null
    Start-Sleep -Milliseconds 600
    Save-Capture 'hover'
    $hover = $cases[0].Current.BoundingRectangle
    $dpi = [PreviewDesktop]::GetDpiForWindow($handle)
    $evidence = [ordered]@{
        Windows = [Environment]::OSVersion.Version.ToString()
        Dpi = $dpi
        Monitor = $screen.DeviceName
        WindowWidth = $rect.Right-$rect.Left
        WindowHeight = $rect.Bottom-$rect.Top
        CaseCount = $cases.Count
        IdleWidth = $idle.Width
        IdleHeight = $idle.Height
        HoverWidth = $hover.Width
        HoverHeight = $hover.Height
        Interaction = 'Not requested'
    }
    if ($CheckInteraction) {
        Start-Sleep -Milliseconds 1200
        if ([Math]::Abs($cases[0].Current.BoundingRectangle.Width-$hover.Width) -gt 1) {
            throw 'Stationary pointer lost the expanded case.'
        }
        foreach ($case in $cases) {
            $bounds = $case.Current.BoundingRectangle
            [PreviewDesktop]::SetCursorPos([int]($bounds.Left+$bounds.Width/2),[int]($bounds.Top+$bounds.Height/2)) | Out-Null
            Start-Sleep -Milliseconds 400
            if ([Math]::Abs($case.Current.BoundingRectangle.Width-294*$dpi/96) -gt 2) {
                Save-Capture 'failure'
                $sizes = @($cases | ForEach-Object { "$($_.Current.Name):$($_.Current.BoundingRectangle.Width)" }) -join ', '
                throw "Mouse sweep failed to expand $($case.Current.Name), width $($case.Current.BoundingRectangle.Width). All: $sizes"
            }
        }
        Save-Capture 'last-hover'
        [PreviewDesktop]::SetCursorPos($rect.Right+10,$rect.Top) | Out-Null
        Start-Sleep -Milliseconds 500
        if (@($cases | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Width-50*$dpi/96) -gt 2 }).Count -ne 0) {
            throw 'Mouse exit left a case expanded.'
        }
        $cases[0].SetFocus()
        Start-Sleep -Milliseconds 500
        Save-Capture 'focus'
        if ([Math]::Abs($cases[0].Current.BoundingRectangle.Width-294*$dpi/96) -gt 2) {
            throw 'Keyboard focus failed to expand the first case.'
        }
        $evidence.Interaction = 'PASS: stationary hover, full mouse sweep, last cover, exit collapse and keyboard focus'
    }
    $json = ($evidence | ConvertTo-Json).Replace("`r`n", "`n") + "`n"
    [System.IO.File]::WriteAllText((Join-Path $OutputDirectory "$Prefix-evidence.json"), $json, [System.Text.UTF8Encoding]::new($false))
    $evidence | ConvertTo-Json
} finally {
    if (!$process.HasExited) { $process.CloseMainWindow() | Out-Null }
    if ($null -ne $backdrop) { $backdrop.Close(); $backdrop.Dispose() }
    [PreviewDesktop]::SetCursorPos($originalCursor.X,$originalCursor.Y) | Out-Null
}

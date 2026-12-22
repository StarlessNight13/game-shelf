# Actual Windows settings/tray/restart checks using an isolated user-data folder and inert demos.
[CmdletBinding()]
param([string]$ApplicationPath, [string]$OutputDirectory, [switch]$IsolateDesktop,
    [ValidateRange(50,150)][int]$ItemSizePercent = 100)
$ErrorActionPreference = 'Stop'
if (!$ApplicationPath) { $ApplicationPath = Join-Path $PSScriptRoot '..\src\GameShelf.App\bin\Release\net10.0-windows\GameShelf.App.exe' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-06' }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class SettingsCapture {
 public delegate bool Callback(IntPtr w,IntPtr p);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left,Top,Right,Bottom; }
 [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
 [DllImport("user32.dll")] public static extern bool EnumWindows(Callback callback,IntPtr parameter);
 [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr w,Callback callback,IntPtr parameter);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr w,StringBuilder text,int size);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w,out uint process);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w,out RECT rect);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
 [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr w,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
 [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr w,uint msg,IntPtr a,IntPtr b);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr w);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
 public static IntPtr Find(uint process,string title,bool children=false) {
  IntPtr found=IntPtr.Zero;
  Callback check=(w,p)=> { uint id; GetWindowThreadProcessId(w,out id); var t=new StringBuilder(256); GetWindowText(w,t,256);
   if (id==process && t.ToString()==title) { found=w; return false; } return true; };
  EnumWindows((w,p)=> { if(children) EnumChildWindows(w,check,IntPtr.Zero); else check(w,p); return found==IntPtr.Zero; },IntPtr.Zero);
  return found;
 }
}
'@
[SettingsCapture]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$data = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-settings-capture-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $data | Out-Null
# This helper starts in Preview, then verifies saved Desktop mode on later restarts.
[IO.File]::WriteAllText((Join-Path $data 'settings.json'), '{"version":1,"desktopMode":false,"usageSortingEnabled":false}')
$options = New-Object Diagnostics.ProcessStartInfo
$options.FileName = (Resolve-Path $ApplicationPath).ProviderPath
$options.UseShellExecute = $false
$options.Arguments = '--data-directory "' + $data + '"'
$process = $null; $duplicate = $null; $backdrop = $null; $shell = $null; $minimized = $false
$cursor = New-Object SettingsCapture+POINT
[SettingsCapture]::GetCursorPos([ref]$cursor) | Out-Null
function Wait-For([scriptblock]$Condition, [string]$Failure) {
    for ($i=0; $i -lt 80; $i++) { if (& $Condition) { return }; Start-Sleep -Milliseconds 150 }
    throw $Failure
}
function Element($Root, [string]$Name) {
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$Name
    $element = $Root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
    if ($null -eq $element) { throw "Control unavailable: $Name" }; return $element
}
function Invoke($Root, [string]$Name) {
    if ($Name -in @('Settings','Use desktop')) {
        $menu = Element $Root 'Shelf menu'
        $menu.SetFocus()
        Start-Sleep -Milliseconds 400
    }
    ([Windows.Automation.InvokePattern](Element $Root $Name).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)).Invoke()
}
function Select-Category($Root, [string]$Name) {
    $nav = Element $Root 'Settings categories'
    ([Windows.Automation.SelectionItemPattern](Element $nav $Name).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)).Select()
    Start-Sleep -Milliseconds 150
}
function Select-Games($Root) {
    Select-Category $Root 'Library & sources'
    ([Windows.Automation.SelectionItemPattern](Element $Root 'Games').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)).Select()
}
function Save-And-Close($Root) {
    Invoke $Root 'Save'
    Wait-For { !(Element $Root 'Save').Current.IsEnabled } 'Settings did not finish saving.'
    # Save stays disabled only once the draft has been saved. Cancel closes without reverting that save.
    Wait-For { (Element $Root 'Preview').Current.IsEnabled } 'Settings did not finish applying.'
    if ((Element $Root 'Save').Current.IsEnabled) { throw 'Settings save failed.' }
    Invoke $Root 'Cancel'
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf settings') -eq [IntPtr]::Zero } 'Settings did not close.'
}
function Set-Checked($Root, [string]$Name, [bool]$Value) {
    $nameCondition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$Name
    $typeCondition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::CheckBox)
    $condition = New-Object Windows.Automation.AndCondition $nameCondition,$typeCondition
    $checkbox = $Root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
    if ($null -eq $checkbox) { throw "Checkbox unavailable: $Name" }
    $pattern = [Windows.Automation.TogglePattern]$checkbox.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    if (($pattern.Current.ToggleState -eq [Windows.Automation.ToggleState]::On) -ne $Value) { $pattern.Toggle() }
}
function Reveal-Row($Row) {
    $pattern = $null
    if ($Row.TryGetCurrentPattern([Windows.Automation.VirtualizedItemPattern]::Pattern,[ref]$pattern)) {
        ([Windows.Automation.VirtualizedItemPattern]$pattern).Realize()
    }
    $pattern = $null
    if ($Row.TryGetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern,[ref]$pattern)) {
        ([Windows.Automation.ScrollItemPattern]$pattern).ScrollIntoView()
    }
    Start-Sleep -Milliseconds 100
}
function Case-Rows($List) {
    # Fluent rows are virtualized. The item-container pattern enumerates logical
    # entries, including those whose controls have not yet been realized.
    $container = [Windows.Automation.ItemContainerPattern]$List.GetCurrentPattern([Windows.Automation.ItemContainerPattern]::Pattern)
    $previous = $null
    for ($i=0; $i -lt 10000; $i++) {
        $row = $container.FindItemByProperty($previous,$null,$null)
        if ($null -eq $row) { return }
        Write-Output $row
        $previous = $row
    }
    throw 'Case enumeration exceeded its bound.'
}
function Find-Case-Row($List, [string]$AutomationId) {
    $rows = @(Case-Rows $List)
    foreach ($row in $rows) {
        if ($row.GetCurrentPropertyValue([Windows.Automation.AutomationElement]::AutomationIdProperty) -eq $AutomationId) { return $row }
    }
    # AutomationId can be empty until a virtualized row is realized.
    foreach ($row in $rows) {
        Reveal-Row $row
        if ($row.GetCurrentPropertyValue([Windows.Automation.AutomationElement]::AutomationIdProperty) -eq $AutomationId) { return $row }
    }
    throw "Game row unavailable: $AutomationId"
}
function Invoke-Game-Visibility($Root, [string]$AutomationId, [string]$ButtonName) {
    $row = Find-Case-Row (Element $Root 'Case order and visibility') $AutomationId
    Reveal-Row $row
    $button = $null
    for ($i=0; $i -lt 80; $i++) {
        $nameCondition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$ButtonName
        $button = $row.FindFirst([Windows.Automation.TreeScope]::Descendants,$nameCondition)
        if ($null -ne $button -and $button.Current.IsEnabled -and !$button.Current.IsOffscreen) { break }
        if ($i % 10 -eq 9) { Reveal-Row $row }
        Start-Sleep -Milliseconds 100
    }
    if ($null -eq $button -or !$button.Current.IsEnabled -or $button.Current.IsOffscreen) {
        throw "Visibility button unavailable for ${AutomationId}: $ButtonName"
    }
    ([Windows.Automation.InvokePattern]$button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)).Invoke()
    $expectedName = if ($ButtonName -like 'Hide *') { 'Show ' + $ButtonName.Substring(5) } else { 'Hide ' + $ButtonName.Substring(5) }
    for ($i=0; $i -lt 80; $i++) {
        $nameCondition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty),$expectedName
        if ($null -ne $row.FindFirst([Windows.Automation.TreeScope]::Descendants,$nameCondition)) { return }
        Start-Sleep -Milliseconds 100
    }
    throw "Visibility change did not apply for $AutomationId."
}
function Capture([IntPtr]$Window, [string]$Name) {
    $ownerId = [uint32]0; [SettingsCapture]::GetWindowThreadProcessId($Window,[ref]$ownerId) | Out-Null
    if ($ownerId -ne $process.Id) { throw 'Capture target is not owned by the test app.' }
    $bounds = New-Object SettingsCapture+RECT
    [SettingsCapture]::GetWindowRect($Window,[ref]$bounds) | Out-Null
    [SettingsCapture]::SetWindowPos($backdrop.Handle,$Window,$bounds.Left,$bounds.Top,$bounds.Right-$bounds.Left,$bounds.Bottom-$bounds.Top,0x10) | Out-Null
    [SettingsCapture]::SetWindowPos($Window,[IntPtr](-1),0,0,0,0,0x43) | Out-Null
    Start-Sleep -Milliseconds 500
    foreach ($xf in @(0.1,0.5,0.9)) { foreach ($yf in @(0.1,0.5,0.9)) {
        $p = New-Object SettingsCapture+POINT
        $p.X = [int]($bounds.Left+($bounds.Right-$bounds.Left)*$xf); $p.Y = [int]($bounds.Top+($bounds.Bottom-$bounds.Top)*$yf)
        $hit = [SettingsCapture]::GetAncestor([SettingsCapture]::WindowFromPoint($p),2)
        if ($hit -ne $Window -and $hit -ne $backdrop.Handle) { throw 'An unrelated window obscures the capture.' }
    } }
    $bitmap = New-Object Drawing.Bitmap ($bounds.Right-$bounds.Left),($bounds.Bottom-$bounds.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen($bounds.Left,$bounds.Top,0,0,$bitmap.Size); $bitmap.Save((Join-Path $OutputDirectory "$Name.png"),[Drawing.Imaging.ImageFormat]::Png) }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}
function Case-Ids([IntPtr]$Window) {
    $root = [Windows.Automation.AutomationElement]::FromHandle($Window)
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::Button)
    return @($root.FindAll([Windows.Automation.TreeScope]::Descendants,$condition) | Where-Object { $_.Current.AutomationId -like 'demo-*' } |
        Sort-Object { $_.Current.BoundingRectangle.Left } | ForEach-Object { $_.Current.AutomationId })
}
function Check-CaseSize([IntPtr]$Window) {
    $root = [Windows.Automation.AutomationElement]::FromHandle($Window)
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),'demo-02'
    $case = $root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
    if ($null -eq $case) { throw 'Scaled fixture case is missing.' }
    $scale = $ItemSizePercent / 100 * ([SettingsCapture]::GetDpiForWindow($Window) / 96.0)
    $bounds = $case.Current.BoundingRectangle
    if ([Math]::Abs($bounds.Width - 50 * $scale) -gt 2 -or [Math]::Abs($bounds.Height - 430 * $scale) -gt 2) {
        throw 'Actual Windows spine bounds do not match the saved item size.'
    }
}
function Stop-Owned {
    if ($null -eq $process -or $process.HasExited) { return }
    $main = [SettingsCapture]::Find($process.Id,'Game Shelf - Preview')
    if ($main -eq [IntPtr]::Zero) { $main = [SettingsCapture]::Find($process.Id,'Game Shelf - Desktop controls') }
    if ($main -ne [IntPtr]::Zero) { [SettingsCapture]::SendMessage($main,0x0010,[IntPtr]::Zero,[IntPtr]::Zero) | Out-Null }
    $process.WaitForExit(3000) | Out-Null
    if (!$process.HasExited) { $process.Kill(); $process.WaitForExit(3000) | Out-Null }
}
function Open-TrayMenu {
    $tray = [SettingsCapture]::Find($process.Id,'Game Shelf tray')
    if ($tray -eq [IntPtr]::Zero) { throw 'Native tray window is missing.' }
    [SettingsCapture]::SetCursorPos(800,300) | Out-Null
    [SettingsCapture]::SendMessage($tray,0x8001,[IntPtr]::Zero,[IntPtr]0x7b) | Out-Null
    Start-Sleep -Milliseconds 300
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty),([int]$process.Id)
    $roots = [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$condition)
    foreach ($candidate in $roots) {
        try { $item = Element $candidate 'Show controls'; return $candidate } catch { }
    }
    throw 'Actual tray popup is missing.'
}
function Click-Menu($Menu, [string]$Name) {
    $item = Element $Menu $Name
    $bounds = $item.Current.BoundingRectangle
    $point = New-Object SettingsCapture+POINT
    $point.X = [int]($bounds.Left+$bounds.Width/2); $point.Y = [int]($bounds.Top+$bounds.Height/2)
    $hitId = [uint32]0
    [SettingsCapture]::GetWindowThreadProcessId([SettingsCapture]::WindowFromPoint($point),[ref]$hitId) | Out-Null
    if ($hitId -ne $process.Id) { throw 'An unrelated window obstructs the tray action.' }
    [SettingsCapture]::SetCursorPos($point.X,$point.Y) | Out-Null
    [SettingsCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [SettingsCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}
try {
    if ($IsolateDesktop) { $shell = New-Object -ComObject Shell.Application; $shell.MinimizeAll(); $minimized = $true; Start-Sleep -Milliseconds 500 }
    $backdrop = New-Object Windows.Forms.Form
    $backdrop.FormBorderStyle = 'None'; $backdrop.ShowInTaskbar = $false
    $backdrop.BackColor = [Drawing.Color]::FromArgb(32,37,44); $backdrop.Show()
    $process = [Diagnostics.Process]::Start($options)
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf - Preview') -ne [IntPtr]::Zero } 'Preview did not open.'
    $main = [SettingsCapture]::Find($process.Id,'Game Shelf - Preview')
    Start-Sleep -Milliseconds 1200
    $root = [Windows.Automation.AutomationElement]::FromHandle($main)
    Invoke $root 'Settings'
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf settings') -ne [IntPtr]::Zero } 'Settings did not open.'
    $dialogHandle = [SettingsCapture]::Find($process.Id,'Game Shelf settings')
    $dialog = [Windows.Automation.AutomationElement]::FromHandle($dialogHandle)
    Capture $dialogHandle 'settings-dialog'
    foreach ($category in @('Shelf options','Library & sources','Artwork')) {
        Select-Category $dialog $category
        if ($category -eq 'Shelf options') {
            ([Windows.Automation.RangeValuePattern](Element $dialog 'Shelf item size').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)).SetValue($ItemSizePercent)
        }
        Capture $dialogHandle ('settings-' + $category.Split(' ')[0].ToLowerInvariant())
    }
    Select-Category $dialog 'General'
    $originalDialog = New-Object SettingsCapture+RECT
    [SettingsCapture]::GetWindowRect($dialogHandle,[ref]$originalDialog) | Out-Null
    $dialogScale = [SettingsCapture]::GetDpiForWindow($dialogHandle)/96.0
    [SettingsCapture]::SetWindowPos($dialogHandle,[IntPtr]::Zero,0,0,[int](700*$dialogScale),[int](550*$dialogScale),0x16) | Out-Null
    Start-Sleep -Milliseconds 250
    foreach ($footer in @('Save','Cancel',('Reset settings'+[char]0x2026))) {
        if ((Element $dialog $footer).Current.IsOffscreen) { throw "Minimum-size Settings hides $footer" }
    }
    Capture $dialogHandle 'settings-minimum'
    [SettingsCapture]::SetWindowPos($dialogHandle,[IntPtr]::Zero,0,0,$originalDialog.Right-$originalDialog.Left,$originalDialog.Bottom-$originalDialog.Top,0x16) | Out-Null
    Start-Sleep -Milliseconds 250
    Select-Category $dialog 'Shelf options'
    ([Windows.Automation.RangeValuePattern](Element $dialog 'Horizontal position').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)).SetValue(0.25)
    ([Windows.Automation.RangeValuePattern](Element $dialog 'Bottom offset').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)).SetValue(40)
    Select-Games $dialog
    Capture $dialogHandle 'settings-library-games'
    Invoke-Game-Visibility $dialog 'demo-01' 'Hide HOLLOW KNIGHT'
    $list = Element $dialog 'Case order and visibility'
    $items = @(Case-Rows $list)
    Reveal-Row $items[$items.Count-1]
    ([Windows.Automation.SelectionItemPattern]$items[$items.Count-1].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)).Select()
    Invoke $items[$items.Count-1] 'Move up'
    Save-And-Close $dialog
    $preferences = Get-Content (Join-Path $data 'settings.json') -Raw | ConvertFrom-Json
    if ([Math]::Abs($preferences.shelfItemScale * 100 - $ItemSizePercent) -gt 0.01) { throw 'Shelf item size was not saved.' }
    $expected = @('demo-02','demo-03','demo-04','demo-05','demo-06','demo-08','demo-07')
    Wait-For { ((Case-Ids $main) -join ',') -eq ($expected -join ',') } 'Saved order/visibility did not apply to the shelf.'
    [SettingsCapture]::SetCursorPos(200,200) | Out-Null
    Capture $main 'managed-shelf'
    Check-CaseSize $main
    $savedBounds = New-Object SettingsCapture+RECT
    [SettingsCapture]::GetWindowRect($main,[ref]$savedBounds) | Out-Null
    Stop-Owned
    $process = [Diagnostics.Process]::Start($options)
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf - Preview') -ne [IntPtr]::Zero } 'Restart did not open.'
    $main = [SettingsCapture]::Find($process.Id,'Game Shelf - Preview'); Start-Sleep -Milliseconds 1200
    if (((Case-Ids $main) -join ',') -ne ($expected -join ',')) { throw 'Restart lost order/hidden preferences.' }
    $restartedBounds = New-Object SettingsCapture+RECT
    [SettingsCapture]::GetWindowRect($main,[ref]$restartedBounds) | Out-Null
    if ($savedBounds.Left -ne $restartedBounds.Left -or $savedBounds.Top -ne $restartedBounds.Top -or
        ($savedBounds.Right-$savedBounds.Left) -ne ($restartedBounds.Right-$restartedBounds.Left) -or
        ($savedBounds.Bottom-$savedBounds.Top) -ne ($restartedBounds.Bottom-$restartedBounds.Top)) { throw 'Restart lost shelf position or size.' }
    Check-CaseSize $main
    Capture $main 'restarted-shelf'
    Write-Output 'PASS: saved case order/visibility survived process restart.'
    $root = [Windows.Automation.AutomationElement]::FromHandle($main)
    Invoke $root 'Settings'
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf settings') -ne [IntPtr]::Zero } 'Settings did not open for desktop choice.'
    $modeDialog = [Windows.Automation.AutomationElement]::FromHandle([SettingsCapture]::Find($process.Id,'Game Shelf settings'))
    Set-Checked $modeDialog 'Open on the desktop' $true
    Save-And-Close $modeDialog
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf - Desktop',$true) -ne [IntPtr]::Zero } 'Desktop attachment failed.'
    $main = [SettingsCapture]::Find($process.Id,'Game Shelf - Desktop controls')
    $menu = Open-TrayMenu
    Capture ([IntPtr]$menu.Current.NativeWindowHandle) 'tray-menu'
    Write-Output 'PASS: actual native tray popup captured.'
    Click-Menu $menu 'Hide desktop controls'
    if ([SettingsCapture]::IsWindowVisible($main)) { throw 'Tray hide did not hide desktop controls.' }
    Write-Output 'PASS: physical tray menu click hid desktop controls.'
    $duplicate = [Diagnostics.Process]::Start($options)
    if (!$duplicate.WaitForExit(5000)) { throw 'Duplicate instance did not exit.' }
    $child = [SettingsCapture]::Find($process.Id,'Game Shelf - Desktop',$true)
    $desktopRoot = [Windows.Automation.AutomationElement]::FromHandle($child)
    $shelfMenu = Element $desktopRoot 'Shelf menu'
    $expandedMenuMinimum = 250 * $ItemSizePercent / 100 * ([SettingsCapture]::GetDpiForWindow($child) / 96.0)
    Wait-For { $shelfMenu.Current.BoundingRectangle.Width -gt $expandedMenuMinimum } 'Duplicate launch did not reveal the shelf menu.'
    Check-CaseSize $child
    if ([SettingsCapture]::IsWindowVisible($main)) { throw 'Duplicate launch restored an external toolbar owner.' }
    Write-Output 'PASS: duplicate launch exited and revealed the desktop shelf menu.'
    $menu = Open-TrayMenu; Click-Menu $menu 'Hide desktop controls'
    $menu = Open-TrayMenu; Click-Menu $menu 'Refresh library'
    Start-Sleep -Milliseconds 1500
    if ([SettingsCapture]::IsWindowVisible($main)) { throw 'Hidden refresh unexpectedly showed controls.' }
    Write-Output 'PASS: physical tray refresh retained hidden controls.'
    $menu = Open-TrayMenu; Click-Menu $menu 'Exit'
    if (!$process.WaitForExit(5000)) { throw 'Hidden tray exit did not stop the process.' }
    $options.Arguments += ' --logon'
    $process = [Diagnostics.Process]::Start($options)
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf - Desktop',$true) -ne [IntPtr]::Zero } 'Saved desktop mode did not restore for logon-style launch.'
    $main = [SettingsCapture]::Find($process.Id,'Game Shelf - Desktop controls')
    Wait-For { ![SettingsCapture]::IsWindowVisible($main) } 'Logon-style launch did not hide successful desktop controls.'
    $child = [SettingsCapture]::Find($process.Id,'Game Shelf - Desktop',$true)
    if (((Case-Ids $child) -join ',') -ne ($expected -join ',')) { throw 'Logon-style launch lost saved cases.' }
    Write-Output 'PASS: logon-style process launch restored the saved desktop shelf and hid controls.'
    $menu = Open-TrayMenu; Click-Menu $menu 'Preview mode'
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf - Preview') -ne [IntPtr]::Zero } 'Tray preview did not restore preview.'
    $main = [SettingsCapture]::Find($process.Id,'Game Shelf - Preview')
    if (((Case-Ids $main) -join ',') -ne ($expected -join ',')) { throw 'Hidden refresh lost preferences.' }
    $menu = Open-TrayMenu; Click-Menu $menu ('Settings' + [char]0x2026)
    Wait-For { [SettingsCapture]::Find($process.Id,'Game Shelf settings') -ne [IntPtr]::Zero } 'Tray settings did not open.'
    $dialog = [Windows.Automation.AutomationElement]::FromHandle([SettingsCapture]::Find($process.Id,'Game Shelf settings'))
    Select-Games $dialog
    $visibilityList = Element $dialog 'Case order and visibility'
    foreach ($row in @(Case-Rows $visibilityList)) {
        Reveal-Row $row
        if ($row.Current.Name -match '^(.+), .+$' -and $row.Current.Name -notlike '*Hidden') {
            Invoke $row ('Hide ' + $Matches[1])
        }
    }
    Save-And-Close $dialog
    if ((Case-Ids $main).Count -ne 0) { throw 'Hiding all games left a visible case.' }
    $root = [Windows.Automation.AutomationElement]::FromHandle($main)
    (Element $root 'Shelf menu').SetFocus()
    Start-Sleep -Milliseconds 500
    foreach ($name in @('Settings',('Add game (.exe)'+[char]0x2026),'Refresh library')) {
        $item = Element $root $name
        if (!$item.Current.IsEnabled -or $item.Current.IsOffscreen) { throw "Empty shelf lost its controls: $name" }
    }
    Capture $main 'empty-shelf-menu'
    Write-Output 'PASS: empty shelf retains usable menu controls.'
    $observedDpi = [SettingsCapture]::GetDpiForWindow($main)
    $exit = Element $root 'Exit Game Shelf'
    $exitBounds = $exit.Current.BoundingRectangle
    [SettingsCapture]::SetCursorPos([int]($exitBounds.Left+$exitBounds.Width/2),[int]($exitBounds.Top+$exitBounds.Height/2)) | Out-Null
    [SettingsCapture]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [SettingsCapture]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    if (!$process.WaitForExit(5000)) { throw 'Shelf menu exit did not fully stop the process.' }
    $evidence = [ordered]@{ Windows = [Environment]::OSVersion.Version.ToString(); Dpi = $observedDpi
        ItemSizePercent = $ItemSizePercent
        ItemSize = 'PASS: the actual size slider saves its percentage, applies to preview/desktop and survives a fresh process with unchanged shelf bounds'
        Settings = 'PASS: actual Fluent dialog retains footer actions at minimum size; virtualized rows save order/hidden cases, chosen monitor and position; fresh process restores them'
        Tray = 'PASS: native callback opens actual menu; physical clicks hide, refresh, preview, settings and exit'
        Instance = 'PASS: duplicate process exits and reveals the desktop shelf menu while the independent owner stays hidden'
        EmptyShelf = 'PASS: hiding every case retains refresh/add/settings controls; physical shelf-menu exit stops the app'
        LogonMode = 'PASS: --logon restores the saved desktop preference and hides controls after successful attachment'
        Limitations = 'No reboot/logon or actual Explorer restart performed; tray icon click itself is not exercised; startup checkbox is never enabled' }
    $json = ($evidence | ConvertTo-Json).Replace("`r`n", "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'settings-evidence.json'),$json,[Text.UTF8Encoding]::new($false))
    $evidence | ConvertTo-Json
} finally {
    Stop-Owned
    if ($null -ne $duplicate -and !$duplicate.HasExited) { $duplicate.Kill() }
    if ($null -ne $backdrop) { $backdrop.Close(); $backdrop.Dispose() }
    if ($minimized) { $shell.UndoMinimizeAll() }
    [SettingsCapture]::SetCursorPos($cursor.X,$cursor.Y) | Out-Null
    if ($null -ne $shell) { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    Remove-Item $data -Recurse -Force
}

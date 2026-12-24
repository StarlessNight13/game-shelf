# Rebuild and run the current source; auto-reloads on edits by default (W toggles, R rebuilds now, Q quits).
# scripts\Request-Rebuild.ps1 signals an on-demand rebuild (pairs with -NoWatch: rebuild only when told).
# Compatible with Windows PowerShell 5.1 and PowerShell 7.
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string]$DotnetPath = 'dotnet',
    [switch]$Desktop,
    [switch]$Preview,
    [switch]$Installed,
    [switch]$Demo,
    [string]$DataDirectory,
    [switch]$NoPause,
    [string]$SampleArtwork,
    [switch]$RealPlaytime,
    [switch]$NoWatch,
    [ValidateRange(100, 10000)]
    [int]$WatchDebounceMs = 600,
    [string]$RebuildSignalPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ProcessStartInfo.Arguments uses Windows argv quoting, including trailing backslashes.
function ConvertTo-NativeArgument([string]$Argument) {
    $quoted = [regex]::Replace($Argument, '(\\*)"', '$1$1\"')
    $quoted = [regex]::Replace($quoted, '(\\+)$', '$1$1')
    return '"' + $quoted + '"'
}

function Format-ChangedSummary([string[]]$Paths) {
    if ($null -eq $Paths) { return 'source files' }
    $items = @($Paths)
    if ($items.Count -eq 0) { return 'source files' }
    if ($items.Count -le 3) { return ($items -join ', ') }
    return (($items[0..2]) -join ', ') + " (+$($items.Count - 3) more)"
}

function Test-MarkupRebuildNeeded([string[]]$Paths) {
    if ($null -eq $Paths) { return $false }
    foreach ($path in @($Paths)) {
        if ($path -match '\.(xaml|csproj|props|targets)$') { return $true }
    }
    return $false
}

function Clear-WpfMarkupCache([string]$ArtifactsPath) {
    $appObj = Join-Path $ArtifactsPath 'obj\GameShelf.App'
    if (!(Test-Path -LiteralPath $appObj -PathType Container)) { return }
    Get-ChildItem -LiteralPath $appObj -Recurse -File -Include '*_MarkupCompile.cache','*_MarkupCompile.lref','*.baml','*.g.cs' -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -notlike '*.GlobalUsings.g.cs' } |
        Remove-Item -Force -ErrorAction SilentlyContinue
}

$script:LastRebuildSignalStamp = ''

# Consumes a rebuild signal file (see scripts\Request-Rebuild.ps1) at most once per
# distinct write, even if the delete fails. Returns $true when a fresh signal arrived.
function Consume-RebuildSignal([string]$SignalPath) {
    if ([string]::IsNullOrEmpty($SignalPath)) { return $false }
    if (!(Test-Path -LiteralPath $SignalPath -PathType Leaf)) { return $false }
    try {
        $stamp = (Get-Item -LiteralPath $SignalPath -ErrorAction Stop).LastWriteTimeUtc.Ticks.ToString([Globalization.CultureInfo]::InvariantCulture)
    } catch { return $false }
    if ($stamp -eq $script:LastRebuildSignalStamp) { return $false }
    $script:LastRebuildSignalStamp = $stamp
    try { Remove-Item -LiteralPath $SignalPath -Force -ErrorAction Stop } catch { }
    return $true
}

function Stop-DevelopmentApp($Process) {
    if ($null -eq $Process) { return }
    try {
        if (!$Process.HasExited) {
            for ($i = 0; $i -lt 10; $i++) {
                if ($Process.HasExited) { break }
                if ([GameShelfDevHelper]::CloseModalDialogs($Process.Id) -gt 0) {
                    if ($Process.WaitForExit(50)) { break }
                } else {
                    break
                }
            }
            if (!$Process.HasExited) {
                $closedMain = [GameShelfDevHelper]::CloseMainWindows($Process.Id)
                if ($closedMain -eq 0) {
                    [void]$Process.CloseMainWindow()
                    if (!$Process.WaitForExit(200)) {
                        $closedMain = [GameShelfDevHelper]::CloseMainWindows($Process.Id)
                        if ($closedMain -eq 0) { [void]$Process.CloseMainWindow() }
                    }
                }
                if (!$Process.WaitForExit(5000)) {
                    Write-Host 'Stopping the owned development process to release its build files.'
                    $Process.Kill()
                    $Process.WaitForExit()
                }
            }
        }
    } finally { $Process.Dispose() }
}

try {
    if ([Environment]::OSVersion.Platform -ne 'Win32NT') {
        throw 'Game Shelf requires Windows 10/11. Run Start-App.cmd on Windows.'
    }
    if ($Installed -and $Demo) { throw 'Choose either -Installed or -Demo.' }
    if ($Desktop -and $Preview) { throw 'Choose either -Desktop or -Preview.' }

    # Reuse the user-local SDK used by the existing development/check helpers.
    if (!$PSBoundParameters.ContainsKey('DotnetPath')) {
        $localSdk = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'GameShelf\dotnet-sdk\dotnet.exe'
        if (Test-Path -LiteralPath $localSdk -PathType Leaf) { $DotnetPath = $localSdk }
    }
    $dotnetCommand = Get-Command $DotnetPath -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $dotnetCommand) {
        throw 'Install the .NET 10 SDK, or pass -DotnetPath with the full path to dotnet.exe.'
    }
    $sdkVersions = @(& $dotnetCommand.Source --list-sdks)
    if ($LASTEXITCODE -ne 0 -or !($sdkVersions -match '^10\.')) {
        throw 'The .NET 10 SDK is required (the runtime alone is insufficient). Install it, or select it with -DotnetPath.'
    }

    # A stable isolated development profile lets the installed shelf retain its writer lock.
    if (!$DataDirectory) {
        $DataDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'GameShelf-Development'
    }
    $normalData = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'GameShelf'
    if ([IO.Path]::GetFullPath($DataDirectory).TrimEnd('\') -ieq $normalData.TrimEnd('\')) {
        throw 'Use a separate -DataDirectory for development while the desktop instance is running.'
    }

    $appArguments = @('--desktop')
    if ($Preview) { $appArguments = @('--preview') }
    if ($Installed) { $appArguments += '--installed' }
    if ($Demo) { $appArguments += '--demo' }
    if ($DataDirectory) {
        $appArguments += @('--data-directory', $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataDirectory))
    }
    # Invented play sessions to review the details and history; nothing is saved.
    if (!$RealPlaytime) { $appArguments += '--sample-playtime' }
    if ($SampleArtwork) {
        $appArguments += @('--sample-artwork', $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SampleArtwork))
    }

    if (-not ('GameShelfPauseControl' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class GameShelfPauseControl {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp,
        uint flags, uint timeout, out UIntPtr result);
}
'@
    }
    if (-not ('GameShelfDevHelper' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public static class GameShelfDevHelper {
    private const uint WM_CLOSE = 0x0010;

    private static readonly string[] WatchedSubdirs = new string[] {
        @"src\GameShelf.App",
        @"src\GameShelf.Core"
    };

    private static readonly HashSet<string> WatchedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".cs", ".xaml", ".csproj", ".props", ".targets", ".manifest", ".resx",
        ".ico", ".png", ".jpg", ".jpeg", ".svg", ".ttf", ".otf"
    };

    private static readonly HashSet<string> WatchedRootFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
        "global.json",
        "GameShelf-icon.ico"
    };

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder buffer, int maxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static Dictionary<string, string> CaptureSnapshot(string root) {
        if (string.IsNullOrEmpty(root)) { return null; }
        try {
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            DirectoryInfo rootInfo = new DirectoryInfo(fullRoot);
            if (!rootInfo.Exists) { return null; }
            DirectoryInfo appInfo = new DirectoryInfo(Path.Combine(fullRoot, WatchedSubdirs[0]));
            if (!appInfo.Exists) { return null; }

            int prefixLength = fullRoot.Length + 1;
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (FileInfo fi in rootInfo.EnumerateFiles()) {
                if (WatchedRootFiles.Contains(fi.Name)) {
                    AddEntry(map, fi, prefixLength);
                }
            }

            Stack<DirectoryInfo> stack = new Stack<DirectoryInfo>();
            for (int i = 0; i < WatchedSubdirs.Length; i++) {
                DirectoryInfo subRoot = new DirectoryInfo(Path.Combine(fullRoot, WatchedSubdirs[i]));
                if (subRoot.Exists) { stack.Push(subRoot); }
            }

            while (stack.Count > 0) {
                DirectoryInfo dir = stack.Pop();
                foreach (FileSystemInfo entry in dir.EnumerateFileSystemInfos()) {
                    DirectoryInfo sub = entry as DirectoryInfo;
                    if (sub != null) {
                        string name = sub.Name;
                        if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                            name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                            name.StartsWith(".", StringComparison.Ordinal)) {
                            continue;
                        }
                        stack.Push(sub);
                        continue;
                    }
                    FileInfo fi = entry as FileInfo;
                    if (fi != null && WatchedExtensions.Contains(fi.Extension)) {
                        AddEntry(map, fi, prefixLength);
                    }
                }
            }

            return map;
        } catch (IOException) {
            return null;
        } catch (UnauthorizedAccessException) {
            return null;
        }
    }

    private static void AddEntry(Dictionary<string, string> map, FileInfo fi, int prefixLength) {
        string fullName = fi.FullName;
        if (fullName.Length <= prefixLength) { return; }
        string key = fullName.Substring(prefixLength);
        string stamp = fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + ":" +
            fi.Length.ToString(CultureInfo.InvariantCulture);
        map[key] = stamp;
    }

    public static string[] GetChangedFiles(Dictionary<string, string> before, Dictionary<string, string> after) {
        if (before == null || after == null) { return new string[0]; }
        List<string> changed = new List<string>();
        foreach (KeyValuePair<string, string> entry in after) {
            string oldValue;
            if (!before.TryGetValue(entry.Key, out oldValue) ||
                !string.Equals(oldValue, entry.Value, StringComparison.Ordinal)) {
                changed.Add(entry.Key);
            }
        }
        foreach (KeyValuePair<string, string> entry in before) {
            if (!after.ContainsKey(entry.Key)) {
                changed.Add(entry.Key);
            }
        }
        if (changed.Count == 0) { return new string[0]; }
        string[] result = changed.ToArray();
        Array.Sort(result, StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private static string GetWindowTitle(IntPtr hwnd) {
        int length = GetWindowTextLength(hwnd);
        if (length <= 0) { return string.Empty; }
        StringBuilder buffer = new StringBuilder(length + 1);
        GetWindowText(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    public static int CloseModalDialogs(int processId) {
        uint targetPid = (uint)processId;
        int count = 0;
        EnumWindowsProc callback = delegate(IntPtr hwnd, IntPtr lParam) {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == targetPid && IsWindowVisible(hwnd) && IsWindowEnabled(hwnd)) {
                string title = GetWindowTitle(hwnd);
                if (title.Length > 0 &&
                    !title.StartsWith("Game Shelf - ", StringComparison.Ordinal) &&
                    !title.StartsWith("GameShelf.", StringComparison.Ordinal)) {
                    PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    count++;
                }
            }
            return true;
        };
        EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return count;
    }

    public static int CloseMainWindows(int processId) {
        uint targetPid = (uint)processId;
        int count = 0;
        EnumWindowsProc callback = delegate(IntPtr hwnd, IntPtr lParam) {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == targetPid) {
                string title = GetWindowTitle(hwnd);
                if (title.StartsWith("Game Shelf - ", StringComparison.Ordinal)) {
                    PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    count++;
                }
            }
            return true;
        };
        EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return count;
    }
}
'@
    }
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($sid + '|' + $normalData.ToUpperInvariant())) }
    finally { $sha.Dispose() }
    $instanceName = 'GameShelf.' + [BitConverter]::ToString($hash).Replace('-', '')
    $controlWindow = [GameShelfPauseControl]::FindWindow($null, $instanceName + '.Control')
    $pauseMessage = [GameShelfPauseControl]::RegisterWindowMessage($instanceName + '.Pause')
    $resumeDesktop = $false
    if (!$NoPause -and $controlWindow -ne [IntPtr]::Zero) {
        $reply = [UIntPtr]::Zero
        $sent = [GameShelfPauseControl]::SendMessageTimeout($controlWindow, $pauseMessage, [IntPtr]1, [IntPtr]::Zero, 2, 5000, [ref]$reply)
        if ($sent -eq [IntPtr]::Zero) { throw 'The desktop shelf did not acknowledge pause. Resume it from its tray menu if needed.' }
        $resumeDesktop = $reply.ToUInt64() -eq 1
        Write-Host 'Desktop Game Shelf paused; it will resume when this development run exits.'
    }

    $developmentArtifacts = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-Dev-' + [Guid]::NewGuid().ToString('N'))
    $developmentProcess = $null
    $projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    if ($RebuildSignalPath) {
        $rebuildSignalPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RebuildSignalPath)
    } else {
        $rebuildSignalPath = Join-Path $projectRoot 'artifacts\rebuild.request'
    }
    # Drop a stale signal from a previous run so startup does not rebuild twice.
    try { Remove-Item -LiteralPath $rebuildSignalPath -Force -ErrorAction Stop } catch { }
    $canReadKeys = [Environment]::UserInteractive -and ![Console]::IsInputRedirected
    $watchEnabled = $canReadKeys -and (-not $NoWatch)
    $idlePollMs = 500
    $debouncePollMs = [Math]::Min(250, $WatchDebounceMs)
    $pollWatch = [Diagnostics.Stopwatch]::StartNew()
    $debounceWatch = New-Object Diagnostics.Stopwatch
    $builtSnapshot = $null
    $pendingSnapshot = $null
    $pendingChanged = @()
    Push-Location $projectRoot
    try {
        $reloadRequested = $true
        $quitRequested = $false
        $clearMarkupCache = $false
        $lastBuildFailed = $false
        while (!$quitRequested) {
            if ($reloadRequested) {
                $reloadRequested = $false
                $pendingSnapshot = $null
                $pendingChanged = @()
                $debounceWatch.Reset()
                Stop-DevelopmentApp $developmentProcess
                $developmentProcess = $null
                if ($canReadKeys) {
                    $snap = [GameShelfDevHelper]::CaptureSnapshot($projectRoot)
                    if ($null -ne $snap) {
                        $builtSnapshot = $snap
                    } elseif ($null -eq $builtSnapshot) {
                        $builtSnapshot = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::OrdinalIgnoreCase)
                    }
                }
                if ($clearMarkupCache -or $lastBuildFailed) {
                    Clear-WpfMarkupCache $developmentArtifacts
                }
                $clearMarkupCache = $false
                Write-Host "Building Game Shelf ($Configuration). Using isolated development output and settings."
                & $dotnetCommand.Source build src/GameShelf.App/GameShelf.App.csproj -c $Configuration --artifacts-path $developmentArtifacts
                $lastBuildFailed = ($LASTEXITCODE -ne 0)
                if (!$lastBuildFailed) {
                    $executables = @(Get-ChildItem -LiteralPath (Join-Path $developmentArtifacts 'bin\GameShelf.App') -Filter 'GameShelf.App.exe' -Recurse -File)
                    if ($executables.Count -ne 1) { throw 'Expected one development app executable in the isolated build output.' }
                    $startInfo = New-Object Diagnostics.ProcessStartInfo
                    $startInfo.FileName = $executables[0].FullName
                    $startInfo.UseShellExecute = $false
                    $startInfo.WorkingDirectory = $projectRoot
                    $startInfo.Arguments = ($appArguments | ForEach-Object { ConvertTo-NativeArgument $_ }) -join ' '
                    # Respect a selected SDK even when its runtime is outside the normal install.
                    $startInfo.EnvironmentVariables['DOTNET_ROOT'] = Split-Path -Parent $dotnetCommand.Source
                    $startInfo.EnvironmentVariables['DOTNET_ROOT_X64'] = Split-Path -Parent $dotnetCommand.Source
                    try {
                        $developmentProcess = [Diagnostics.Process]::Start($startInfo)
                        Write-Host "Development Game Shelf started (PID $($developmentProcess.Id))."
                    } catch {
                        Write-Warning "App startup failed: $($_.Exception.Message)"
                        if (!$canReadKeys) { throw }
                    }
                } else {
                    if (!$canReadKeys) { throw "Build failed (exit code $LASTEXITCODE)." }
                    if ($watchEnabled) {
                        Write-Warning 'Build failed. Fix the source (auto-reload will rebuild on save), or press R / run scripts\Request-Rebuild.ps1 to try again.'
                    } else {
                        Write-Warning 'Build failed. Fix the source, then press R or run scripts\Request-Rebuild.ps1 to try again.'
                    }
                }
                if (!$canReadKeys) {
                    $developmentProcess.WaitForExit()
                    if ($developmentProcess.ExitCode -ne 0) { throw "App exited with code $($developmentProcess.ExitCode)." }
                    break
                }
                $pollWatch.Restart()
                if ($watchEnabled) {
                    Write-Host 'Auto-reload: ON. Focus console: R = rebuild now, W = pause auto-reload, Q = quit. scripts\Request-Rebuild.ps1 also rebuilds on request. Unsaved Settings previews are discarded on reload.'
                } else {
                    Write-Host 'Auto-reload: OFF (rebuilds only on request). Focus console: R = rebuild/restart, W = enable auto-reload, Q = quit; scripts\Request-Rebuild.ps1 also rebuilds on request. Unsaved Settings previews are discarded on reload.'
                }
            }
            if ($null -ne $developmentProcess -and $developmentProcess.HasExited) {
                if ($watchEnabled) {
                    Write-Host "Development app exited (code $($developmentProcess.ExitCode)). Save a source file or press R to restart, or Q to quit."
                } else {
                    Write-Host "Development app exited (code $($developmentProcess.ExitCode)). Press R to restart or Q to quit."
                }
                $developmentProcess.Dispose()
                $developmentProcess = $null
            }
            while ([Console]::KeyAvailable) {
                $key = [Console]::ReadKey($true).Key
                if ($key -eq [ConsoleKey]::R) { $reloadRequested = $true; $clearMarkupCache = $true }
                if ($key -eq [ConsoleKey]::W) {
                    $watchEnabled = -not $watchEnabled
                    if (!$watchEnabled) {
                        $pendingSnapshot = $null
                        $pendingChanged = @()
                        $debounceWatch.Reset()
                        Write-Host 'Auto-reload paused. Press W to resume, R to rebuild now, Q to quit.'
                    } else {
                        $pollWatch.Restart()
                        Write-Host 'Auto-reload resumed. Watching src/GameShelf.App and src/GameShelf.Core for changes.'
                    }
                }
                if ($key -eq [ConsoleKey]::Q) { $quitRequested = $true; break }
            }
            if ($quitRequested -or $reloadRequested) { continue }
            if (Consume-RebuildSignal $rebuildSignalPath) {
                Write-Host 'Rebuild requested (signal file); rebuilding now.'
                $reloadRequested = $true
                $clearMarkupCache = $true
                continue
            }
            if ($watchEnabled) {
                $interval = if ($null -ne $pendingSnapshot) { $debouncePollMs } else { $idlePollMs }
                if ($pollWatch.ElapsedMilliseconds -ge $interval) {
                    $pollWatch.Restart()
                    $currentSnapshot = [GameShelfDevHelper]::CaptureSnapshot($projectRoot)
                    if ($null -ne $currentSnapshot -and $null -ne $builtSnapshot) {
                        $diffFromBuilt = @([GameShelfDevHelper]::GetChangedFiles($builtSnapshot, $currentSnapshot))
                        if ($diffFromBuilt.Count -eq 0) {
                            if ($null -ne $pendingSnapshot) {
                                $pendingSnapshot = $null
                                $pendingChanged = @()
                                $debounceWatch.Reset()
                                Write-Host 'Detected change reverted; auto-reload cancelled.'
                            }
                        } else {
                            if ($null -eq $pendingSnapshot) {
                                $pendingSnapshot = $currentSnapshot
                                $pendingChanged = $diffFromBuilt
                                $debounceWatch.Restart()
                                $summary = Format-ChangedSummary $pendingChanged
                                Write-Host "Change detected ($summary); waiting for edits to settle..."
                            } else {
                                $diffFromPending = @([GameShelfDevHelper]::GetChangedFiles($pendingSnapshot, $currentSnapshot))
                                if ($diffFromPending.Count -gt 0) {
                                    $pendingSnapshot = $currentSnapshot
                                    $pendingChanged = $diffFromBuilt
                                    $debounceWatch.Restart()
                                } elseif ($debounceWatch.ElapsedMilliseconds -ge $WatchDebounceMs) {
                                    $summary = Format-ChangedSummary $pendingChanged
                                    if (Test-MarkupRebuildNeeded $pendingChanged) { $clearMarkupCache = $true }
                                    Write-Host "Auto-reloading ($summary)..."
                                    $reloadRequested = $true
                                    continue
                                }
                            }
                        }
                    }
                }
            }
            Start-Sleep -Milliseconds 100
        }
    } finally {
        try { Stop-DevelopmentApp $developmentProcess } finally {
            Pop-Location
            Remove-Item -LiteralPath $developmentArtifacts -Recurse -Force -ErrorAction SilentlyContinue
            if ($resumeDesktop) {
                $reply = [UIntPtr]::Zero
                $sent = [GameShelfPauseControl]::SendMessageTimeout($controlWindow, $pauseMessage, [IntPtr]::Zero, [IntPtr]::Zero, 2, 5000, [ref]$reply)
                if ($sent -eq [IntPtr]::Zero) { Write-Warning 'Could not resume the desktop shelf. Use its tray Pause Game Shelf switch.' }
            }
        }
    }
} catch {
    Write-Host "Game Shelf could not start: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
exit 0

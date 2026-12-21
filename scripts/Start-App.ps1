# Rebuild the current source; R reloads the owned development app, Q quits.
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
    [string]$SampleArtwork
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ProcessStartInfo.Arguments uses Windows argv quoting, including trailing backslashes.
function ConvertTo-NativeArgument([string]$Argument) {
    $quoted = [regex]::Replace($Argument, '(\\*)"', '$1$1\"')
    $quoted = [regex]::Replace($quoted, '(\\+)$', '$1$1')
    return '"' + $quoted + '"'
}

function Stop-DevelopmentApp($Process) {
    if ($null -eq $Process) { return }
    try {
        if (!$Process.HasExited) {
            [void]$Process.CloseMainWindow()
            if (!$Process.WaitForExit(5000)) {
                Write-Host 'Stopping the owned development process to release its build files.'
                $Process.Kill()
                $Process.WaitForExit()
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
    if ($SampleArtwork) {
        $appArguments += @('--sample-artwork', $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SampleArtwork))
    }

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
    $canReadKeys = [Environment]::UserInteractive -and ![Console]::IsInputRedirected
    Push-Location $projectRoot
    try {
        $reloadRequested = $true
        $quitRequested = $false
        while (!$quitRequested) {
            if ($reloadRequested) {
                Stop-DevelopmentApp $developmentProcess
                $developmentProcess = $null
                $reloadRequested = $false
                Write-Host "Building Game Shelf ($Configuration). Using isolated development output and settings."
                & $dotnetCommand.Source build src/GameShelf.App/GameShelf.App.csproj -c $Configuration --artifacts-path $developmentArtifacts
                if ($LASTEXITCODE -eq 0) {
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
                    Write-Warning 'Build failed. Fix the source, then press R to try again.'
                }
                if (!$canReadKeys) {
                    $developmentProcess.WaitForExit()
                    if ($developmentProcess.ExitCode -ne 0) { throw "App exited with code $($developmentProcess.ExitCode)." }
                    break
                }
                Write-Host 'Focus this console: R = rebuild/restart, Q = quit. Unsaved Settings previews are discarded on reload.'
            }
            if ($null -ne $developmentProcess -and $developmentProcess.HasExited) {
                Write-Host "Development app exited (code $($developmentProcess.ExitCode)). Press R to restart or Q to quit."
                $developmentProcess.Dispose()
                $developmentProcess = $null
            }
            if ([Console]::KeyAvailable) {
                $key = [Console]::ReadKey($true).Key
                if ($key -eq [ConsoleKey]::R) { $reloadRequested = $true }
                if ($key -eq [ConsoleKey]::Q) { $quitRequested = $true }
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

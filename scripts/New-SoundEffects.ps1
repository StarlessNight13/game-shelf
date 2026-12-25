# Regenerates the original Game Shelf sounds. The other packs come from uisfx.zip and are not generated here.
# To use other sounds, replace the WAVs with 16-bit mono PCM files at 44.1 kHz that may be redistributed.
[CmdletBinding()]
param([string] $OutputDirectory = (Join-Path $PSScriptRoot '../src/GameShelf.App/Audio/Sounds'))

$ErrorActionPreference = 'Stop'
# Literals below stay 1.0, not 1: Windows PowerShell otherwise picks the integer Math overloads.
$rate = 44100

# Each note: start (s), frequency (Hz), amplitude (0-1), decay time constant (s).
function Write-Sound([string] $Name, [double] $Seconds, [double] $Attack, [object[]] $Notes) {
    $count = [int] ($Seconds * $rate)
    $fade = [int] (0.008 * $rate)
    $stream = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter $stream
    $ascii = [Text.Encoding]::ASCII
    $writer.Write($ascii.GetBytes('RIFF')); $writer.Write([int] (36 + $count * 2))
    $writer.Write($ascii.GetBytes('WAVEfmt ')); $writer.Write([int] 16)
    $writer.Write([int16] 1); $writer.Write([int16] 1); $writer.Write([int] $rate)
    $writer.Write([int] ($rate * 2)); $writer.Write([int16] 2); $writer.Write([int16] 16)
    $writer.Write($ascii.GetBytes('data')); $writer.Write([int] ($count * 2))
    for ($i = 0; $i -lt $count; $i++) {
        $sample = 0.0
        foreach ($note in $Notes) {
            $t = $i / $rate - $note[0]
            if ($t -lt 0) { continue }
            $phase = 2 * [Math]::PI * $note[1] * $t
            $envelope = [Math]::Min(1.0, $t / $Attack) * [Math]::Exp(-$t / $note[3])
            $sample += $note[2] * $envelope * ([Math]::Sin($phase) + 0.18 * [Math]::Sin(2 * $phase))
        }
        $sample *= [Math]::Min(1.0, ($count - 1 - $i) / $fade)
        $writer.Write([int16] [Math]::Round(32767 * [Math]::Max(-1.0, [Math]::Min(1.0, $sample))))
    }
    [IO.File]::WriteAllBytes((Join-Path $directory "$Name.wav"), $stream.ToArray())
}

$directory = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
Write-Sound 'game-shelf-hover' 0.05 0.0015 @(, @(0.0, 1180.0, 0.28, 0.009))
Write-Sound 'game-shelf-launch' 0.55 0.004 @(@(0.0, 523.25, 0.34, 0.10), @(0.09, 783.99, 0.38, 0.13))
Write-Sound 'game-shelf-error' 0.42 0.005 @(@(0.0, 311.13, 0.42, 0.07), @(0.12, 233.08, 0.46, 0.09))

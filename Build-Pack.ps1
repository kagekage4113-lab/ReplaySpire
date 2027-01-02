[CmdletBinding()]
param([switch]$Smoke, [string]$GameDir)
$ErrorActionPreference = 'Stop'
# Game folder: -GameDir, or the STS2_DIR environment variable, or (original layout) two levels above this script.
$game = if ($GameDir) { $GameDir } elseif ($env:STS2_DIR) { $env:STS2_DIR } else { Split-Path (Split-Path $PSScriptRoot) }
$libs = Join-Path $game 'data_sts2_windows_x86_64'
if (-not (Test-Path $libs)) { throw "Game libraries not found: $libs`nRun with -GameDir 'C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2' (or set STS2_DIR)." }
$sdk = Get-ChildItem 'C:\Program Files\dotnet\sdk' -Directory | Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$compiler = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$stage = if ($Smoke) { 'test-build' } else { 'pack' }
$root = Join-Path $PSScriptRoot $stage
$references = Get-ChildItem $libs -Filter *.dll | Where-Object { $_.Name -notlike '*.Native.dll' -and $_.Name -match '^(System\..*|mscorlib|netstandard|GodotSharp|sts2|0Harmony)\.dll$' } | ForEach-Object { '/reference:' + $_.FullName }
$modId = 'SpireReplay'
$out = Join-Path $root "mods\$modId"
[IO.Directory]::CreateDirectory($out) | Out-Null
$sources = @("$PSScriptRoot\src\Puzzle.cs", "$PSScriptRoot\src\Practice.cs", "$PSScriptRoot\src\Recorder.cs", "$PSScriptRoot\src\Extras.cs", "$PSScriptRoot\src\LibraryScreen.cs", "$PSScriptRoot\src\Bridge.cs", "$PSScriptRoot\src\LogView.cs", "$PSScriptRoot\src\Loc.cs", "$PSScriptRoot\src\FloorDetail.cs", "$PSScriptRoot\src\Catalog.cs")
if ($Smoke) { $sources += "$PSScriptRoot\tests\Smoke.cs","$PSScriptRoot\tests\RecordSmoke.cs" }
$opts = @('/nologo','/nostdlib+','/target:library','/optimize+','/deterministic+', '/langversion:latest',"/out:$out\$modId.dll")
& dotnet $compiler @opts @references @sources
if ($LASTEXITCODE -ne 0) { throw "$modId build failed" }
$desc = 'Records your solo combats and lets you replay them from any floor and turn, in a separate practice window that never touches your real save.'
$manifest = [ordered]@{id=$modId;name='ReplaySpire';author='Spire Replay Project';description=$desc;version='1.1.0';has_pck=$false;has_dll=$true;dependencies=@();affects_gameplay=$false}
[IO.File]::WriteAllText("$out\$modId.json", ($manifest | ConvertTo-Json))
foreach ($f in 'README.md','LICENSE') { $src = Join-Path $PSScriptRoot "release\$f"; if (Test-Path $src) { Copy-Item $src $out -Force } }
if (-not $Smoke) {
    # zip is only a distribution copy; do not fail the build if it is locked
    try { Compress-Archive -LiteralPath (Join-Path $root 'mods') -DestinationPath (Join-Path $PSScriptRoot 'SpireReplay-preview.zip') -Force -ErrorAction Stop }
    catch { Write-Warning 'Could not update SpireReplay-preview.zip (locked). DLLs are in pack\mods.' }
}

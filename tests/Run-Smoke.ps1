param([ValidateSet('exact','shuffle','record')][string]$Mode='exact',[string]$Label='first')
$ErrorActionPreference='Stop'
if ($Label -notmatch '^[a-zA-Z0-9_-]+$') { throw 'Invalid test label' }
$dir = (Resolve-Path (Join-Path $PSScriptRoot '../_smoke_game')).Path
$exe = Join-Path $dir 'SlayTheSpire2.exe'
$log = Join-Path $dir ("test-" + $Label + ".log")
$info = [Diagnostics.ProcessStartInfo]::new($exe)
$info.WorkingDirectory = $dir
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
foreach($arg in '--headless','--audio-driver','Dummy','--force-steam=off','--log-file',$log) { $info.ArgumentList.Add($arg) }
if ($Mode -eq 'record') { $info.Environment['SPIRE_QA_RECORD']='1' } else { $info.Environment['SPIRE_PRACTICE_SESSION']='fixture.stspuzzle' }
$info.Environment['SPIRE_PRACTICE_SHUFFLE']=if($Mode -eq 'shuffle'){'1'}else{'0'}
$start=[datetime]::UtcNow
$p = [Diagnostics.Process]::Start($info)
try {
    if (-not $p.WaitForExit(75000)) { throw "Test timed out. See $log" }
    $report=Get-Item (Join-Path $dir 'smoke-result.json')
    if ($report.LastWriteTimeUtc -lt $start) { throw 'Missing new result' }
    Copy-Item -LiteralPath $report.FullName -Destination (Join-Path $dir ("result-" + $Label + ".json")) -Force
    Get-Content -Raw -LiteralPath $report.FullName
    if ($p.ExitCode -ne 0) { throw "Test exited $($p.ExitCode)" }
} finally {
    if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() }
    $p.Dispose()
}


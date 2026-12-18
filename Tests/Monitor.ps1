param([int]$Port=8080,[ValidateRange(1,24)][int]$Hours=8,[int]$IntervalSeconds=30)
$ErrorActionPreference="Stop"
if ($IntervalSeconds -lt 2) { throw "Interval must be at least 2 seconds" }
$out=Join-Path $PWD ("profile-"+(Get-Date -Format "yyyyMMdd-HHmmss")+".csv")
$clock=[Diagnostics.Stopwatch]::StartNew()
do {
    $request=[Diagnostics.Stopwatch]::StartNew()
    $h=$null
    try { $h=(Invoke-RestMethod -Uri "http://127.0.0.1:$Port/api/diagnostics" -TimeoutSec 5).data }
    catch { Write-Warning "No response from diagnostics" }
    $ms=$request.ElapsedMilliseconds
    $io=Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "Name='Beg1nnnerOS'" -ErrorAction SilentlyContinue | Select-Object -First 1
    [pscustomobject]@{
        utc=[DateTime]::UtcNow.ToString("o")
        elapsed_s=[int]$clock.Elapsed.TotalSeconds
        api_ms=$ms
        online=($null -ne $h)
        cpu_pct=$h.cpu
        ram_mib=$h.ram
        loop_lag_ms=$h.lag
        errors=$h.errors
        restarts=$h.restarts
        io_read_bytes_s=$io.IOReadBytesPersec
        io_write_bytes_s=$io.IOWriteBytesPersec
    } | Export-Csv -Path $out -NoTypeInformation -Append -Encoding UTF8
    $left=$Hours*3600-$clock.Elapsed.TotalSeconds
    if ($left -le 0) { break }
    Start-Sleep -Seconds ([math]::Min($IntervalSeconds,[math]::Ceiling($left)))
} while ($true)
Write-Output $out

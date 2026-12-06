param(
    [string]$InstallDir = "",
    [switch]$SkipGuiRestart,
    [switch]$NoElevate,
    [switch]$SkipServiceRestart,
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"

$IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

function Resolve-TargetDir {
    param([string]$Requested)

    if (-not [string]::IsNullOrWhiteSpace($Requested)) {
        return (Resolve-Path -LiteralPath $Requested).Path
    }

    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='AegisWarpService'" -ErrorAction SilentlyContinue
    if ($service -and $service.PathName) {
        $exe = $service.PathName.Trim()
        if ($exe.StartsWith([char]34)) {
            $exe = $exe.Substring(1)
            $close = $exe.IndexOf([char]34)
            if ($close -gt 0) { $exe = $exe.Substring(0, $close) }
        }
        else {
            $exe = ($exe -split '\s+')[0]
        }

        if ($exe -and (Test-Path -LiteralPath (Split-Path -Parent $exe))) {
            return (Split-Path -Parent $exe)
        }
    }

    return (Join-Path $env:LOCALAPPDATA (Join-Path "Programs\AegisWarp" "App"))
}

function Get-ListeningPortOwner {
    param([int]$Port)

    $conn = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($conn) { return $conn.OwningProcess }

    $line = netstat -ano | Select-String -Pattern (':' + $Port + '\s+') | Select-Object -First 1
    if ($line -and $line.Line -match '\s(\d+)\s*$') { return [int]$Matches[1] }
    return 0
}

$Root = Split-Path -Parent $PSScriptRoot
$SourceDir = Join-Path $Root "App"
$SourceExe = Join-Path $SourceDir "AegisWarp.exe"
$ServiceName = "AegisWarpService"

if (-not (Test-Path -LiteralPath $SourceExe)) {
    throw "Derlenmiş AegisWarp.exe bulunamadı: '$SourceExe'. Önce scripts\build.ps1 çalıştırın."
}

$TargetDir = Resolve-TargetDir -Requested $InstallDir
if (-not (Test-Path -LiteralPath $TargetDir)) {
    throw "Kurulu uygulama klasörü bulunamadı: '$TargetDir'."
}

if (-not $IsAdmin -and -not $NoElevate) {
    Write-Host "Güncelleme yönetici yetkisi gerektiriyor. UAC onayı isteniyor..." -ForegroundColor Yellow
    $arguments = @(
        "-NoProfile",
        "-ExecutionPolicy", "Bypass",
        "-File", ([string]::Format('"{0}"', $PSCommandPath)),
        "-InstallDir", ([string]::Format('"{0}"', $TargetDir))
    )
    if ($SkipGuiRestart) { $arguments += "-SkipGuiRestart" }
    if ($SkipServiceRestart) { $arguments += "-SkipServiceRestart" }
    if ($DryRun) { $arguments += "-DryRun" }
    try {
        $child = Start-Process -FilePath "powershell.exe" -ArgumentList $arguments -Verb RunAs -PassThru -ErrorAction Stop
    }
    catch {
        throw "Yönetici izni alınamadı. Komutu yükseltilmiş bir PowerShell penceresinde çalıştırın: powershell -ExecutionPolicy Bypass -File '$PSCommandPath'"
    }

    $child.WaitForExit()
    exit $child.ExitCode
}

Write-Host "AegisWarp güncellemesi: '$SourceDir' -> '$TargetDir'" -ForegroundColor Cyan

$targetExe = Join-Path $TargetDir "AegisWarp.exe"
$running = Get-Process -Name "AegisWarp" -ErrorAction SilentlyContinue | Where-Object {
    try { $_.MainModule -and [string]::Equals($_.MainModule.FileName, $targetExe, [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
}
$killedUserMode = @()
foreach ($process in $running) {
    if ($DryRun) { break }
    try {
        Stop-Process -Id $process.Id -Force -ErrorAction Stop
        $killedUserMode += $process.Id
    }
    catch {
        Write-Warning "AegisWarp süreci (PID $($process.Id)) kapatılamadı: $($_.Exception.Message)"
    }
}

function Stop-AegisWarpService {
    param([string]$Name)

    # 'Stop-Service ... -Force' aborts the whole script under $ErrorActionPreference='Stop'
    # whenever SCM reports an error even though the service does stop, so the stop is
    # driven through sc.exe and the outcome is decided by polling the actual status.
    $svc = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (-not $svc) { return $true }
    if ($svc.Status -ne 'Running') { return $true }

    Write-Host "'$Name' hizmeti durduruluyor..."
    & sc.exe stop $Name 2>&1 | ForEach-Object { Write-Host "  $_" }

    $deadline = (Get-Date).AddSeconds(45)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
        $status = (Get-Service -Name $Name -ErrorAction SilentlyContinue).Status
        if ($status -eq 'Stopped') { return $true }
    }

    return ((Get-Service -Name $Name -ErrorAction SilentlyContinue).Status -eq 'Stopped')
}

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
$serviceWasRunning = $false
if ($service) {
    $serviceWasRunning = $service.Status -eq "Running"
    if ($serviceWasRunning -and -not $SkipServiceRestart) {
        if ($DryRun) {
            Write-Host "[DryRun] '$ServiceName' hizmeti durdurulacaktı." -ForegroundColor DarkGray
        }
        else {
            $null = Stop-AegisWarpService -Name $ServiceName
            # The service process may still be releasing its file handles after the SCM
            # reports Stopped; wait for the process to actually disappear before copying.
            $procDeadline = (Get-Date).AddSeconds(30)
            while ((Get-Date) -lt $procDeadline) {
                $holding = Get-CimInstance Win32_Process -Filter "Name='AegisWarp.exe'" -ErrorAction SilentlyContinue |
                    Where-Object { $_.CommandLine -like '*--service*' }
                if (-not $holding) { break }
                Start-Sleep -Seconds 1
            }
        }
    }
}

$copied = 0
$failed = @()
foreach ($item in Get-ChildItem -LiteralPath $SourceDir -Force) {
    if ($DryRun) { $copied++; continue }
    try {
        Copy-Item -LiteralPath $item.FullName -Destination $TargetDir -Recurse -Force -ErrorAction Stop
        $copied++
    }
    catch {
        $failed += "$($item.Name): $($_.Exception.Message)"
    }
}

if ($DryRun) {
    Write-Host "[DryRun] $copied öğe kopyalanacaktı; hizmet yeniden başlatılmayacaktı." -ForegroundColor Green
    exit 0
}

if ($failed.Count -gt 0) {
    Write-Warning "Bazı dosyalar kopyalanamadı:"
    $failed | ForEach-Object { Write-Warning ("  " + $_) }
}

$hashChecks = @(
    @{ Rel = "AegisWarp.exe"; Label = "AegisWarp.exe" },
    @{ Rel = "AegisWarp.Engines.DpiBypass.dll"; Label = "DpiBypass DLL" },
    @{ Rel = "Resources\AegisWarp.IPFilter.dll"; Label = "IPFilter native DLL" }
)
$hashTarget = ""
foreach ($chk in $hashChecks) {
    $srcFile = Join-Path $SourceDir $chk.Rel
    $dstFile = Join-Path $TargetDir $chk.Rel
    $hSrc = (Get-FileHash -LiteralPath $srcFile -Algorithm SHA256).Hash
    $hDst = (Get-FileHash -LiteralPath $dstFile -Algorithm SHA256).Hash
    if ($hSrc -ne $hDst) {
        throw "$($chk.Label) güncellenmedi (kaynak $hSrc, hedef $hDst)."
    }
    if ($chk.Rel -eq "AegisWarp.Engines.DpiBypass.dll") { $hashTarget = $hDst }
}

if ($service -and $serviceWasRunning -and -not $SkipServiceRestart) {
    Write-Host "'$ServiceName' hizmeti başlatılıyor..."
    Start-Service -Name $ServiceName
    $service.WaitForStatus("Running", [TimeSpan]::FromSeconds(30))

    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline -and (Get-ListeningPortOwner -Port 10808) -eq 0) {
        Start-Sleep -Milliseconds 400
    }

    $owner = Get-ListeningPortOwner -Port 10808
    if ($owner -eq 0) {
        # The local privacy proxy only binds 127.0.0.1:10808 while a session is connected,
        # so a silent port after a clean restart is expected unless one is still up.
        $sessionState = $null
        try {
            $stateOut = & $targetExe --cli status --timeout 10 2>$null | Out-String
            if ($stateOut -match 'State=(\w+)') { $sessionState = $Matches[1] }
        }
        catch { }

        $stateLabel = $sessionState
        if ([string]::IsNullOrWhiteSpace($stateLabel)) { $stateLabel = 'bilinmiyor' }

        if ($sessionState -eq 'Connected') {
            Write-Warning "Hizmet çalışıyor ve oturum Connected ancak 127.0.0.1:10808 dinlenmiyor görünüyor; AegisWarp arayüzünden durumu kontrol edin."
        }
        else {
            Write-Host "Proxy beklenildiği gibi sessiz (oturum durumu: $stateLabel)." -ForegroundColor DarkGray
        }
    }
    else {
        Write-Host "Proxy dinleme doğrulandı (127.0.0.1:10808, PID $owner)." -ForegroundColor Green
    }
}

Write-Host "Kurulum güncellendi: $copied öğe kopyalandı; DpiBypass SHA256 $($hashTarget.Substring(0, 16))..." -ForegroundColor Green

if ($killedUserMode.Count -gt 0 -and -not $SkipGuiRestart) {
    Start-Process -FilePath "explorer.exe" -ArgumentList ([string]::Format('"{0}"', $targetExe)) | Out-Null
    Write-Host "AegisWarp arayüzü yeniden başlatıldı." -ForegroundColor Green
}

if ($failed.Count -gt 0) { exit 1 }
exit 0

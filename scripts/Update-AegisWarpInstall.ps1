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

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
$serviceWasRunning = $false
if ($service) {
    $serviceWasRunning = $service.Status -eq "Running"
    if ($serviceWasRunning -and -not $SkipServiceRestart) {
        if ($DryRun) {
            Write-Host "[DryRun] '$ServiceName' hizmeti durdurulacaktı." -ForegroundColor DarkGray
        }
        else {
            Write-Host "'$ServiceName' hizmeti durduruluyor..."
            Stop-Service -Name $ServiceName -Force
            $service.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(30))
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

$hashSource = (Get-FileHash -LiteralPath (Join-Path $SourceDir "AegisWarp.Engines.DpiBypass.dll") -Algorithm SHA256).Hash
$hashTarget = (Get-FileHash -LiteralPath (Join-Path $TargetDir "AegisWarp.Engines.DpiBypass.dll") -Algorithm SHA256).Hash
if ($hashSource -ne $hashTarget) {
    throw "DpiBypass DLL güncellenmedi (kaynak $hashSource, hedef $hashTarget)."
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
        Write-Warning "Hizmet çalışıyor ancak 127.0.0.1:10808 dinlenmiyor görünüyor; AegisWarp arayüzünden durumu kontrol edin."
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

#Requires -Version 5.1
<#
.SYNOPSIS
    Removes an AegisWarp installation created by setup.ps1.

.DESCRIPTION
    Stops the AegisWarp service and boot recovery task (when running elevated),
    stops running AegisWarp processes, deletes Start Menu / Desktop shortcuts,
    removes the Add-Remove-Programs entry and the installation folder.

    Application settings and sealed keys are kept by default.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Uninstall-AegisWarp.ps1
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Uninstall-AegisWarp.ps1 -Silent
#>
[CmdletBinding()]
param(
    [string]$InstallDir = '',
    [switch]$Silent,
    [switch]$Force,
    [switch]$Purge
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$Script:IsTr = ($PSUICulture -and $PSUICulture.ToLowerInvariant().StartsWith('tr'))
if ($Script:IsTr) {
    $S = @{
        Title        = 'AegisWarp Kaldirma'
        Confirm      = 'AegisWarp kaldirilsin mi? [e/H]'
        Missing      = 'Kurulu AegisWarp bulunamadi.'
        UsingDir     = 'Kurulum klasoru: {0}'
        Stopping     = 'Servis ve islemler durduruluyor...'
        ServiceLeft  = 'Servis kaldirilamadi (yonetici gerekli). Sunu calistirin:'
        Removing     = 'Dosyalar kaldiriliyor...'
        Done         = 'Kaldirma tamamlandi.'
        KeepSettings = 'Ayarlar ve anahtarlar korundu (-Purge ile silinebilir).'
        PressEnter   = 'Cikmak icin Enter...'
        ErrorLine    = 'HATA: {0}'
        UnsafeDir    = 'Guvenli olmayan klasor, kaldirma iptal edildi: {0}'
    }
} else {
    $S = @{
        Title        = 'AegisWarp Uninstall'
        Confirm      = 'Remove AegisWarp? [y/N]'
        Missing      = 'No AegisWarp installation was found.'
        UsingDir     = 'Installation folder: {0}'
        Stopping     = 'Stopping service and processes...'
        ServiceLeft  = 'The service could not be removed (administrator rights needed). Run:'
        Removing     = 'Removing files...'
        Done         = 'Uninstall complete.'
        KeepSettings = 'Settings and keys were kept (use -Purge to delete them too).'
        PressEnter   = 'Press Enter to close...'
        ErrorLine    = 'ERROR: {0}'
        UnsafeDir    = 'Refusing to remove an unsafe folder: {0}'
    }
}

function Test-Yes([string]$Value) {
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    $v = $Value.Trim().ToLowerInvariant()
    return ($v -eq 'e' -or $v -eq 'evet' -or $v -eq 'y' -or $v -eq 'yes' -or $v -eq '1')
}

function Test-Admin {
    $identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-RealProgramFiles {
    if ($env:ProgramW64632) { return $env:ProgramW64632 }
    return $env:ProgramFiles
}

function Find-ExistingInstall {
    foreach ($hive in @([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryHive]::LocalMachine)) {
        try {
            $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, [Microsoft.Win32.RegistryView]::Registry64)
            $key = $base.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AegisWarp')
            if ($key) {
                try {
                    $loc = $key.GetValue('InstallLocation')
                    if ($loc -and (Test-Path -LiteralPath (Join-Path $loc 'App\AegisWarp.exe'))) { return $loc }
                } finally {
                    $key.Close()
                    $base.Close()
                }
            } else {
                $base.Close()
            }
        } catch { }
    }

    foreach ($candidate in @(
        (Join-Path $env:LOCALAPPDATA 'Programs\AegisWarp'),
        (Join-Path (Get-RealProgramFiles) 'AegisWarp'))) {
        if ($candidate -and (Test-Path -LiteralPath (Join-Path $candidate 'App\AegisWarp.exe'))) { return $candidate }
    }
    return $null
}

function Remove-UninstallEntry {
    foreach ($hive in @([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryHive]::LocalMachine)) {
        try {
            $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, [Microsoft.Win32.RegistryView]::Registry64)
            $base.DeleteSubKeyTree('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AegisWarp', $false)
            $base.Close()
        } catch { }
    }
}

function Remove-Shortcuts([string]$Target) {
    $candidates = @(
        (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\AegisWarp.lnk'),
        (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\AegisWarp.lnk'),
        (Join-Path ([Environment]::GetFolderPath('Desktop')) 'AegisWarp.lnk'),
        (Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'AegisWarp.lnk'),
        (Join-Path $Target 'AegisWarp.lnk')
    )
    foreach ($lnk in $candidates) {
        if ($lnk -and (Test-Path -LiteralPath $lnk)) {
            Remove-Item -LiteralPath $lnk -Force -ErrorAction SilentlyContinue
        }
    }
}

try {
    Write-Host ''
    Write-Host $S.Title -ForegroundColor Cyan

    $target = $InstallDir
    if ([string]::IsNullOrWhiteSpace($target)) { $target = Find-ExistingInstall }
    else { $target = [System.IO.Path]::GetFullPath($target) }

    if (-not $target -or -not (Test-Path -LiteralPath (Join-Path $target 'App\AegisWarp.exe'))) {
        Write-Host $S.Missing -ForegroundColor Yellow
        if (-not $Silent) { Read-Host $S.PressEnter | Out-Null }
        exit 3
    }

    $full = [System.IO.Path]::GetFullPath($target)
    $unsafe = @(
        $env:SystemRoot,
        $env:ProgramFiles,
        (Get-RealProgramFiles),
        $env:USERPROFILE,
        [System.IO.Path]::GetPathRoot($full).TrimEnd('\'),
        'C:\'
    )
    foreach ($u in $unsafe) {
        if ($u -and $full.TrimEnd('\') -ieq $u.TrimEnd('\')) {
            throw ($S.UnsafeDir -f $full)
        }
    }

    Write-Host ($S.UsingDir -f $full) -ForegroundColor Green

    if (-not $Silent -and -not $Force) {
        if (-not (Test-Yes (Read-Host $S.Confirm))) { exit 0 }
    }

    Write-Host $S.Stopping -ForegroundColor DarkGray

    $svcScript = Join-Path $full 'scripts\Uninstall-AegisWarpService.ps1'
    if ((Test-Admin) -and (Test-Path -LiteralPath $svcScript)) {
        try {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $svcScript 2>$null | Out-Null
        } catch { }
    } else {
        $svc = Get-Service -Name 'AegisWarpService' -ErrorAction SilentlyContinue
        if ($svc) {
            Write-Host $S.ServiceLeft -ForegroundColor Yellow
            Write-Host ('  powershell -NoProfile -ExecutionPolicy Bypass -File "{0}"' -f $svcScript)
        }
    }

    Get-Process -Name 'AegisWarp' -ErrorAction SilentlyContinue | ForEach-Object {
        try { Stop-Process -Id $_.Id -Force -ErrorAction Stop } catch { }
    }
    Start-Sleep -Milliseconds 400

    Remove-Shortcuts -Target $full
    Remove-UninstallEntry

    Write-Host $S.Removing -ForegroundColor DarkGray
    try {
        Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction Stop
    } catch {
        Write-Host ($S.ErrorLine -f $_.Exception.Message) -ForegroundColor Red
    }

    if ($Purge) {
        foreach ($dataDir in @(
            (Join-Path $env:LOCALAPPDATA 'AegisWarp'),
            (Join-Path $env:APPDATA 'AegisWarp'),
            (Join-Path $env:ProgramData 'AegisWarp'))) {
            if ($dataDir -and (Test-Path -LiteralPath $dataDir)) {
                Remove-Item -LiteralPath $dataDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    } else {
        Write-Host $S.KeepSettings -ForegroundColor DarkGray
    }

    Write-Host ''
    Write-Host $S.Done -ForegroundColor Green
    if (-not $Silent) { Read-Host $S.PressEnter | Out-Null }
    exit 0
} catch {
    Write-Host ($S.ErrorLine -f $_.Exception.Message) -ForegroundColor Red
    if (-not $Silent) { Read-Host $S.PressEnter | Out-Null }
    exit 1
}
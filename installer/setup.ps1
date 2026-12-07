#Requires -Version 5.1
<#
.SYNOPSIS
    AegisWarp universal setup for Windows 10 (19041+) / Windows 11, x64.

.DESCRIPTION
    Installs the pre-built, self-contained AegisWarp payload that ships next to
    this script (App\, scripts\, Extension\, README.md, SHA256SUMS.txt).

    Install modes:
      * Current user  - no administrator rights required
      * All users     - administrator rights required
      * Portable      - extract only, nothing is registered

    Everything is offline: no download, no account, no telemetry.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File setup.ps1
    (interactive menu)

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File setup.ps1 -Action Install -Scope User -Silent -DesktopShortcut
    (unattended per-user install - a Start Menu entry is always written, see NOTES)

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File setup.ps1 -Action Portable -InstallDir "D:\Tools\AegisWarp" -Silent
    (unattended portable extract)

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File setup.ps1 -Action Uninstall -Silent
    (unattended uninstall)

.NOTES
    Windows Search resolves a query to installed applications only through their
    Start Menu shortcut. The installer therefore always writes the Start Menu entry
    for unattended installs (per-user, plus the all-users one when the machine-wide
    Start Menu is writable), even when the caller only asked for a desktop shortcut.
    Use -NoStartMenuShortcut or -NoShortcuts to opt out explicitly.
#>
[CmdletBinding()]
param(
    [ValidateSet('Auto', 'Install', 'Portable', 'Uninstall', 'Help')]
    [string]$Action = 'Auto',

    [ValidateSet('User', 'Machine')]
    [string]$Scope = 'User',

    [string]$InstallDir = '',

    [switch]$DesktopShortcut,
    [switch]$StartMenuShortcut,
    [switch]$NoStartMenuShortcut,
    [switch]$NoShortcuts,
    [switch]$Service,
    [switch]$Launch,
    [switch]$Silent,
    [switch]$Force
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------

$Script:SetupVersion   = '1.0.0'
$Script:ProductName     = 'AegisWarp'
$Script:Publisher       = 'AegisWarp Project'
$Script:MinBuild        = 19041   # Windows 10 2004 / 20H1, matches TargetPlatformMinVersion
$Script:ServiceName     = 'AegisWarpService'
$Script:TaskName        = 'AegisWarpNrptRecovery'
$Script:PayloadRoot     = $PSScriptRoot

# Product metadata follows the executable that ships in this payload instead of a
# hard-coded literal, so installer registry values and version.txt cannot drift
# from the binary. Running from the source tree (no App\ folder) falls back to
# Directory.Build.props.
$Script:ProductVersion = $null
$ProductExe = Join-Path $Script:PayloadRoot 'App\AegisWarp.exe'
if (Test-Path -LiteralPath $ProductExe) {
    $ProductFileVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($ProductExe).FileVersion
    if ($ProductFileVersion -match '^(?<V>\d+\.\d+\.\d+)(?:\.\d+)?$') {
        $Script:ProductVersion = $Matches['V']
    } else {
        throw "Unsupported FileVersion '$ProductFileVersion' on '$ProductExe'."
    }
} else {
    $ProductProps = Join-Path (Split-Path $Script:PayloadRoot -Parent) 'Directory.Build.props'
    if (Test-Path -LiteralPath $ProductProps) {
        $ProductPropsText = Get-Content -LiteralPath $ProductProps -Raw
        if ($ProductPropsText -match '<Version>\s*(?<V>\d+\.\d+\.\d+)\s*</Version>') {
            $Script:ProductVersion = $Matches['V']
        }
    }
}
if ([string]::IsNullOrWhiteSpace($Script:ProductVersion)) {
    throw 'Cannot determine the AegisWarp product version: payload App\AegisWarp.exe and Directory.Build.props are both missing.'
}

$Script:IsTr = ($PSUICulture -and $PSUICulture.ToLowerInvariant().StartsWith('tr'))

# ---------------------------------------------------------------------------
# Localisation (tr / en)
# ---------------------------------------------------------------------------

function Get-Strings {
    if ($Script:IsTr) {
        return @{
            Banner            = 'AegisWarp Kurulumu  v{0}  (kurulum surumu {1})'
            BannerSub         = 'Hesapsiz, telemetrisiz, ucretsiz Windows ag hizlandirma & gizlilik paketi'
            OsBad             = 'Bu Windows surumu desteklenmiyor. Windows 10 (surum 19041+) veya Windows 11 gerekir.'
            ArchNote          = 'Not: Bu paket x64 icindir; Windows on ARM uzerinde x64 emulasyonu ile calisir.'
            PayloadMissing    = 'Kurulum verisi bulunamadi (App\AegisWarp.exe yok). Dosyalari Setup.exe ile birlikte cikarin.'
            MenuTitle         = 'Ne yapmak istersiniz?'
            MenuInstall       = '[1] Kullanici icin kur (yetenek gerekmez)'
            MenuMachine       = '[2] Tum kullanicilar icin kur (yonetici gerekir)'
            MenuPortable      = '[3] Portable - oldugu gibi cikart (kayit yapilmaz)'
            MenuUninstall     = '[4] Kaldir'
            MenuHelp          = '[5] Bilgi / yardim'
            MenuExit          = '[0] Cikis'
            Choice            = 'Secim'
            Bye               = 'Iyi gunler.'
            Invalid           = 'Gecersiz secim, tekrar deneyin.'
            ScopePrompt       = 'Kurulum tipi [1] Kullanici (varsayilan) / [2] Tum kullanicilar'
            NeedAdmin         = 'Bu islem yonetici yetkisi gerektiriyor. Sag tik -> "Yonetici olarak calistir" ile tekrar acin.'
            DirPrompt         = 'Hedef klasor (varsayilan: {0})'
            UsingDir          = 'Hedef klasor: {0}'
            FreeSpace         = 'Gerekli: ~{0} MB, bos alan: {1} MB'
            DirNotEmpty       = 'Hedef klasor bos degil. Uzerine yazilsin mi? [e/H]'
            Copying           = 'Dosyalar kopyalaniyor...'
            CopyOk            = 'Kopyalama tamam: {0} dosya'
            ShortcutPrompt    = 'Masaustu kisayolu olusturulsun mu? [E/h]'
            StartPrompt       = 'Baslat menusu kisayolu olusturulsun mu? [E/h]'
            ShortcutOk        = 'Kisayol olusturuldu: {0}'
            ServicePrompt     = 'Windows servisi + acilista kurtarma gorevi kurulsun mu? [e/H]'
            ServiceOk         = 'Windows servisi kuruldu ve baslatildi: {0}'
            ServiceManual     = 'Servisi sonra kurmak icin (Yonetici PowerShell):'
            LaunchPrompt      = 'AegisWarp simdi baslatilsin mi? [E/h]'
            LaunchOk          = 'AegisWarp baslatildi.'
            Done              = 'Kurulum tamamlandi.'
            UninstallPrompt   = 'AegisWarp kaldirilsin mi? [e/H]'
            UninstallMissing  = 'Kurulu AegisWarp bulunamadi.'
            UninstallSearching= 'Kurulu kurulum araniyor...'
            UninstallDone     = 'Kaldirma tamamlandi.'
            UninstallManual   = 'Servisi kaldirmak icin (Yonetici PowerShell) calistirin:'
            KeepSettings      = 'Not: Uygulama ayarlari ve anahtarlar bilgisayarda birakildi.'
            ProcessStop       = 'Calisan AegisWarp islemleri durduruluyor...'
            PortableDone      = 'Portable cikartildi: {0}'
            PortableRun       = 'Calistirmak icin: {0}'
            PressEnter        = 'Cikmak icin Enter...'
            ErrorLine         = 'HATA: {0}'
        }
    }

    return @{
        Banner            = 'AegisWarp Setup  v{0}  (setup build {1})'
        BannerSub         = 'Accountless, zero-telemetry, free Windows acceleration & privacy suite'
        OsBad             = 'This Windows version is not supported. Windows 10 (build 19041+) or Windows 11 is required.'
        ArchNote          = 'Note: this package is x64; it runs on Windows on ARM through x64 emulation.'
        PayloadMissing    = 'Setup payload not found (App\AegisWarp.exe is missing). Extract the full Setup.exe contents.'
        MenuTitle         = 'What would you like to do?'
        MenuInstall       = '[1] Install for the current user (no admin rights needed)'
        MenuMachine       = '[2] Install for all users (administrator rights needed)'
        MenuPortable      = '[3] Portable - just extract (nothing is registered)'
        MenuUninstall     = '[4] Uninstall'
        MenuHelp          = '[5] Information / help'
        MenuExit          = '[0] Exit'
        Choice            = 'Choice'
        Bye               = 'Goodbye.'
        Invalid           = 'Invalid choice, please try again.'
        ScopePrompt       = 'Install scope [1] Current user (default) / [2] All users'
        NeedAdmin         = 'This action requires administrator rights. Re-open with right click -> "Run as administrator".'
        DirPrompt         = 'Target folder (default: {0})'
        UsingDir          = 'Target folder: {0}'
        FreeSpace         = 'Required: ~{0} MB, free space: {1} MB'
        DirNotEmpty       = 'Target folder is not empty. Overwrite it? [y/N]'
        Copying           = 'Copying files...'
        CopyOk            = 'Copy complete: {0} files'
        ShortcutPrompt    = 'Create a desktop shortcut? [Y/n]'
        StartPrompt       = 'Create a Start Menu shortcut? [Y/n]'
        ShortcutOk        = 'Shortcut created: {0}'
        ServicePrompt     = 'Install the Windows service + boot recovery task? [y/N]'
        ServiceOk         = 'Windows service installed and started: {0}'
        ServiceManual     = 'To install the service later (elevated PowerShell):'
        LaunchPrompt      = 'Start AegisWarp now? [Y/n]'
        LaunchOk          = 'AegisWarp started.'
        Done              = 'Installation complete.'
        UninstallPrompt   = 'Remove AegisWarp? [y/N]'
        UninstallMissing  = 'No AegisWarp installation was found.'
        UninstallSearching= 'Searching for an existing installation...'
        UninstallDone     = 'Uninstall complete.'
        UninstallManual   = 'To remove the Windows service (elevated PowerShell) run:'
        KeepSettings      = 'Note: application settings and keys were kept on this PC.'
        ProcessStop       = 'Stopping running AegisWarp processes...'
        PortableDone      = 'Portable copy extracted to: {0}'
        PortableRun       = 'Run it with: {0}'
        PressEnter        = 'Press Enter to close...'
        ErrorLine         = 'ERROR: {0}'
    }
}

$S = Get-Strings

# ---------------------------------------------------------------------------
# Small helpers
# ---------------------------------------------------------------------------

function Write-Title([string]$Text) {
    Write-Host ''
    Write-Host $Text -ForegroundColor Cyan
    Write-Host ('=' * [Math]::Min(72, $Text.Length)) -ForegroundColor DarkCyan
}

function Write-Ok([string]$Text)   { Write-Host $Text -ForegroundColor Green }
function Write-Note([string]$Text) { Write-Host $Text -ForegroundColor DarkGray }
function Write-Warn2([string]$Text){ Write-Host $Text -ForegroundColor Yellow }

function Test-Admin {
    $identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-RealProgramFiles {
    if ($env:ProgramW64632) { return $env:ProgramW64632 }
    return $env:ProgramFiles
}

function Get-OsBuild {
    $key = Get-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction SilentlyContinue
    if ($key) {
        $prop = $key.PSObject.Properties['CurrentBuildNumber']
        if ($prop -and $prop.Value) {
            $build = 0
            if ([int]::TryParse([string]$prop.Value, [ref]$build)) { return $build }
        }
    }
    return [Environment]::OSVersion.Version.Build
}

function Read-Choice([string]$Prompt, [string]$Default) {
    if ($Script:Silent) { return $Default }
    $suffix = ''
    if ($Default) { $suffix = " [$Default]" }
    $answer = Read-Host "$Prompt$suffix"
    if ([string]::IsNullOrWhiteSpace($answer)) { return $Default }
    return $answer.Trim()
}

function Test-Yes([string]$Value) {
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    $v = $Value.Trim().ToLowerInvariant()
    return ($v -eq 'e' -or $v -eq 'evet' -or $v -eq 'y' -or $v -eq 'yes' -or $v -eq '1')
}

function Test-No([string]$Value) {
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    $v = $Value.Trim().ToLowerInvariant()
    return ($v -eq 'h' -or $v -eq 'hayir' -or $v -eq 'n' -or $v -eq 'no' -or $v -eq '0')
}

function Test-Payload {
    return (Test-Path -LiteralPath (Join-Path $Script:PayloadRoot 'App\AegisWarp.exe'))
}

function Get-PayloadSizeMb {
    $files = Get-ChildItem -LiteralPath $Script:PayloadRoot -Recurse -File -ErrorAction SilentlyContinue
    $bytes = 0L
    foreach ($f in $files) { $bytes += $f.Length }
    return [int][Math]::Ceiling($bytes / 1MB)
}

function Get-FreeSpaceMb([string]$Path) {
    try {
        $root = [System.IO.Path]::GetPathRoot($Path)
        if ([string]::IsNullOrWhiteSpace($root)) { $root = [System.IO.Path]::GetPathRoot($env:SystemDrive) }
        $drive = New-Object System.IO.DriveInfo($root)
        return [int][Math]::Floor($drive.AvailableFreeSpace / 1MB)
    } catch {
        return -1
    }
}

function Stop-AegisWarpProcesses {
    $procs = @(Get-Process -Name 'AegisWarp' -ErrorAction SilentlyContinue)
    if ($procs.Count -eq 0) { return }
    Write-Note $S.ProcessStop
    foreach ($p in $procs) {
        try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { }
    }
    Start-Sleep -Milliseconds 400
}

function Copy-Payload([string]$Destination, [string[]]$ExcludeTop = @()) {
    if (-not (Test-Path -LiteralPath $Destination)) {
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    }

    $items = Get-ChildItem -LiteralPath $Script:PayloadRoot -Force |
        Where-Object { $ExcludeTop -notcontains $_.Name -and $_.Name -ne 'setup.ps1' -and $_.Name -ne 'setup.cmd' -and $_.Name -ne 'Uninstall-AegisWarp.ps1' }

    $fileCount = 0
    foreach ($item in $items) {
        $target = Join-Path $Destination $item.Name
        if ($item.PSIsContainer) {
            & robocopy.exe $item.FullName $target /E /NFL /NDL /NJH /NJS /NC /NS /NP /R:2 /W:1 | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "robocopy failed for '$($item.FullName)' (code $LASTEXITCODE)." }
            $fileCount += @(Get-ChildItem -LiteralPath $target -Recurse -File -ErrorAction SilentlyContinue).Count
        } else {
            Copy-Item -LiteralPath $item.FullName -Destination $target -Force
            $fileCount++
        }
    }

    # Always ship the installer scripts so uninstall / service tooling stays available.
    foreach ($scriptName in @('setup.ps1', 'setup.cmd', 'Uninstall-AegisWarp.ps1')) {
        $src = Join-Path $Script:PayloadRoot $scriptName
        if (Test-Path -LiteralPath $src) {
            Copy-Item -LiteralPath $src -Destination (Join-Path $Destination $scriptName) -Force
            $fileCount++
        }
    }

    return $fileCount
}

function New-Shortcut([string]$LinkPath, [string]$Target, [string]$WorkDir, [string]$Description) {
    $wsh = New-Object -ComObject WScript.Shell
    $sc = $wsh.CreateShortcut($LinkPath)
    $sc.TargetPath = $Target
    $sc.WorkingDirectory = $WorkDir
    $icon = Join-Path $WorkDir 'Assets\aegiswarp.ico'
    if (Test-Path -LiteralPath $icon) { $sc.IconLocation = "$icon,0" }
    $sc.Description = $Description
    $sc.Save()
    Write-Ok ($S.ShortcutOk -f $LinkPath)
}

function Test-DirWritable([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    try {
        $probe = Join-Path $Path ('.__aw_probe_{0}.tmp' -f ([Guid]::NewGuid().ToString('N').Substring(0, 8)))
        [System.IO.File]::WriteAllText($probe, 'probe')
        Remove-Item -LiteralPath $probe -Force
        return $true
    }
    catch { return $false }
}

function Get-UninstallKeyPath([string]$ScopeName) {
    if ($ScopeName -eq 'Machine') {
        return 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AegisWarp'
    }
    return 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AegisWarp'
}

function Open-UninstallKey([string]$ScopeName, [bool]$Writable) {
    $hive = if ($ScopeName -eq 'Machine') { [Microsoft.Win32.RegistryHive]::LocalMachine } else { [Microsoft.Win32.RegistryHive]::CurrentUser }
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, [Microsoft.Win32.RegistryView]::Registry64)
    if ($Writable) {
        return $base.CreateSubKey((Get-UninstallKeyPath $ScopeName))
    }
    return $base.OpenSubKey((Get-UninstallKeyPath $ScopeName))
}

function Register-UninstallEntry([string]$ScopeName, [string]$InstallPath) {
    $key = Open-UninstallKey $ScopeName $true
    try {
        $sizeMb = Get-PayloadSizeMb
        $uninstallCmd = '"{0}\Uninstall-AegisWarp.ps1"' -f $InstallPath
        $key.SetValue('DisplayName', $Script:ProductName)
        $key.SetValue('DisplayVersion', $Script:ProductVersion)
        $key.SetValue('Publisher', $Script:Publisher)
        $key.SetValue('InstallLocation', $InstallPath)
        $key.SetValue('DisplayIcon', (Join-Path $InstallPath 'App\AegisWarp.exe'))
        $key.SetValue('UninstallString', ('powershell.exe -NoProfile -ExecutionPolicy Bypass -File ' + $uninstallCmd))
        $key.SetValue('QuietUninstallString', ('powershell.exe -NoProfile -ExecutionPolicy Bypass -File ' + $uninstallCmd + ' -Silent'))
        $key.SetValue('EstimatedSize', [int]($sizeMb * 1024))
        $key.SetValue('NoModify', 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        $key.SetValue('NoRepair', 1, [Microsoft.Win32.RegistryValueKind]::DWord)
    } finally {
        $key.Close()
    }
}

function Remove-UninstallEntry([string]$ScopeName) {
    try {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
            $(if ($ScopeName -eq 'Machine') { [Microsoft.Win32.RegistryHive]::LocalMachine } else { [Microsoft.Win32.RegistryHive]::CurrentUser }),
            [Microsoft.Win32.RegistryView]::Registry64)
        $base.DeleteSubKeyTree((Get-UninstallKeyPath $ScopeName), $false)
        $base.Close()
    } catch { }
}

function Find-ExistingInstall {
    Write-Note $S.UninstallSearching
    foreach ($scopeName in @('User', 'Machine')) {
        $key = Open-UninstallKey $scopeName $false
        if ($key) {
            try {
                $loc = $key.GetValue('InstallLocation')
                if ($loc -and (Test-Path -LiteralPath (Join-Path $loc 'App\AegisWarp.exe'))) {
                    return @{ Path = $loc; Scope = $scopeName }
                }
            } finally {
                $key.Close()
            }
        }
    }

    foreach ($candidate in @(
        (Join-Path $env:LOCALAPPDATA 'Programs\AegisWarp'),
        (Join-Path (Get-RealProgramFiles) 'AegisWarp'))) {
        if ($candidate -and (Test-Path -LiteralPath (Join-Path $candidate 'App\AegisWarp.exe'))) {
            return @{ Path = $candidate; Scope = 'User' }
        }
    }
    return $null
}

function Remove-Shortcuts([string]$InstallPath) {
    $targets = @(
        (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\AegisWarp.lnk'),
        (Join-Path ([Environment]::GetFolderPath('Desktop')) 'AegisWarp.lnk'),
        (Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'AegisWarp.lnk'),
        (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\AegisWarp.lnk')
    )
    foreach ($lnk in $targets) {
        if ($lnk -and (Test-Path -LiteralPath $lnk)) {
            Remove-Item -LiteralPath $lnk -Force -ErrorAction SilentlyContinue
        }
    }
    $rootLnk = Join-Path $InstallPath 'AegisWarp.lnk'
    if (Test-Path -LiteralPath $rootLnk) {
        Remove-Item -LiteralPath $rootLnk -Force -ErrorAction SilentlyContinue
    }
}

# ---------------------------------------------------------------------------
# Modes
# ---------------------------------------------------------------------------

function Invoke-Install {
    $isAdmin = Test-Admin

    $scopeAnswer = '1'
    if (-not $Script:Silent -and $Action -eq 'Auto') {
        $scopeAnswer = Read-Choice $S.ScopePrompt '1'
    } elseif ($Scope -eq 'Machine') {
        $scopeAnswer = '2'
    }

    $scopeName = 'User'
    if ($scopeAnswer -eq '2') {
        if (-not $isAdmin) {
            Write-Warn2 $S.NeedAdmin
            if (-not $Script:Silent) { Read-Host $S.PressEnter | Out-Null }
            exit 2
        }
        $scopeName = 'Machine'
    }

    $defaultDir = Join-Path $env:LOCALAPPDATA 'Programs\AegisWarp'
    if ($scopeName -eq 'Machine') { $defaultDir = Join-Path (Get-RealProgramFiles) 'AegisWarp' }

    $target = $InstallDir
    if ([string]::IsNullOrWhiteSpace($target)) {
        if ($Script:Silent) {
            $target = $defaultDir
        } else {
            $answer = Read-Choice ($S.DirPrompt -f $defaultDir) ''
            $target = if ([string]::IsNullOrWhiteSpace($answer)) { $defaultDir } else { $answer }
        }
    }
    $target = [System.IO.Path]::GetFullPath($target)
    Write-Ok ($S.UsingDir -f $target)

    $needMb = Get-PayloadSizeMb
    $freeMb = Get-FreeSpaceMb $target
    Write-Note ($S.FreeSpace -f $needMb, $freeMb)

    if ((Test-Path -LiteralPath $target) -and (@(Get-ChildItem -LiteralPath $target -Force -ErrorAction SilentlyContinue).Count -gt 0)) {
        if ($Script:Silent) {
            if (-not $Force) { throw "Target folder '$target' is not empty. Use -Force to overwrite." }
        } else {
            if (-not (Test-Yes (Read-Choice $S.DirNotEmpty 'n'))) { Write-Note $S.Bye; exit 0 }
        }
    }

    Stop-AegisWarpProcesses

    Write-Note $S.Copying
    $count = Copy-Payload -Destination $target
    Write-Ok ($S.CopyOk -f $count)

    $appExe = Join-Path $target 'App\AegisWarp.exe'
    $workDir = Join-Path $target 'App'
    $desc = 'AegisWarp - Zero-Telemetry Hybrid Accelerator & Privacy Suite'

    $wantDesktop = $DesktopShortcut.IsPresent
    $wantStart = $StartMenuShortcut.IsPresent
    if (-not $NoShortcuts) {
        if ($Script:Silent) {
            # Windows Search resolves a query to installed applications only through
            # their Start Menu shortcut. Keep the Start Menu entry in unattended
            # installs even when the caller asked only for a desktop shortcut;
            # otherwise a fresh install is invisible to Windows Search. Both the
            # per-user and the machine-wide Start Menu are written below, so the
            # entry is picked up whichever of the two a given machine keeps in its
            # Windows Search crawl scope.
            $wantStart = -not $NoStartMenuShortcut
        } else {
            $wantDesktop = Test-Yes (Read-Choice $S.ShortcutPrompt 'y')
            $wantStart = Test-Yes (Read-Choice $S.StartPrompt 'y')
        }
        if ($NoStartMenuShortcut) { $wantStart = $false }
    }

    if ($wantStart) {
        # Both Start Menu locations are default Windows Search crawl-scope roots:
        #   %APPDATA%\...\Start Menu\Programs      - this account
        #   %ProgramData%\...\Start Menu\Programs  - every account (elevation needed)
        # Writing both keeps the app discoverable on machines that index only one of
        # them, and makes an elevated install visible to every account on the box.
        $startTargets = New-Object System.Collections.ArrayList
        $userStartDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
        $commonStartDir = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'
        New-Item -ItemType Directory -Path $userStartDir -Force | Out-Null
        [void]$startTargets.Add((Join-Path $userStartDir 'AegisWarp.lnk'))
        if (Test-DirWritable $commonStartDir) {
            [void]$startTargets.Add((Join-Path $commonStartDir 'AegisWarp.lnk'))
        }

        foreach ($link in $startTargets) {
            New-Shortcut -LinkPath $link -Target $appExe -WorkDir $workDir -Description $desc
        }
    }

    if ($wantDesktop) {
        $desktop = [Environment]::GetFolderPath('Desktop')
        if ($scopeName -eq 'Machine' -and $isAdmin) {
            $commonDesktop = [Environment]::GetFolderPath('CommonDesktopDirectory')
            if ($commonDesktop) { $desktop = $commonDesktop }
        }
        New-Shortcut -LinkPath (Join-Path $desktop 'AegisWarp.lnk') -Target $appExe -WorkDir $workDir -Description $desc
    }

    $wantService = $Service.IsPresent
    if (-not $Script:Silent -and -not $Service) {
        $wantService = Test-Yes (Read-Choice $S.ServicePrompt 'n')
    }
    if ($wantService) {
        if ($isAdmin) {
            $svcScript = Join-Path $target 'scripts\Install-AegisWarpService.ps1'
            if (Test-Path -LiteralPath $svcScript) {
                & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $svcScript -StartNow | Out-Null
                Write-Ok ($S.ServiceOk -f $Script:ServiceName)
            }
        } else {
            Write-Warn2 $S.NeedAdmin
            Write-Note $S.ServiceManual
            Write-Host ('  powershell -NoProfile -ExecutionPolicy Bypass -File "{0}" -StartNow' -f (Join-Path $target 'scripts\Install-AegisWarpService.ps1'))
        }
    } elseif ($isAdmin -eq $false) {
        Write-Note $S.ServiceManual
        Write-Host ('  powershell -NoProfile -ExecutionPolicy Bypass -File "{0}" -StartNow' -f (Join-Path $target 'scripts\Install-AegisWarpService.ps1'))
    }

    Register-UninstallEntry -ScopeName $scopeName -InstallPath $target

    Set-Content -LiteralPath (Join-Path $target 'version.txt') -Value ("AegisWarp {0}`r`nInstalled: {1:o}`r`nScope: {2}" -f $Script:ProductVersion, (Get-Date), $scopeName) -Encoding UTF8

    Write-Host ''
    Write-Ok $S.Done

    $wantLaunch = $Launch.IsPresent
    if (-not $Script:Silent -and -not $Launch) {
        $wantLaunch = Test-Yes (Read-Choice $S.LaunchPrompt 'y')
    }
    if ($wantLaunch) {
        Start-Process -FilePath $appExe -WorkingDirectory $workDir
        Write-Ok $S.LaunchOk
    }
}

function Invoke-Portable {
    $defaultDir = Join-Path ([Environment]::GetFolderPath('Desktop')) 'AegisWarp-Portable'
    $target = $InstallDir
    if ([string]::IsNullOrWhiteSpace($target)) {
        if ($Script:Silent) {
            $target = $defaultDir
        } else {
            $answer = Read-Choice ($S.DirPrompt -f $defaultDir) ''
            $target = if ([string]::IsNullOrWhiteSpace($answer)) { $defaultDir } else { $answer }
        }
    }
    $target = [System.IO.Path]::GetFullPath($target)
    Write-Ok ($S.UsingDir -f $target)

    if ((Test-Path -LiteralPath $target) -and (@(Get-ChildItem -LiteralPath $target -Force -ErrorAction SilentlyContinue).Count -gt 0)) {
        if ($Script:Silent) {
            if (-not $Force) { throw "Target folder '$target' is not empty. Use -Force to overwrite." }
        } else {
            if (-not (Test-Yes (Read-Choice $S.DirNotEmpty 'n'))) { Write-Note $S.Bye; exit 0 }
        }
    }

    Stop-AegisWarpProcesses
    Write-Note $S.Copying
    $count = Copy-Payload -Destination $target
    Write-Ok ($S.CopyOk -f $count)
    Write-Ok ($S.PortableDone -f $target)
    Write-Ok ($S.PortableRun -f (Join-Path $target 'App\AegisWarp.exe'))
}

function Invoke-Uninstall {
    $found = $null
    if ($InstallDir -and (Test-Path -LiteralPath (Join-Path $InstallDir 'App\AegisWarp.exe'))) {
        $found = @{ Path = [System.IO.Path]::GetFullPath($InstallDir); Scope = $Scope }
    } else {
        $found = Find-ExistingInstall
    }

    if (-not $found) {
        Write-Warn2 $S.UninstallMissing
        if (-not $Script:Silent) { Read-Host $S.PressEnter | Out-Null }
        exit 3
    }

    $target = $found.Path
    Write-Ok ($S.UsingDir -f $target)

    if (-not $Script:Silent -and -not $Force) {
        if (-not (Test-Yes (Read-Choice $S.UninstallPrompt 'n'))) { Write-Note $S.Bye; exit 0 }
    }

    $isAdmin = Test-Admin
    $svcUninstall = Join-Path $target 'scripts\Uninstall-AegisWarpService.ps1'
    if ($isAdmin -and (Test-Path -LiteralPath $svcUninstall)) {
        try {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $svcUninstall 2>$null | Out-Null
        } catch { }
    } else {
        $existing = Get-Service -Name $Script:ServiceName -ErrorAction SilentlyContinue
        if ($existing) {
            Write-Warn2 $S.UninstallManual
            Write-Host ('  powershell -NoProfile -ExecutionPolicy Bypass -File "{0}"' -f $svcUninstall)
        }
    }

    Stop-AegisWarpProcesses
    Remove-Shortcuts -InstallPath $target
    Remove-UninstallEntry -ScopeName $found.Scope
    Remove-UninstallEntry -ScopeName 'User'
    Remove-UninstallEntry -ScopeName 'Machine'

    try {
        Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction Stop
    } catch {
        Write-Warn2 ($S.ErrorLine -f $_.Exception.Message)
    }

    Write-Host ''
    Write-Ok $S.UninstallDone
    Write-Note $S.KeepSettings
}

function Show-Help {
    Write-Title 'AegisWarp Setup'
    Write-Host @'
Interactive usage:
    setup.cmd                      (or)  setup.ps1
Unattended usage:
    setup.ps1 -Action Install   -Scope User    -Silent [-DesktopShortcut] [-Service]
    setup.ps1 -Action Install   -Scope Machine -Silent [-Force]
    setup.ps1 -Action Portable  -InstallDir "D:\Tools\AegisWarp" -Silent
    setup.ps1 -Action Uninstall -Silent [-InstallDir "C:\Program Files\AegisWarp"]
Switches:
    -DesktopShortcut / -StartMenuShortcut   create shortcuts
    -NoStartMenuShortcut                    skip the Start Menu entry (app then stays
                                            invisible to Windows Search)
    -NoShortcuts                            create none
    -Service                                install the Windows service (admin)
    -Launch                                 start AegisWarp after install
    -Force                                  overwrite a non-empty folder
'@
}

# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------

try {
    Write-Host ''
    Write-Host ($S.Banner -f $Script:ProductVersion, $Script:SetupVersion) -ForegroundColor Green
    Write-Note $S.BannerSub

    if ((Get-OsBuild) -lt $Script:MinBuild) {
        Write-Warn2 $S.OsBad
        if (-not $Script:Silent) { Read-Host $S.PressEnter | Out-Null }
        exit 4
    }
    if (-not [Environment]::Is64BitOperatingSystem) {
        Write-Warn2 $S.OsBad
        if (-not $Script:Silent) { Read-Host $S.PressEnter | Out-Null }
        exit 4
    }
    Write-Note $S.ArchNote

    if (-not (Test-Payload)) {
        Write-Warn2 $S.PayloadMissing
        if (-not $Script:Silent) { Read-Host $S.PressEnter | Out-Null }
        exit 5
    }

    $action = $Action
    if ($action -eq 'Help') { Show-Help; exit 0 }

    if ($action -eq 'Auto') {
        if ($Script:Silent) {
            $action = 'Install'
        } else {
            Write-Title $S.MenuTitle
            Write-Host $S.MenuInstall
            Write-Host $S.MenuMachine
            Write-Host $S.MenuPortable
            Write-Host $S.MenuUninstall
            Write-Host $S.MenuHelp
            Write-Host $S.MenuExit
            while ($true) {
                $choice = Read-Choice $S.Choice '1'
                if ($choice -eq '1')     { $action = 'Install'; $Scope = 'User'; break }
                elseif ($choice -eq '2') { $action = 'Install'; $Scope = 'Machine'; break }
                elseif ($choice -eq '3') { $action = 'Portable'; break }
                elseif ($choice -eq '4') { $action = 'Uninstall'; break }
                elseif ($choice -eq '5') { Show-Help }
                elseif ($choice -eq '0') { Write-Note $S.Bye; exit 0 }
                else { Write-Warn2 $S.Invalid }
            }
        }
    }

    switch ($action) {
        'Install'   { Invoke-Install }
        'Portable'  { Invoke-Portable }
        'Uninstall' { Invoke-Uninstall }
    }

    if (-not $Script:Silent) { Read-Host $S.PressEnter | Out-Null }
    exit 0
} catch {
    Write-Host ''
    Write-Host ($S.ErrorLine -f $_.Exception.Message) -ForegroundColor Red
    if (-not $Script:Silent) { Read-Host $S.PressEnter | Out-Null }
    exit 1
}
# AegisWarp — Yapay Zeka Çalışma Günlüğü

Bu dosya projede yapay zekaların yaptığı tüm işlerin kaydıdır.
Yeni oturum: önce `AGENTS.md` kurallarını uygula, sonra aşağıdaki **Güncel Durum** ve en üstteki kayıttan devam et.

---

## 📍 Güncel Durum

- **Son güncelleme:** 2026-12-04 02:15
- **Son kayıt numarası:** `#004`
- **Mimari özeti:** Tek program `App\AegisWarp.exe` (self-contained, .NET 8, WinUI 3); modlar: parametresiz = GUI, `--service`, `--cli`, `--watchdog`, `--restore-internet`, `--tunnel-worker`.
- **Derleme:** `powershell -ExecutionPolicy Bypass -File scripts\build.ps1` (varsayılan Release) → `App\AegisWarp.exe`
- **Test:** `powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Release`
- **Son test durumu:** .NET 88/88 geçti (`Architecture`: 8, `Client`: 21, `Security`: 15, `Service`: 22, `Engines`: 22), Rust 3/3 geçti, Go (`go vet` + `go test`) geçti; 0 uyarı / 0 hata.

---

## ⏭️ Sıradaki Adımlar / Açık İşler

- [ ] (Kullanıcı, Yönetici PowerShell) `scripts\Install-AegisWarpService.ps1 -StartNow` çalıştırılarak `AegisWarpService` eski `out\package\AegisWarp-v0.1.1-win-x64\v0.1.1\Service\AegisWarp.Service.exe` yolundan `App\AegisWarp.exe --service` yoluna geçirilecek; script eski `v0.1.1` klasörünü de temizler.
- [ ] Bu geçişten sonra `AegisWarpNrptRecovery` zamanlanmış görevinin `App\AegisWarp.exe --watchdog --force` komutunu gösterdiği doğrulanmalı.

---

## 📝 Kayıt Şablonu

```markdown
### #NNN — YYYY-MM-DD HH:MM — <kısa başlık>
- **Yapan:** <AI aracı / model adı>
- **Kullanıcı isteği:** <1-2 cümle>
- **Yapılanlar:** <madde madde>
- **Değişen dosyalar:** <yol listesi>
- **Doğrulama:** <çalıştırılan komutlar ve sonuçları>
- **Kalan sorunlar / notlar:** <varsa>
```

---

## 📚 Kayıtlar (en yeni en üstte)

### #004 — 2026-12-04 02:15 — Evrensel kurulum (Setup.exe) üretildi, GitHub repo + release hazırlandı
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** Proje dosyalarına dokunmadan evrensel (tüm Windows 10/11 x64), kurulabilen bir Setup oluşturmak; GitHub'da `AegisWarp` adıyla AÇIK bir repo açmak ve release'a setup'ları yüklemek.
- **Yapılanlar:**
  - `installer\build-universal-setup.ps1 -Version 0.1.0` çalıştırıldı → `out\package\AegisWarp-v0.1.0-Setup.exe` (142.8 MB, 7-Zip SFX 7zSD + gömülü `prereqs\WindowsAppRuntimeInstall-x64.exe` 102 MB + uygulama-lokal VC++ CRT), `AegisWarp-v0.1.0-win-x64-Portable.zip` (60.8 MB) ve `SHA256SUMS-v0.1.0.txt` üretildi.
  - IExpress yolundan vazgeçildi: bu makalede (Win11 24H2) `iexpress.exe /N /Q` sessiz modda exit 1 verip Setup.exe üretmiyor (minimal kanonik SED ile bile; sihirbaz penceresi açılıyor ama batch build başarısız). 7zSD.sfx (7z920_extra paketi) seçildi — hedef bilgisayarda ek bağımlılık gerektirmiyor.
  - `installer\bootstrap.ps1` içindeki kritik bug düzeltildi: `setup.ps1`'e argümanlar `@setupArgs` (dizi splat) ile iletiliyordu; PowerShell bunları KONUMSAL bağlayıp `-Action` değeri gibi yiyordu ("-Action does not belong to the set Auto;Install;..."). Düzeltme: `& $PSHOME\powershell.exe -NoProfile -ExecutionPolicy Bypass -File $setup <args>` üzerinden doğal ileti.
  - Uçtan uca doğrulama yapıldı (ayrıntılar aşağıda).
- **Değişen dosyalar:** `installer\bootstrap.ps1` (yalnızca argüman iletme bloğu), `out\package\*` (üretilen paketler; repo dışı), bu günlük.
- **Doğrulama:**
  - `7z x AegisWarp-v0.1.0-Setup.exe` → 504 dosya, `App\AegisWarp.exe` mevcut.
  - Sessiz kurulum: `install.cmd -Action Install -Scope User -Silent -SkipPrereqs` → `%LOCALAPPDATA%\Programs\AegisWarp` (504 dosya) + Başlat Menüsü kısayolu OK.
  - Sessiz kaldırma: `install.cmd -Action Uninstall -Silent` → klasör ve kısayol kaldırıldı OK.
- **Kalan sorunlar / notlar:** Bu makinede Windows App SDK 1.8 zaten kurulu olduğundan sessiz test `-SkipPrereqs` ile yapıldı; `prereqs\` yükleyicisi paket içinde gömülü ve bootstrap bunu eksikse UAC ile kuracak şekilde hazır. Kurulum sırasında eski `AegisWarp-v0.1.0-Setup.exe` başka bir süreç tarafından kilitliydi (paralel ajan testi); yeni build kilit açılınca tamamlandı.

### #003 — 2026-12-04 00:15 — AI çalışma günlüğü sistemi kuruldu
- **Yapan:** Antigravity (Claude Opus 5.5)
- **Kullanıcı isteği:** Projede yapılan tüm yapay zeka işlemlerinin kaydedildiği ve sonraki yapay zekaların en sonki yerden devam ettiği kalıcı bir belge ve kural sistemi kurulması.
- **Yapılanlar:**
  - Kök dizinde kalıcı çalışma günlüğü (`AI_WORKLOG.md`) ve zorunlu ajan protokolü (`AGENTS.md`) oluşturuldu.
  - Farklı yapay zeka araçlarının kuralları otomatik okuması için `CLAUDE.md`, `GEMINI.md`, `.github\copilot-instructions.md` ve `.cursorrules` işaretçi dosyaları eklendi.
  - `README.md` sonuna yapay zeka günlüğü ve ajan kuralları hakkında bölüm eklendi.
- **Değişen dosyalar:** `AI_WORKLOG.md`, `AGENTS.md`, `CLAUDE.md`, `GEMINI.md`, `.github\copilot-instructions.md`, `.cursorrules`, `README.md`
- **Doğrulama:** Oluşturulan ve güncellenen dosyaların varlığı ve içerik yapısı kontrol edildi; kod değişikliği olmadığı için derleme/test çalıştırılmadı.
- **Kalan sorunlar / notlar:** Yönetici PowerShell ile servis geçişi (`Install-AegisWarpService.ps1 -StartNow`) açık iş olarak bekliyor.

### #002 — 2026-12-04 00:12 — Tüm .exe'ler tek `App\AegisWarp.exe`'de birleştirildi
- **Yapan:** Antigravity (Gemini 4 Neon)
- **Kullanıcı isteği:** Proje klasöründeki çok sayıdaki `.exe` dosyasının birleştirilmesi, sonraki tüm düzenlemelerin tek bir `.exe` dosyasını etkilemesi ve erişimin kolaylaştırılması.
- **Yapılanlar:**
  - `src\01-OS\AegisWarp.Native\NativeBootstrap.cs` içine etkileşimli konsol bağlantısı için `AttachConsole` P/Invoke eklendi.
  - `AegisWarp.Service` çalıştırılabilir projeden sınıf kitaplığına (`OutputType=Library`, `UseAppHost=false`) dönüştürüldü; `Program.cs` yerine `ServiceEntryPoint.RunAsync` konuldu ve `AegisServiceHostFactory` named-pipe yetkilendirmesi `AegisWarp.exe` adına göre güncellendi.
  - `AegisWarp.Cli`, `AegisWarp.NrptWatchdog`, `AegisWarp.RestoreInternet` ve `AegisWarp.TunnelWorker` projeleri çözümden ve diskten kaldırıldı; mantıkları `src\08-Hosts\AegisWarp.Client\Modes\` altına (`ConsoleAttachHelper.cs`, `CliModeRunner.cs`, `NrptWatchdogModeRunner.cs`, `RestoreInternetModeRunner.cs`, `TunnelWorkerModeRunner.cs`) taşındı.
  - `AegisWarp.Client.csproj` çıktısı `AssemblyName=AegisWarp`, `SelfContained=true`, `OutputPath=..\..\..\App\` olarak yapılandırıldı; `WindowsAppSdkAutoInitialize=false` / `WindowsAppSdkBootstrapInitialize=false` ayarlanarak Windows App SDK başlatması yalnızca GUI modunda (`Program.RunGui()`) elle çağrılacak hale getirildi; derleme sonrası `createdump.exe` siliniyor.
  - `LocalServiceSupervisor.cs` kullanıcı modu servisini `AegisWarp.exe --service --user-mode --parent-pid <pid>` ile başlatacak şekilde güncellendi.
  - `NamedPipeAuthorizationTests.cs`, `NamedPipeGrpcIntegrationTests.cs`, `CrashRecoveryFaultInjectionTests.cs` ve `SolutionDagTests.cs` (33 `.csproj` ve `src/` altında tek çalıştırılabilir `AegisWarp` assembly'si kuralı) güncellendi.
  - `scripts\build.ps1`, `scripts\package.ps1`, `scripts\Install-AegisWarp.ps1`, `scripts\Install-AegisWarpService.ps1`, `scripts\Uninstall-AegisWarpService.ps1`, `.gitignore` (`App/`, `AegisWarp.lnk`) ve `README.md` tek-exe düzenine geçirildi.
  - Eski `out\package\AegisWarp-v0.1.0*`, `v0.1.2*`, `v0.1.1.zip` ve eski `bin\` klasörleri silindi; kök dizinde ve Başlat Menüsü'nde `App\AegisWarp.exe` hedefli `AegisWarp.lnk` kısayolları oluşturuldu.
- **Değişen dosyalar:** `src\01-OS\AegisWarp.Native\NativeBootstrap.cs`, `src\06-ClientLogic\AegisWarp.Client.Logic\LocalServiceSupervisor.cs`, `src\08-Hosts\AegisWarp.Service\AegisWarp.Service.csproj`, `src\08-Hosts\AegisWarp.Service\ServiceEntryPoint.cs`, `src\08-Hosts\AegisWarp.Service\AegisServiceHostFactory.cs`, `src\08-Hosts\AegisWarp.Client\AegisWarp.Client.csproj`, `src\08-Hosts\AegisWarp.Client\Program.cs`, `src\08-Hosts\AegisWarp.Client\app.manifest`, `src\08-Hosts\AegisWarp.Client\Modes\*.cs`, `tests\AegisWarp.Service.Tests\*`, `tests\AegisWarp.Security.Tests\CrashRecoveryFaultInjectionTests.cs`, `tests\AegisWarp.Architecture.Tests\SolutionDagTests.cs`, `scripts\*.ps1`, `.gitignore`, `README.md`, `AegisWarp.sln`
- **Doğrulama:**
  - `scripts\build.ps1 -Configuration Release`: 0 uyarı, 0 hata → `App\AegisWarp.exe` üretildi (`hostfxr.dll`, `Assets\`, `Resources\` mevcut).
  - `scripts\test.ps1 -Configuration Release`: .NET 88/88, Rust 3/3, Go `go vet` + `go test` geçti.
  - `DOTNET_ROOT` ve `.dotnet` `PATH` olmadan smoke testler: `--restore-internet` (exit 0), `--watchdog` (exit 0), `--cli` (exit 2 + usage), GUI açılışı (3 sn sonra ayakta).
- **Kalan sorunlar / notlar:** Eski `out\package\AegisWarp-v0.1.1-win-x64\v0.1.1\Service\AegisWarp.Service.exe` dosyası yönetici `AegisWarpService` hizmeti tarafından kilitli olduğu için yerinde kaldı.

### #001 — (tarih bilinmiyor) — Başlangıç durumu (geriye dönük kayıt)
- **Yapan:** Önceki oturumlar (günlük öncesi)
- **Kullanıcı isteği:** AegisWarp projesinin ilk geliştirilmesi ve paketlenmesi.
- **Yapılanlar:** Bu günlükten önceki geçmiş ayrıntılı kayıtlı değil. Proje .NET 8 WinUI 3 + C++ (`AegisWarp.IPFilter` / `AegisWarp.NetworkUtil`) + Rust (`aegis_dpi_engine`) + Go (`aegis_tunnel_core`) bileşenleriyle kuruldu; daha önce `v0.1.0`–`v0.1.2` paketleri ayrı ayrı 6 `.exe` ile üretilmiş ve `AegisWarpService` hizmeti `v0.1.1` paketinden kurulmuştu.
- **Değişen dosyalar:** `src\`, `tests\`, `scripts\`, `docs\ARCHITECTURE.md`, `docs\BUILD.md`, `docs\SECURITY.md`
- **Doğrulama:** Geriye dönük kayıt (bu günlük öncesi çalıştırmalar burada yer almaz).
- **Kalan sorunlar / notlar:** Mimari ve güvenlik ayrıntıları için `docs\ARCHITECTURE.md`, `docs\BUILD.md` ve `docs\SECURITY.md` dosyalarına bakınız.

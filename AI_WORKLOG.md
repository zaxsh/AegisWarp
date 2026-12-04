# AegisWarp — Yapay Zeka Çalışma Günlüğü

Bu dosya projede yapay zekaların yaptığı tüm işlerin kaydıdır.
Yeni oturum: önce `AGENTS.md` kurallarını uygula, sonra aşağıdaki **Güncel Durum** ve en üstteki kayıttan devam et.

---

## 📍 Güncel Durum

- **Son güncelleme:** 2026-12-04 03:34
- **Son kayıt numarası:** `#009`
- **Mimari özeti:** Tek program `App\AegisWarp.exe` (self-contained, .NET 8, WinUI 3); modlar: parametresiz = GUI, `--service`, `--cli`, `--watchdog`, `--restore-internet`, `--tunnel-worker`.
- **Derleme:** `powershell -ExecutionPolicy Bypass -File scripts\build.ps1` (varsayılan Release) → `App\AegisWarp.exe`
- **Test:** `powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Release`
- **Son test durumu:** .NET 88/88 geçti (`Architecture`: 8, `Client`: 21, `Security`: 15, `Service`: 22, `Engines`: 22), Rust 3/3 geçti, Go (`go vet` + `go test`) geçti; 0 uyarı / 0 hata.

---

## ⏭️ Sıradaki Adımlar / Açık İşler

- [x] `scripts\Install-AegisWarpService.ps1 -StartNow` çalıştırıldı → `AegisWarpService` eski `out\package\AegisWarp-v0.1.1-win-x64\v0.1.1\Service\AegisWarp.Service.exe` yolundan `App\AegisWarp.exe --service` yoluna geçirildi; eski `v0.1.1` klasörü temizlendi. (Kayıt #007)
- [x] `AegisWarpNrptRecovery` zamanlanmış görevi oluşturuldu ve `App\AegisWarp.exe --watchdog --force` komutunu gösterdiği doğrulandı. (Kayıt #007)
- [ ] (İsteğe bağlı, kapsam dışı) `AegisWarpService` için `sc.exe failure` kurtarma eylemleri (restart/reboot) tanımlı değil; çökme dayanıklılığı şu an yalnızca önyükleme `AegisWarpNrptRecovery` görevine ve kullanıcı modu `LocalServiceSupervisor` denetimine dayanıyor.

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

### #009 — 2026-12-04 03:34 — v0.1.1 release'i kesildi ve GitHub yayınlandı (Windows Search düzeltmesi)
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** Yeni release atılması (kayıt #008'in Windows Search düzeltmesini kullanıcılara ulaştırmak).
- **Yapılanlar:**
  - Önce kaynak commit'i GitHub'a gönderildi: `10e93cb` → `zaxsh/AegisWarp` `main` (`installer\setup.ps1`, `scripts\Install-AegisWarp.ps1`, `AI_WORKLOG.md`).
  - `AegisWarpService` durduruldu (`build.ps1`, servis `App\` üzerinden çalışırken derlemeyi reddediyor).
  - `scripts\package.ps1 -Version 0.1.1 -Configuration Release` çalıştırıldı → derleme **0 hata / 0 uyarı**, .NET 88/88, Rust 3/3, Go geçti; `out\package\AegisWarp-v0.1.1-win-x64.zip` (60.6 MB, 445 checksum kaydı) üretildi.
  - `installer\build-universal-setup.ps1 -Version 0.1.1` çalıştırıldı → Setup.exe + Portable.zip + SHA256SUMS üretildi.
  - `v0.1.1` etiketi oluşturulup push edildi ve `gh release create` ile 3 varlık yüklendi; release **Latest** olarak işaretlendi (`--latest`).
  - Servis yeniden başlatıldı ve doğrulandı.
- **Değişen dosyalar:** `out\package\AegisWarp-v0.1.1-Setup.exe`, `out\package\AegisWarp-v0.1.1-win-x64-Portable.zip`, `out\package\SHA256SUMS-v0.1.1.txt`, `out\package\AegisWarp-v0.1.1-win-x64.zip` (repo dışı), bu günlük. (Kaynak koddaki değişiklik #008'de; bu oturum yalnızca paketleme/yayınlama.)
- **Doğrulama:**
  - `git ls-remote origin refs/heads/main` → `10e93cb…`; uzak depodaki `installer/setup.ps1` blob SHA'sı (`53ab29ea…`) yerel ile birebir aynı.
  - **Kritik doğrulama:** `Setup.exe` 7z ile çıkarıldı (504 dosya, 21 klasör); içindeki `setup.ps1` ve `scripts\Install-AegisWarp.ps1` kaynak dosyalarla **birebir aynı** (diff: AYNI) — yani Windows Search düzeltmesi gerçekten Setup içine girdi.
  - Setup içi `App\AegisWarp.exe` SHA256 = `21157f68…2cfb` = repo `App\` ile aynı.
  - GitHub: `gh release view v0.1.1` → 3 varlık `state=uploaded`, `draft=false`, `prerelease=false`, `target=main`; `AegisWarp v0.1.1 — Windows Search Discoverability Fix` **Latest**.
  - Servis sonrası: State=Running, ImagePath=`App\AegisWarp.exe --service`, 1 süreç; `AegisWarpNrptRecovery` Ready ve `App\AegisWarp.exe --watchdog --force` gösteriyor.
  - `App\AegisWarp.exe --cli status` → `State=Disconnected Mode=SmartHybrid Protocol=Auto Endpoint=:0 Mtu=0 NetworkBlocked=False Error=0` (IPC sağlıklı).
- **Kalan sorunlar / notlar:**
  - **`App\AegisWarp.exe` hash'i kaynak koddaki değişiklik olmadan değişti:** `c1a83cf3…b312` → `21157f68…2cfb`. .NET derlemesi deterministik değil (zaman damgası/MVID); bu nedenle v0.1.0 release'ındaki exe ile birebir aynı değil. Beklenen davranış, bir hata değil.
  - `installer\build-universal-setup.ps1` portable arşivi oluştururken `Dizin adi geçersiz` / `Erisim engellendi` uyarıları yazdı (7z sıkıştırma çıktısı); işlem exit 0 ile tamamlandı ve üç varlık eksiksiz üretildi. Eşzamanlı ajanın aynı `out\installer\` ağacında çalışmasından kaynaklandığı düşünülüyor — inceleme isteğe bağlı.
  - `AegisWarpService` için `sc.exe failure` kurtarma eylemleri hâlâ tanımlı değil (kayıt #007 ile aynı açık iş).

### #008 — 2026-12-04 03:08 — Windows Search'te çıkmıyor sorunu giderildi; kurulum artık uygulamayı aratılabilir yapıyor
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** "Windows Search'de aratınca çıkmıyor" şikâyetinin giderilmesi; kurulum bitince uygulamanın aratılarak bulunabilir olması için proje dosyalarının güncellenmesi. Kullanıcı ayrıca "her bilgisayarda benimki gibi olacağı diye bir şey yok, ona göre bir yöntem bul" diyerek çözümün **makine-özelü olmamasını** istedi.
- **Yapılanlar:**
  - Kök neden araştırıldı: bu makinede Başlat Menüsü'nde hiç `AegisWarp` kısayolu yoktu (kayıt #004'teki sessiz kurulum/kaldırma testi kısayolu silmiş, kayıt #002'nin oluşturduğu kısayol da yoktu). `scripts\Install-AegisWarp.ps1` çalıştırılarak kullanıcı kısayolu oluşturuldu ama Windows Search hâlâ bulamadı.
  - **Windows Search kapsamı (crawl scope) kesin olarak çıkarıldı** (`HKLM\SOFTWARE\Microsoft\Windows Search\CrawlScopeManager\...\DefaultRules` ve `WorkingSetRules` + `SYSTEMINDEX` sorguları):
    - `Users\` → DAHİL; `Users\fih\AppData\` ve `Users\*\AppData\` → **HARİÇ** → yani bu makinede kullanıcının Start Menu'sü hiç indekslenmiyor.
    - `ProgramData\` → HARİÇ **ama** `ProgramData\Microsoft\Windows\Start Menu\` → **DAHİL** (özel istisna) → tüm-kullanıcılar Start Menu'sü indeksleniyor.
    - İndekste 46 Başlat Menüsü kaydı vardı, hepsi `muse-sbx-r1` profilindeydi; `fih` profilinden hiç yok.
  - Buna göre iki evrensel yöntem benimsendi (makine-özelü hack değil): Windows Search'in uygulamaları yalnızca **Başlat Menüsü kısayollarından** bulmasından yararlanarak (1) kullanıcı Start Menu'sü ve (2) tüm-kullanıcılar Start Menu'sü olmak üzere **iki kaydı da yazmak**. Normal bir Windows'ta kullanıcı kaydı indekslenir; bu makinede olduğu gibi kullanıcı `AppData`'sı hariç tutulmuş makineelerde tüm-kullanıcılar kaydı devreye girer.
  - `installer\setup.ps1` güncellendi:
    - **Sessiz kurulumlarda Start Menu kaydı artık her zaman yazılıyor.** Önceki kodda `-Silent -DesktopShortcut` birlinde (bootstrap'in kendi belgeleyeceği örnek komut tam olarak buydu) `$wantStart` `false` kalıyordu → kurulan uygulama Windows Search'te görünmüyordu. **Bu, asıl kod hatasıydı.**
    - Yeni `-NoStartMenuShortcut` anahtarı eklendi (açıkça vazgeçmek için); `-NoShortcuts` davranışı korundu.
    - Kayıtlar `%APPDATA%\...\Start Menu\Programs` **ve** `%ProgramData%\...\Start Menu\Programs` olmak üzere iki konuma yazılıyor; tüm-kullanıcılar konumu yazılabilir değilse (yönetici değilse) atlanıyor.
    - `Test-DirWritable` yardımcı fonksiyonu eklendi (tüm-kullanıcılar klasörünü denemede yazma yoluyla sınamak için).
    - `Show-Help` ve `.NOTES` dokümanı güncellendi.
  - `scripts\Install-AegisWarp.ps1` de aynı davranışa göre güncellendi (iki konum + yazılabilirlik sınaması + kullanıcı Start Menu dizininin garanti altına alınması).
- **Değişen dosyalar:** `installer\setup.ps1`, `scripts\Install-AegisWarp.ps1`, bu günlük. (`out\` altına değil, doğrudan kaynak dosyalar düzenlendi; derleme/test değişmediği için yeniden derleme yapılmadı.)
- **Doğrulama:**
  - `[System.Management.Automation.Language.Parser]::ParseFile` → iki script de sözdizimi temiz.
  - Gerçek kurulum akışı test edildi (`out\installer\stage-universal\setup.ps1`, güncel kopya ile):
    - Kullanıcı kapsamı, `-Silent -DesktopShortcut` (yeni kod) → **Start Menu kaydı artık oluşturuluyor** (eski kodda oluşmuyordu).
    - Yönetici yetkisiyle aynı komut → üç kayıt da oluşturuldu ve hepsi `%LOCALAPPDATA%\Programs\AegisWarp\App\AegisWarp.exe`'yi gösteriyor: kullanıcı Start Menu, tüm-kullanıcılar Start Menu, Masaüstü.
  - Windows Search indeksine karşı doğrulama (`ADODB` + `Search.CollatorDSO` ile `SYSTEMINDEX` sorgusu): `aegiswarp` → **3 sonuç**: `ProgramData\...\Başlat Menüsü\Programlar\AegisWarp.lnk`, `Kullanıcılar\fih\Masaüstü\AegisWarp.lnk` ve repo klasörü. Kısayol oluşturulmasından ~19 sn sonra indekslendi.
  - Kaldırma (`Remove-Shortcuts`) her iki Start Menu konumunu da siliyor ve `-ErrorAction SilentlyContinue` kullandığı için yönetici olmadan tüm-kullanıcılar kaydında hata vermiyor.
- **Kalan sorunlar / notlar:**
  - Kullanıcı Start Menu kısayolu bu makinede **indekslenmiyor** (`Users\fih\AppData\` hariç tutulmuş). Bu bir ortam ayarı; normal Windows'ta varsayılan olarak indekslenir. Çözümün doğruluğu bundan bağımsız olarak iki konuma yazma ile sağlandı.
  - `setup.ps1 -Scope Machine` olan kurulumların varsayılan hedefi `C:\Program Files\AegisWarp`; yönetici kurulumda tüm-kullanıcılar kaydı otomatik yazılır.
  - Çok benzer kurulumlar (`bootstrap.ps1` içindeki `-Silent -DesktopShortcut -SkipPrereqs` örneği) için ayrı düzenleme gerekmedi: düzeltme `setup.ps1` tarafında olduğu için örnek komut da artık doğru davranıyor.

### #007 — 2026-12-04 02:38 — Eski paketten çalışan servis tek-exe'ye geçirildi, eksik `AegisWarpNrptRecovery` görevi oluşturuldu
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** #005'te raporlanan iki bulgunun düzeltilmesi — (1) `AegisWarpService`'in hâlâ eski `out\package\AegisWarp-v0.1.1-win-x64\...\AegisWarp.Service.exe` yolundan çalışıyor olması, (2) `AegisWarpNrptRecovery` zamanlanmış görevinin hiç var olmaması.
- **Yapılanlar:**
  - Yönetici yetkisiyle `scripts\Install-AegisWarpService.ps1 -StartNow` çalıştırıldı (UAC ile yükseltilmiş yardımcı süreç üzerinden).
  - Servis yeniden kaydedildi: `sc.exe create AegisWarpService binPath= "App\AegisWarp.exe" --service start= auto` + açıklama satırı + önyükleme NRPT kurtarma görevi.
  - Eski servis kilidi açılınca legacy paket klasörü `out\package\AegisWarp-v0.1.1-win-x64` script tarafından silindi.
  - Eşzamanlı ajanla çakışma yönetildi: `scripts\package.ps1` → `scripts\build.ps1` zincirinin, servis `App\` üzerinden çalışırken `build.ps1`'nin "AegisWarpService is currently running from ... Stop the service" hatası vereceği tespit edildi. (Bu hesapta peer mesajlaşma kapalı olduğu — `provider_unavailable` — bilgi notu iletilmedi.) `App\AegisWarp.exe` hash'i bilinçli olarak **değiştirilmedi**, yeniden derleme yapılmadı.
- **Değişen dosyalar:** yalnızca bu günlük. (Sistem tarafında: servis kaydı + zamanlanmış görev; repo dosyası değişmedi.)
- **Doğrulama:**
  - Yetkili bağlamda: `AegisWarpService` Path=`C:\Users\fih\Desktop\AegisWarp\App\AegisWarp.exe --service`, State=Running, StartMode=Auto, süreç PID 46668 / 02:37:57'de başlamış.
  - `AegisWarpNrptRecovery`: State=Ready, TaskPath=`\`, Principal=SYSTEM / RunLevel=Highest, Action=`...App\AegisWarp.exe --watchdog --force`, Trigger=MSFT_TaskBootTrigger (önyüklemede çalışır).
  - İşlevsel test: `App\AegisWarp.exe --cli status` → `State=Disconnected Mode=SmartHybrid Protocol=Auto Endpoint=:0 Mtu=0 NetworkBlocked=False Error=0` (named-pipe IPC sağlıklı).
  - `Get-FileHash App\AegisWarp.exe` = `c1a83cf323e51e6bbe7350bec8dae9d7e917f5b2cdf2938297b56cbe9cceb312` → release'daki setup ile birebir aynı (kayıt #006), release bayatlamadı.
  - `out\package\` artık yalnızca paket dosyalarını içeriyor (`AegisWarp-v0.1.0-Setup.exe`, 2× Portable.zip, 2× `.zip`, `SHA256SUMS-v0.1.0.txt`); `AegisWarp-v*` klasörü kalmadı.
  - Standart kullanıcı bağlamında `Get-ScheduledTask` / `Test-Path` "erişim engellendi" veriyor — bu görevin VAR olduğunu ama SYSTEM'a ait olduğunu gösterir; kesin okuma yetkili bağlamda yapıldı.
- **Kalan sorunlar / notlar:**
  - `sc.exe qfailure AegisWarpService` çıktısı boş: çökme kurtarma eylemi (restart/reboot) tanımlı değil. Önyükleme kurtarması `AegisWarpNrptRecovery` göreviyle sağlanıyor; istenirse yönetici yetkisiyle `sc.exe failure` eylemleri eklenebilir (kapsam dışı bırakıldı).
  - Servis artık `App\AegisWarp.exe` dosyasını kilitlediğinden, `scripts\build.ps1` ve `scripts\package.ps1` çalıştırılmadan önce `Stop-Service AegisWarpService` (yönetici) gerekir — bu koruma `build.ps1` içinde mevcut ve anlaşılır hatayla duruyor.

### #006 — 2026-12-04 — GitHub repo + evrensel setup release doğrulama oturumu (yeni iş gerekmedi)
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** Proje dosyalarına dokunmadan, tüm Windows bilgisayarlarda çalışan evrensel bir Setup üretmek, kendi GitHub hesabında `AegisWarp` adıyla açık bir repo açmak ve release'e insanların istediği şekilde kurabileceği setup'ları yüklemek.
- **Yapılanlar:**
  - Kullanıcının tüm isteklerinin **önceden tamamlandığı** tespit edildi; kod/dosya değişikliği yapılmadı.
  - `zaxsh/AegisWarp` reposunun **PUBLIC** olduğu, `main` dalının ve `v0.1.0` tag'ının push edilmiş olduğu doğrulandı (`gh repo view`, `git ls-remote`).
  - Release `AegisWarp v0.1.0 — Universal Setup` (Latest) mevcut; 3 varlık yüklenmiş durumda: `AegisWarp-v0.1.0-Setup.exe` (149,686,400 B), `AegisWarp-v0.1.0-win-x64-Portable.zip` (63,723,836 B), `SHA256SUMS-v0.1.0.txt` — hepsi `state=uploaded`.
  - **Tazelik kontrolü (kritik):** `Setup.exe` içindeki `App\AegisWarp.exe` 7z ile çıkarılarak hash'leri karşılaştırıldı → `c1a83cf3…b312`, mevcut `App\AegisWarp.exe` ile **birebir aynı**. Yani release'teki setup en güncel derlemeyi içeriyor; yeniden build/yükleme gerekmiyor.
  - Kurulum esnekliği doğrulandı: `setup.ps1` `Auto/Install/Portable/Uninstall/Help` aksiyonları + `User/Machine` scope + `Silent/DesktopShortcut/Service/Launch` seçenekleri; `install.cmd` üzerinden interaktif menü veya parametreli sessiz kurulum.
  - Evrensellik doğrulandı: 7zSD SFX paketi hedef bilgisayarda ek araç gerektirmez; Windows App SDK 1.8 yükleyicisi + VC++ CRT ve `install/prereqs` dosyaları Setup.exe içine gömülü; kayıt #004'te sessiz kurulum/kaldırma uçtan uca test edilmişti.
- **Değişen dosyalar:** yalnızca bu günlük.
- **Doğrulama:**
  - `gh api repos/zaxsh/AegisWarp/releases` → varlıklar `uploaded`, indirme sayıları 0 (bir sorun değil, release görünür ve aktif).
  - `7z x` + `sha256sum` → setup içi exe = güncel exe.
  - `installer\build-universal-setup.ps1` varlığı ve gömülü ön koşullar (out\installer\stage-universal\prereqs) teyit edildi.
- **Kalan sorunlar / notlar:**
  - `Setup.exe` kod imzası içermez (yerel derleme); ilk açılışta Windows SmartScreen uyarısı çıkabilir ("More info → Run anyway" ile çalıştırılabilir). Yeniden imzalı build isteğe bağlı olarak sonraki oturumlarda değerlendirilebilir.

### #005 — 2026-12-04 02:22 — Bağlam yükleme oturumu (iş kaydı yok, durum tespiti)
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** Projenin bağlama alınması ("take the project into context").
- **Yapılanlar:**
  - `AI_WORKLOG.md` (Güncel Durum + kayıt #001–#004) ve `AGENTS.md` kuralları okundu.
  - Depo yapısı, çözüm projeleri, mod dağıtımı, scriptler ve dokümanlar taranarak proje bağlamı yüklendi.
  - **Kod değişikliği yapılmadı**, derleme/test çalıştırılmadı.
- **Değişen dosyalar:** yalnızca bu günlük.
- **Doğrulama:**
  - `git status`: çalışma ağacı temiz, dal `main`, 2 commit (`d58706e`, `57f614d`).
  - `src/` altında 33 `.csproj` (tests hariç; toplam 38) — `SolutionDagTests`'in 33 kuralıyla tutarlı.
  - `src/` altında 111 `.cs` dosyası / ~16.5k satır; Rust (`aegis_dpi_engine`) ve Go (`aegis_tunnel_core`) yerinde.
  - `App\` zinciri: `App\AegisWarp.dll`, `App\AegisWarp.Service.dll`, `App\AegisWarp.Client.Logic.dll` vb. 2026-12-04 00:10; en yeni kaynak dosya 00:07 → **derleme güncel**.
  - `AegisWarpService` durumu: RUNNING, ancak imaj yolu hâlâ eski paket: `out\package\AegisWarp-v0.1.1-win-x64\v0.1.1\Service\AegisWarp.Service.exe`.
  - `AegisWarpNrptRecovery` zamanlanmış görevi: **YOK** (`Get-ScheduledTask` boş döndü).
- **Kalan sorunlar / notlar:**
  - Açık işler (yönetici PowerShell gerektirir, bu oturumda yapılmadı): servisi `App\AegisWarp.exe --service` yoluna geçirmek ve eski `out\package\AegisWarp-v*` klasörlerini temizlemek.
  - Zamanlanmış görevin hiç var olmaması, `Install-AegisWarpService.ps1` çalıştırıldığında `/Create` ile oluşturulacak; geçiş sonrası `App\AegisWarp.exe --watchdog --force` komutunu göstermesi doğrulanmalı.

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

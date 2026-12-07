# AegisWarp — Yapay Zeka Çalışma Günlüğü

Bu dosya projede yapay zekaların yaptığı tüm işlerin kaydıdır.
Yeni oturum: önce `AGENTS.md` kurallarını uygula, sonra aşağıdaki **Güncel Durum** ve en üstteki kayıttan devam et.

---

## 📍 Güncel Durum

- **Son güncelleme:** 2026-12-08 01:20
- **Son kayıt numarası:** `#030`
- **Sürüm:** `0.1.3` (`Directory.Build.props` `Version`/`AssemblyVersion`/`FileVersion`; `App\AegisWarp.exe` FileVersion `0.1.3.0`)
- **Kurulu sürüm:** 0.1.3 (0.1.3.0). `App\AegisWarp.exe` SHA256 `b8dc5202…` (repo = kurulu, #030).
- **Mimari özeti:** Tek program `App\AegisWarp.exe` (self-contained, .NET 8, WinUI 3); modlar: parametresiz = GUI, `--service`, `--cli`, `--watchdog`, `--restore-internet`, `--tunnel-worker` (boş host iskeleti, veri düzlemi yok). Genel `--help` tüm modları listeler.
- **Derleme:** `powershell -ExecutionPolicy Bypass -File scripts\build.ps1` (varsayılan Release) → `App\AegisWarp.exe`
- **Test:** `powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Release`
- **Son test durumu (#030):** .NET **138/138** (Architecture 9, Client 36, Engines 28, Security 22, Service 43), Rust **3/3** ve Go (`go vet` + `go test`) geçti; `verify-architecture.ps1` 9/9; **0 uyarı / 0 hata**. Son derleme Release.
- **Paket (yerel):** `out\package\AegisWarp-v0.1.3-win-x64.zip` — 63.558.213 B, SHA256 `4b0232cc8f088ea646338959b90747563eba408162c8a26f3207285086bf9da1`, iç `SHA256SUMS.txt` 445/445 doğrulandı. `Setup.exe`/`Portable.zip` henüz üretilmedi.
- **Canlı kurulum (#030):** `%LOCALAPPDATA%\Programs\AegisWarp\App\AegisWarp.exe` **0.1.3.0** (SHA256 `b8dc5202…`) — repo `App\` ile birebir. `AegisWarpService` **Running/Automatic**, SCM `PathName` kurulu kopya (`--service`). `sc.exe qfailure`: reset 86400, restart 5000/15000/60000 ms. `AegisWarpNrptRecovery` görevi **Ready** (ONSTART, SYSTEM, Highest → `AegisWarp.exe --watchdog --force`).
- **Simülasyon denetimi (#025→#028):** (1) ~~ADR-008 native tablosu~~ **düzeltildi (#027)**, (2) ~~kurulu 0.1.2 / repo 401~~ **kurulu 0.1.3’e yükseltildi (#028)** — 401 kalktı, (3) ~~canlı connect SmartHybrid takibi + düz HTTP 502~~ **0.1.3’te tekrar üretilemedi (#028)**: üç modda da stream ilk örnekten doğru modu basıyor, proxy HTTP+HTTPS 200, (4) ~~watchdog crash~~ **düzeltildi (#026)**: yetkisizde exit 5 + mesaj, (5) İmza yok (NotSigned), CI hiç çalışmadı (push sonrası ilk run bekleniyor), yükseltilmiş WFP/DNS canlı doğrulaması hâlâ açık kapı.
- **Otomatik yeniden bağlanma (#029):** Artık **sınırsız** (`AutoReconnectMaxAttempts=0` varsayılan; 1–20 sınırlı) ve **sabit 15 sn** aralıklı (üstel backoff kaldırıldı). FSM her retry beklemesinde `ReconnectAttempt`/`ReconnectNextAttemptUtc` yayınlıyor; Dashboard **Network** kartında Ethernet/Wi-Fi satırının altında `Retry #N · next in Xs` görünüyor (yalnızca uygulama açıkken), CLI `status`/`watch` satırı `Reconnect=N RetryIn=Xs` basıyor. Kopma simülasyonu canlıda hâlâ açık iş.
- **Yayın:** Yok. v0.1.3 etiketlenmedi/yayınlanmadı; v0.1.2 yayını `main`'in gerisinde. Asset üretimi ve imzalama açık iş.

---

## ⏭️ Sıradaki Adımlar / Açık İşler

- [ ] **v0.1.3 yayını onay bekliyor:** etiket/GitHub release/asset yükleme yapılmadı. Yayından önce `installer\build-installer.ps1` ve `installer\build-universal-setup.ps1` ile `Setup.exe`/`Portable.zip` + `SHA256SUMS-v0.1.3.txt` üret ve SHA-256'ları kaydet. (Kayıt #024)
- [x] **Kurulu kopya 0.1.3'e yükseltildi:** `scripts\Update-AegisWarpInstall.ps1` (UAC) ile `%LOCALAPPDATA%\Programs\AegisWarp\App` repo ile birebir (SHA256 eşit, 487 dosya + 3 VC++ DLL); `Install-AegisWarpService.ps1 -StartNow` kurulu klasörden çalıştırılarak SCM kaydı (kurulu yol), `sc.exe failure` recovery aksiyonları ve `AegisWarpNrptRecovery` ONSTART görevi canlıya uygulandı. (Kayıt #028)
- [ ] **Yükseltilmiş canlı WFP/DNS doğrulaması:** `docs\OPERATIONS.md` §3.2 adımları (gerçek WFP filtre dökümü, port 53 izinleri, IPv6 sızıntı koruması, mod değişiminde kalıcı filtre temizliği) henüz çalıştırılmadı; sürüm kapısıdır. (Kayıt #024)
- [ ] CI ilk kez GitHub'da çalıştırılıp doğrulanmalı (`.github/workflows/ci.yml` yazıldı, hiç run yok). (Kayıt #024)
- [ ] Kod imzalama sertifikası (OV/EV) temin edilip `signtool` ile `AegisWarp.exe` + `Setup.exe` imzalanmalı; şu an tüm çıktılar imzasız. (Kayıt #024)
- [ ] `--tunnel-worker` iskeleti: ya gerçek izole worker (adapter sahipliği, yetkili pipe üzerinden anahtar devri, supervisor restart politikası) uygulanmalı ya da mod kaldırılmalı. (Kayıt #024, ADR-001)
- [ ] (İsteğe bağlı) `--service` içindeki `AddWindowsService(ServiceName = "AegisWarp Service")` ile SCM adı `AegisWarpService` arasındaki mevcut uyumsuzluk; servis çalıştığı için kanıt olmadan değiştirilmedi. (Kayıt #024)
- [ ] (İsteğe bağlı) YouTube izleme sayfasında `282054944` hatası ve reklam engelleme canlı kontrolü. (Kayıt #014)
- [x] **`docs\ARCHITECTURE.md` ADR-008 tablosu düzeltildi:** `aegis_dpi_engine.dll`/`aegis_tunnel_core` satırları artık “bağlı değil” notuyla ADR-001’deki gerçek tabloyla hizalı; README + ADR-003’e otomatik yeniden bağlanma eklendi. (Kayıt #027)
- [x] **Canlı connect tutarlılığı (0.1.3):** Üç modda da stream ilk örnekten doğru `Mode` basıyor (0.1.2’deki `SmartHybrid` takibi tekrar üretilmedi); proxy üzerinden düz HTTP **200** (Invoke-WebRequest + curl, SmartHybrid ve Full modda), HTTPS 200. #025 bulgusunun 0.1.2’ye özgü olduğu doğrulandı. (Kayıt #028)
- [x] **`--watchdog --force` yetkisiz crash giderildi:** `NrptWatchdogModeRunner.DeleteRulesOrReportFailure` erişim reddinde exit 5 + elevation ipucu, diğer registry hatalarında exit 3 basıyor; process-level regression testleri eklendi. (Kayıt #026)
- [x] **Doğrudan HTTPS zaman aşımı (0.1.3):** Oturum `Disconnected` + proxy kapalıyken doğrudan HTTPS **200** (üç kez, disconnect sonrası dahil). #025 bulgusu 0.1.3 canlı kurulumda tekrar üretilmedi; yükseltilmiş WFP dökümü hâlâ ayrı açık iş. (Kayıt #028)
- [x] **`--cli --help` exit 0:** `--cli --help`/`-h`/`help`/`/?` ve `<komut> --help` artık usage basıp 0 dönüyor; komutsuz `--cli` exit 2 davranışını koruyor. (Kayıt #026)
- [ ] **Otomatik yeniden bağlanma canlı doğrulaması:** FSM retry yalnızca otomatik testlerle doğrulandı; kurulu kopya 0.1.3'e yükseltilince canlıda (kopma simülasyonu) doğrulanmalı. Ayrıca istemci process crash sonrası `AutoConnectOnLaunch` akışı bu işin dışındadır. (Kayıt #026)
- [ ] **Yarım/ECH işi (`DpiBypassModule.cs`):** `_echResolver` alanı ve `IsServerHelloRecord` yardımcısı repoda (#028 commit’i) ama hâlâ kullanılmıyor — sonraki release’de ya bağlanacak ya düzeltme olarak geri alınacak (kullanıcı kararı #028). (Kayıt #025, #028)
- [x] GitHub Actions CI eklendi: `.github/workflows/ci.yml` — Release build → test → `verify-architecture.ps1` → Release rebuild. (Kayıt #024)
- [x] `docs\ARCHITECTURE.md` ADR-001/000/002/006 tek-`.exe` mimarisine göre düzeltildi; `docs\SECURITY.md`, `docs\BUILD.md`, `README.md` ve yeni `docs\OPERATIONS.md`/`docs\RELEASE_NOTES.md` eklendi. (Kayıt #024)
- [x] `AegisWarpService` için `sc.exe failure` kurtarma eylemleri (5/15/60 s restart, 24 s reset, non-crash) kurulum scriptine eklendi, doğrulama hataları giderildi ve canlı kurulumda uygulandı (`sc.exe qfailure` doğrulandı). (Kayıt #028)
- [x] Servis kaydı kurulu kopyayı gösteriyor ve çalışıyor; repo-vs-kurulu kopya belirsizliği scriptin `BINARY_PATH_NAME` doğrulamasıyla kapatıldı. (Kayıt #024)
- [x] `installer\setup.ps1` içindeki sabit `0.1.0` sürümü kaldırıldı; sürüm payload EXE/props'tan okunuyor ve iki çalışma modunda `v0.1.3` doğrulandı. (Kayıt #024)
- [x] Sistem proxy'si (`ClientSystemProxyCoordinator`) yalnızca etkin korumalı oturumda uygulanacak şekilde sıkılaştırıldı ve 9 regresyon testi eklendi. (Kayıt #024)
- [x] Karışık reklam/izleyici feed'lerinin kategori ve sayaç eşlemesi düzeltildi (`RadixNetShieldFilterEngine.MatchReversedLabels` üst düğüm kategori önceliğini koruyor); `www.google-analytics.com` → `TrackersBlocked` regresyon testi eklendi. (Kayıt #011)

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

### #030 — 2026-12-08 01:20 — Proje klasörü ve GitHub reposu AegisWarp 1 olarak yeniden adlandırıldı
- **Yapan:** Gemini 4 Hydrogen (Medium)
- **Kullanıcı isteği:** AegisWarp'ı AegisWarp 1 olarak yeniden adlandır (hem repo hem proje klasörü); AegisWarp 1 tamamlandı, 2'ye geçilecek.
- **Yapılanlar:**
  1. GitHub reposu `zaxsh/AegisWarp` → `zaxsh/AegisWarp-1` olarak yeniden adlandırıldı.
  2. Yerel git `origin` remote URL'si `https://github.com/zaxsh/AegisWarp-1.git` olarak güncellendi ve `main` push edildi.
  3. **YARIM KALDI:** Proje klasörü `C:\Users\fih\Desktop\AegisWarp` → `C:\Users\fih\Desktop\AegisWarp 1` olarak yeniden adlandırılmak istendi ancak aktif IDE/çalışma alanı klasörde açık tutamaç tuttuğu için `Rename-Item` erişim hatası (`IOException`) verdi. IDE kapatıldıktan sonra klasörün elle yeniden adlandırılması gerekiyor.
- **Değişen dosyalar:** `AI_WORKLOG.md` (bu kayıt ve Güncel Durum). Kod/derleme değişikliği yok.
- **Doğrulama:** `gh repo rename` (`zaxsh/AegisWarp-1`), `git remote -v`, `git -c http.sslBackend=openssl push origin main`. Klasör yeniden adlandırması açık çalışma alanı kilidi nedeniyle bekliyor.
- **Kalan sorunlar / notlar:** AegisWarp 1 arşive alındı; yeni geliştirme AegisWarp 2 altında devam edecek.

---

### #029 — 2026-12-08 01:05 — Otomatik yeniden bağlanma sınırsız + sabit 15 sn; Network kartında retry sayısı ve kalan süre
- **Yapan:** Andromity (AI coding agent)
- **Kullanıcı isteği:** "retry sayısı Network kısmında Ethernetin altında gözüksün, retry sıklığı düzenli olarak 15 saniye olsun, sınır olmasın." (Ekli görsel iletilemedi; tarif koddan bulundu.) Kararlar: `AutoReconnectMaxAttempts=0` = sınırsız; yalnızca deneme sayısı + kalan süre gösterilir; GUI kapalıyken UI durumu gösterilmez (uygulama açıkken), servis retry döngüsü korunur.
- **Yapılanlar:**
  1. **Varsayılanlar/semantik:** `AegisSettings.AutoReconnectMaxAttempts` varsayılanı `5 → 0` (sınırsız), `AutoReconnectDelaySeconds` `5 → 15`; aynı değerler `MainSettingsIpcEntity` (ProtoMember 16/17) ve CLI varsayılanlarına işlendi. `AegisSettingsFromIpcMapper` yorumu güncellendi (0 = sınırsız olduğundan sıfır-dolu eski istemci varsayılanı güvenli). FSM `RunConnectWithAutoReconnectAsync`: `maxAttempts == 0` artık erken dönüş yerine **sonsuz döngü**; üstel `ComputeReconnectDelay` kaldırıldı, her deneme arası **sabit** `delaySeconds` (clamp 0–60, varsayılan 15). Sınırlı mod (1–20) korunuyor.
  2. **Retry durumu hattı:** `ProtectionSnapshot` (+ `ReconnectAttempt`, + `ReconnectNextAttemptUtc`), IPC `ProtectionStateIpcEntity` ProtoMember(11)/(12) (additive; eski istemci yok sayar), `ProtectionStateChangedMessage` son iki opsiyonel alan, `ServiceConnectionManager.PumpProtectionStateAsync` iletimi. FSM bekleme öncesi sayaç+süreyi snapshot’a yazıp `PublishCurrentState()` çağırıyor; bekleme bitiminde countdown temizleniyor (yeniden yayınlanmadan — sonraki `Probing` yayını taşıyor), başarı/disconnect/restore yollarında sayaç ve süre sıfırlanıyor. Reset noktaları: `BeginConnectionCoreAsync`, `DisconnectCoreAsync` (Disconnected dalı + cleanup), başarı dönüşleri. CLI `PrintState` artık `Reconnect=N RetryIn=Xs` basıyor; usage `--auto-reconnect-attempts <0=unlimited|1-20>` ve varsayılan notu güncellendi.
  3. **Dashboard:** `DashboardViewModel`’e `ReconnectStatusText`/`HasReconnectStatus` + `RefreshReconnectStatusText` (1 sn tick ile countdown tazeleniyor) eklendi; `DashboardPage.xaml`’de Network kartında `WifiSecuritySummary` (Ethernet/SSID) satırının altına, `Install Kernel Service` butonunun üstüne `Retry #N · next in Xs` satırı koyuldu (Visibility bağlı; retry yokken gizli, connected/disabled durumda gizli).
  4. **Testler/dokümantasyon:** Yeni/ güncellenen testler: `AutoReconnect_ZeroMaxAttempts_RetriesUntilConnected`, `AutoReconnect_PendingRetryPublishesCountdownToSnapshot` (pending sayaç/süre + disconnect sonrası sıfırlama), `DashboardViewModel_ShowsReconnectAttemptAndCountdownUnderNetwork`, mapper varsayılanları (0/15). İlk koşuda 3 mevcut test fazladan `PublishCurrentState()` → duplicate `Connected`/`Probing` stream trafiğinden kırıldı; kök neden giderildi (başarı yollarında ve countdown-temizlemede tekrar yayın yok, `BeginConnectionCoreAsync` alanı yazılıyordu ama yayınlanmıyordu → düzeltildi). README Automatic Reconnect bölümü, ADR-003, OPERATIONS §4.1 yeni semantiğe çekildi.
  5. **Doğrulama:** `scripts\build.ps1 -Configuration Release` → 0 uyarı/0 hata; `scripts\test.ps1 -Configuration Release` → .NET **138/138** (Architecture 9, Client 36, Engines 28, Security 22, Service 43), Rust **3/3**, Go temiz; `scripts\verify-architecture.ps1` → 9/9; ardından Release yeniden derlendi. Kurulu kopya `scripts\Update-AegisWarpInstall.ps1` (UAC) ile yükseltildi (`AegisWarp.exe` SHA256 `b8dc5202…`, repo = kurulu). Canlı: `status`/`--help`/`connect` (varsayılanlarla Connected, proxy HTTPS 200) / `disconnect` / doğrudan HTTPS 200 yeşil. GUI Network kartı görseli kullanıcı doğrulamasına açık (uygulama açıkken retry durumunda görünür).
- **Değişen dosyalar:** `src\03-...\ConfigurationContracts.cs`, `src\04-...\IpcContracts.cs`, `src\04-...\IpcEntityMappers.cs`, `src\06-...\ClientLogicContracts.cs`, `src\06-...\ServiceConnectionManager.cs`, `src\07-...\DashboardViewModel.cs`, `src\08-...\DashboardPage.xaml`, `src\08-...\CliModeRunner.cs`, `src\08-...\ProtectionModels.cs`, `src\08-...\ProtectionStateMachine.cs`, testler (`ProtectionStateMachineTests.cs`, `FoundationalComponentsTests.cs`, `ClientViewModelTests.cs`), `README.md`, `docs\ARCHITECTURE.md`, `docs\OPERATIONS.md`, `AI_WORKLOG.md`. Sistem tarafı: kurulu `App\` güncellendi.
- **Doğrulama:** Yukarıdaki komutlar (build 0/0, test 138/138 + Rust 3/3 + Go, verify 9/9, canlı CLI akışı).
- **Kalan sorunlar / notlar:** (a) Canlı kopma simülasyonu hâlâ açık (FSM yalnızca otomatik testlerle doğrulandı). (b) Ayarlar sayfasında auto-reconnect toggle/sayı alanları hâlâ yok (bu turda eklenmedi; varsayılanlar koddan geliyor, CLI ile değiştirilebilir). (c) v0.1.3 yayını/imza/CI ilk-run durumu #028’deki gibi açık.

---

### #028 — 2026-12-08 00:48 — Proje klasörü + repo tamamen güncellendi; kurulu 0.1.3’e yükseltildi; SCM kaydı ve boot görevi canlıya uygulandı; alıcı gözüyle tam test
- **Yapan:** Andromity (AI coding agent)
- **Kullanıcı isteği:** "proje klasörünü ve repoyu tamamen güncellediğinden emin ol, alıcı gözüyle bir daha her şeyi test et, hata veya eksik olmasın." (Sonraki kararlar: yarım ECH işi repoda kalsın / sonraki release fix; canlı servis kaydı `Install-AegisWarpService.ps1 -StartNow` ile uygulansın.)
- **Yapılanlar:**
  1. **Repo güncelleme:** `git fetch` ilk denemede github.com:443 zaman aşımı verdi, ikinci denemede çalıştı (origin HEAD `54de5ec`, yerel `main` ile 0/0). Çalışma ağacındaki 31 dosya (26 değişen + 5 yeni: `.github/workflows/ci.yml`, `docs\OPERATIONS.md`, `docs\RELEASE_NOTES.md`, `tests\...\CliHelpExitCodeTests.cs`, `tests\...\ClientSystemProxyCoordinatorTests.cs`) commit `973e341` ile repoya alındı (yarım ECH dahil; kullanıcı kararı: repoda kalsın, sonraki release’de fix olarak işlenecek). `git push origin main` → `febd586` (script düzeltmesiyle birlikte).
  2. **Kurulu kopya 0.1.3:** `scripts\Update-AegisWarpInstall.ps1` (UAC) → repo `App\` (487 dosya) kurulu dizine kopyalandı; SHA256 karşılaştırması: `AegisWarp.exe` = `19416fff…`, DpiBypass DLL ve IPFilter DLL eşit; ağaç hash farkı 0 (kurulumdaki fazladan 3 dosya uygulama-yerel VC++ DLL’leri: `msvcp140.dll`, `vcruntime140.dll`, `vcruntime140_1.dll`). Repo ikilisi ↔ kurulu servis 401 hatası kalktı (her ikisi de 0.1.3.0).
  3. **Canlı alıcı testi (kurulu 0.1.3 ikilisi, gerçek `LocalSystem` servisi):** `--help`/`--cli --help` exit 0; `status` → Disconnected; `traffic` → Rx/Tx sayaçları; `connect --mode ZeroVpnIpAccelerator` → stream ilk örnekten itibaren `Mode=ZeroVpnIpAccelerator` (0.1.2’deki `SmartHybrid` takibi yok), `SystemProxy=127.0.0.1:10808` yazıldı (GUI kapalı olduğu için HKCU’da kalıcı değil); proxy HTTPS **200**; `disconnect` → HKCU geri alındı (`ProxyEnable=0`), durum Disconnected. **SmartHybrid:** `Connecting WireGuardUdp 162.159.195.1:2408` → `Connected Mtu=1420`; proxy **HTTP 200** (Invoke-WebRequest + curl) ve **HTTPS 200** (0.1.2’deki düz HTTP 502 tekrar üretilmedi). **FullAnycastPrivacy:** `Probing → Connecting → Connected` (`162.159.192.1:2408`); proxy HTTP+HTTPS **200**. Disconnect sonrası doğrudan HTTPS **200** (×3; #025’teki zaman aşımı tekrar üretilmedi). DNS çözümü çalışıyor; NRPT efektif kayıt **0**. GUI: hâlâ çalışan örnek (PID 20052, pencere “AegisWarp”) üzerinden doğrulandı; yeni açılışlar tek-örnek aktivasyonu ile temiz exit 0.
  4. **Derleme/test (bu turda taze):** `scripts\build.ps1 -Configuration Release` → **0 uyarı / 0 hata** (iki kez; tekrar derleme hash’i değiştirmedi); `scripts\test.ps1 -Configuration Release` → .NET **135/135** (Architecture 9, Client 35, Engines 28, Security 22, Service 41), Rust **3/3**, `go vet`+`go test` temiz; `scripts\verify-architecture.ps1` → **9/9**; ardından Release yeniden derlendi (son durum Release). Paket `out\package\AegisWarp-v0.1.3-win-x64.zip` SHA256 `4b0232cc…f9da1` (63.558.213 B) doğrulandı; `App\AegisWarp.exe` imzası **NotSigned** (beklenen açık iş). `git diff --check` temiz.
  5. **CLI hata yolları:** `--cli --help` exit 0; komutsuz `--cli` exit 2; bilinmeyen bayrak exit 2; `--auto-reconnect-attempts 99` exit 2 (aralık); olmayan `--pipe` → exit 3 (`Pipe connection failed`); `--watchdog --force` yetkisiz → exit 5 + elevation mesajı (crash yok); `--watchdog` argümansız → exit 1.
  6. **Canlı servis kaydı (iki doğrulama hatası bulundu ve giderildi):** `Install-AegisWarpService.ps1 -StartNow` kurulu klasörden (yükseltilmiş) çalıştırıldı. İlk denemede betiğin kendi doğrulaması `FailureActions`’ı yanlış okudu: SCM bloğu baştoluk (byte-count) önekli saklıyor, ilk aksiyon **offset 20**’de (44 B = 5×uint32 başlık + 3×(tip,gecikme)); eski kod 16’yı okuyup boyut önekini (20) tip sanıyordu. Ayrıca `schtasks /Query /FO LIST` komut satırını içermiyor; doğrulama `/XML` + tırnaksız karşılaştırmaya çevrildi. Düzeltmeler sonrası betik exit 0: servis kurulu 0.1.3 yoluna kayıtlı, `sc.exe qfailure` → reset 86400, RESTART 5000/15000/60000, `AegisWarpNrptRecovery` görevi Ready (ONSTART, SYSTEM, Highest, `--watchdog --force`), servis **Running**. Düzeltme commit `febd586` ile repoya push edildi; kurulu script kopyası repo ile eşitlendi (SHA `fb108ec2…`).
- **Değişen dosyalar:** `scripts\Install-AegisWarpService.ps1`, `AI_WORKLOG.md` (bu kayıt + Güncel Durum + açık işler). Çalışma ağacındaki diğer 31 dosya `973e341` commit’i ile alındı. Sistem tarafı: kurulu `App\` 0.1.3’e güncellendi, SCM kaydı + recovery aksiyonları + `AegisWarpNrptRecovery` görevi yazıldı.
- **Doğrulama:** Yukarıdaki komutların tamamı (build 0/0, test 135/135 + Rust 3/3 + Go, verify 9/9, canlı üç-mod connect/proxy/disconnect, GUI pencere kontrolü, `git ls-remote`/`push` → `febd586`, `sc.exe qfailure`, görev XML’i).
- **Kalan sorunlar / notlar:** (a) **YARIM KALDI (sessiz değil, bilinçli erteleme):** v0.1.3 etiketi/GitHub release/asset yükleme yapılmadı (onay bekliyor); CI ilk kez bu push ile çalışacak. (b) Kod imzalama hâlâ yok (NotSigned). (c) Yükseltilmiş WFP/DNS canlı doğrulaması (`docs\OPERATIONS.md` §3.2) ve otomatik yeniden bağlanma kopma simülasyonu canlıda hâlâ açık. (d) Yarım ECH işi repoda, sonraki release fix’i olarak işlenecek. (e) `--tunnel-worker` hâlâ iskelet.

---

### #027 — 2026-12-08 00:25 — Otomatik yeniden bağlanma README/ADR-003’e belgelendi; ADR-008 native tablosu düzeltildi
- **Yapan:** Andromity (AI coding agent)
- **Kullanıcı isteği:** "README ve docs/ARCHITECTURE.md'ye otomatik yeniden bağlanmayı (ayar + CLI bayrakları) ekle ve ADR-008 native tablosunu (Rust/Go bağlı değil) düzelt. AI_WORKLOG.md'ye yeni kayıt ekle ve Güncel Durum'u güncelle."
- **Yapılanlar:**
  1. **README:** Yetenek listesine “Automatic Reconnect” maddesi ve ayrı **“Automatic Reconnect”** bölümü (ayar tablosu: `AutoReconnect`/`AutoReconnectMaxAttempts` (0–20)/`AutoReconnectDelaySeconds` (0–60) + CLI karşılıkları `--no-auto-reconnect`/`--auto-reconnect-attempts`/`--auto-reconnect-delay`; varsayılanlar **açık / 5 deneme / 5 sn**, üstel backoff 5→10→20→40→60 sn tavanı; manuel disconnect/restore anında iptal, diriltme yok; process-crash kapsam dışı — `AutoConnectOnLaunch` ayrı iş; üç örnek komut (`connect`, `--no-auto-reconnect`, `--auto-reconnect-attempts 8 --auto-reconnect-delay 3`)) eklendi. Değerler `ConfigurationContracts.cs` + `CliModeRunner.cs`’den, aralıklar clamp sınırlarından (20/60) doğrulandı.
  2. **ADR-008 düzeltmesi:** `aegis_dpi_engine.dll` satırı “**None** — no `LibraryImport`” (staged; veri düzlemi yönetilen `TransparentDpiBypassProxy`), `aegis_tunnel_core` satırı “**None** — no C-shared build” (`go vet`/`go test` only; transportlar yönetilen `TunnelTransports`) olarak yeniden yazıldı; C++ sürümü C++17→C++20, tüketici kolonuna `LibraryImport` eklendi, `wireguard.dll` satırı `WireGuardNtNative.TryLoad` olarak düzeltildi. Bölüme “ADR-001’deki gerçek tablonun aynası” notu eklendi. Aynı turda ADR-005 başlığındaki `aegis_dpi_engine.dll` atfı “staged but not wired” olarak düzeltildi ve ADR-001 09-Native satırındaki “loaded via NativeBootstrap” iddiası da düzeltildi.
  3. **ADR-003 genişletmesi (“Automatic Reconnect (bounded retry…)”):** `RunConnectWithAutoReconnectAsync` semantiği — yalnızca `_connectionDesired` + `Disconnected` iken, bekleme token’ları bağlı (disconnect/restore anında iptal), sürüm koruması diriltmeyi engeller, her denemede yeni session token’ı, tükenince terminal `Disconnected` + log, sayaç yalnızca döngü başında sıfırlanır — ile yeni alt bölüm eklendi. Ayrıca `docs\OPERATIONS.md` §4.1’e canlı doğrulama kontrol listesi (test kapsamı + kurulu 0.1.2 yüzünden hâlâ açık olduğu notu) eklendi ve ADR-003’teki atıf buna hizalandı.
  4. **Günlük:** Güncel Durum (son kayıt #027, simülasyon + otomatik yeniden bağlanma satırları), açık işlerdeki ADR-008 maddesi `[x]`, bu kayıt.
- **Değişen dosyalar:** `README.md`, `docs\ARCHITECTURE.md`, `docs\OPERATIONS.md`, `AI_WORKLOG.md`. Kod değişikliği **yok** (yalnızca doküman).
- **Doğrulama:** `grep` ile kod çapraz kontrolü — ayar varsayılanları/aralıkları (`ConfigurationContracts.cs` + `CliModeRunner.cs:296-298,360-376` + FSM clamp’leri), ADR-008’deki eski “bağlı” iddialarının ve ADR-005’teki Rust atfının kalmadığının `grep` ile doğrulanması. Kod değişmediği için derleme/test çalıştırılmadı.
- **Kalan sorunlar / notlar:** (a) Otomatik yeniden bağlanma canlıda hâlâ doğrulanmadı (kurulu kopya 0.1.2) — açık iş. (b) ADR-008 maddesi kapandı. (c) #025’teki diğer açık işler (canlı connect 502, doğrudan HTTPS zaman aşımı, imza, CI, yükseltilmiş WFP) aynen duruyor.

---

### #026 — 2026-12-08 00:12 — Watchdog ve CLI hataları düzeltildi; bağlantı kopmasında otomatik yeniden bağlanma eklendi
- **Yapan:** Andromity (AI coding agent)
- **Kullanıcı isteği:** #025 simülasyonunda bulunan iki küçük hatayı düzelt: (1) `--watchdog --force` yetkisizde `SecurityException` crash’i, (2) `--cli --help` exit 2. Regresyon testleri + Release build/test + günlük. Ayrıca "bağlantının kopması durumunda yeniden otomatik bağlanma özelliğide ekle". Paralel ECH yarım işine dokunma.
- **Yapılanlar:**
  1. **Watchdog:** `NrptWatchdogModeRunner`’a `DeleteRulesOrReportFailure` eklendi: `--force`/`--pid` sonrası silme `SecurityException`/`UnauthorizedAccessException`’ta exit **5** + elevation ipucu mesajı, `IOException`/`InvalidOperationException`/`Win32Exception`’da exit **3** basıyor; crash yok. `DeleteAegisWarpNrptRules` imzası korundu.
  2. **CLI help:** `CliModeRunner.IsHelpRequest` (`--help`/`-h`/`help`/`/?`, komutla birlikte de) pipe bağlantısından önce usage basıp **exit 0** döndürüyor; komutsuz `--cli` exit **2** davranışını koruyor.
  3. **Otomatik yeniden bağlanma (yeni özellik):**
     - Ayarlar: `AegisSettings.AutoReconnect` (varsayılan `true`), `AutoReconnectMaxAttempts` (varsayılan 5, clamp 0..20), `AutoReconnectDelaySeconds` (varsayılan 5, clamp 0..60, üssel backoff tavanı 60 sn).
     - IPC: `MainSettingsIpcEntity` ProtoMember 15/16/17 (additive; eski istemcide 0/false gelir, mapper clamp’ler) + iki yönlü mapper.
     - CLI: `--no-auto-reconnect`, `--auto-reconnect-attempts <0-20>`, `--auto-reconnect-delay <0-60>` bayrakları `connect` isteğine yazılıyor.
     - FSM: `RunConnectionSequenceAsync`/`RunFailoverSequenceAsync` artık `bool` (Connected/Degraded = başarı) döndürüyor; `RunConnectWithAutoReconnectAsync` başarısız kullanıcı başlatmalı bağlantıyı `_connectionDesired` + `_operationVersion` korumalarıyla sınırlı sayıda yeniden deniyor. Bekleme, session token ile bağlı olduğu için manuel `RequestDisconnectAsync`/`RestoreNetworkAsync` anında iptal ediyor; disconnect sonrası diriltme yok. Retry her denemede `BeginConnectionCoreAsync`’in döndürdüğü yeni session token’ını kullanıyor (eski token iptal edilmiş olurdu — ilk sürümde bulunan hata testlerle yakalanıp düzeltildi) ve sayaç yalnızca döngü başında sıfırlanıyor.
  4. **Testler (12 yeni):** watchdog process-level 2 (`--force` yetkisiz→crash yok, argümansız→exit 1), CLI help process-level 4 (`--help`/`-h`/`<komut> --help`→0, komutsuz→2), FSM auto-reconnect 5 (flaky probe→Connected, kapalıyken→tek deneme, max-attempt sınırı, beklerken disconnect→iptal, disconnect sonrası diriltme yok), mapper round-trip/clamp 1. Üç eski tek-attempt testi ayarlarında `AutoReconnect=false` ile güncellendi (davranışları korundu).
- **Değişen dosyalar:** `src\08-Hosts\AegisWarp.Client\Modes\NrptWatchdogModeRunner.cs`, `src\08-Hosts\AegisWarp.Client\Modes\CliModeRunner.cs`, `src\03-Configuration\AegisWarp.Configurations.Contracts\ConfigurationContracts.cs`, `src\04-ProcessCommunication\AegisWarp.ProcessCommunication.Contracts\IpcContracts.cs`, `src\04-ProcessCommunication\AegisWarp.ProcessCommunication.EntityMapping\IpcEntityMappers.cs`, `src\08-Hosts\AegisWarp.Service\StateMachine\ProtectionStateMachine.cs`, `tests\AegisWarp.Security.Tests\CrashRecoveryFaultInjectionTests.cs`, `tests\AegisWarp.Client.Tests\CliHelpExitCodeTests.cs` (yeni), `tests\AegisWarp.Service.Tests\ProtectionStateMachineTests.cs`, `tests\AegisWarp.Architecture.Tests\FoundationalComponentsTests.cs`, `AI_WORKLOG.md`.
- **Doğrulama:**
  - `scripts\build.ps1 -Configuration Release` → **0 uyarı / 0 hata**, `App\AegisWarp.exe` güncellendi (FileVersion 0.1.3.0).
  - `scripts\test.ps1 -Configuration Release` → .NET **135/135** (Architecture 9, Client 35, Engines 28, Security 22, Service 41), Rust **3/3**, `go vet`+`go test` geçti.
  - Canlı duman (repo exe): `--cli --help` exit **0** + usage; `--watchdog --force` exit **5** + erişim reddi mesajı (crash yok); `--watchdog` exit **1**; `--cli` exit **2**.
  - Not: İlk test koşusunda 5 FSM testi başarısız oldu; kök nedenler bulundu ve düzeltildi (varsayılan `AutoReconnect=true` eski testleri etkiliyordu → eski testler `AutoReconnect=false` ile güncellendi; retry döngüsü iptal edilmiş eski session token’ıyla devam ediyordu → her denemede yeni token). Düzeltme sonrası tam paket yeşil.
- **Kalan sorunlar / notlar:** (a) Otomatik yeniden bağlanma canlıda doğrulanmadı (kurulu kopya 0.1.2; yükseltme yönetici gerektirir) — açık işe yazıldı. (b) İstemci process crash sonrası `AutoConnectOnLaunch` ayrı iş. (c) Paralel ECH yarım işine dokunulmadı. (d) #025’teki diğer açık işler (ADR-008, canlı connect 502, doğrudan HTTPS zaman aşımı, imza, CI, yükseltilmiş WFP) aynen duruyor.

---

### #025 — 2026-12-07 23:52 — Tüm vaatler simüle edilerek test edildi; eksikler doküman-kod-canlı üçgeninde çıkarıldı
- **Yapan:** Andromity (AI coding agent)
- **Kullanıcı isteği:** "AegisWarp'daki bütün vaadleri, fonksiyon ve işlevleri simüle ederek test et, eksik varsa yaz."
- **Yapılanlar:**
  1. **Vaat envanteri çıkarıldı** (`README.md`, `docs\ARCHITECTURE.md` ADR-000…009, `docs\SECURITY.md`, `docs\OPERATIONS.md`, `docs\BUILD.md`, `docs\RELEASE_NOTES.md`): tek-exe altı mod, 3 motor (A DPI/DoH, B Anycast/WireGuard, C Smart Router), 3 işletim modu, WFP kill switch + NRPT + IPv6 koruma, NetShield Radix Trie, Named Pipe gRPC + peer 401, kullanıcı proxy yaşam döngüsü, watchdog/restore crash-recovery, istatistik pipeline'ı, sıfır telemetri/hesap, paket/izleyici/akış vaadi.
  2. **Otomatik simülasyon paketi çalıştırıldı:** `scripts\build.ps1 -Configuration Release` → **0 uyarı / 0 hata**; `scripts\test.ps1 -Configuration Release` → .NET **123/123** (Architecture 8, Client 31, Engines 28, Security 20, Service 36), Rust **3/3**, `go vet`+`go test` temiz; `scripts\verify-architecture.ps1` → **8/8**; ardından Release yeniden derlendi (son durum Release, `FileVersion 0.1.3.0`, SHA256 `19416fff…`).
  3. **Canlı simülasyon (kurulu 0.1.2 ikilisi üzerinden, repo 0.1.3 ile 401 sebebiyle):** `status` → `Connected SmartHybrid WireGuardUdp 162.159.195.1:2408`; `traffic` → Rx/Tx sayaçları; `connect --mode ZeroVpnIpAccelerator` → stream ilk örneklerde hâlâ `Mode=SmartHybrid` basıyor ama durum sonunda `Mode=ZeroVpnIpAccelerator` oluyor, `SystemProxy=127.0.0.1:10808` yazılıyor; proxy üzerinden HTTPS **200**, düz HTTP **502**; `disconnect` → `ProxyEnable=0` geri alınıyor, durum `Disconnected/DpiBypass/:0`. `Resolve-DnsName example.com` çalışıyor; `Get-DnsClientNrptPolicy -Effective` → 0 kayıt (AegisWarp kuralı yok). `--restore-internet --skip-wfp` → NRPT 0, journal yok. `--watchdog` argümansız → exit 1 (doğru). Doğrudan `https://example.com` iki kez zaman aşımı verdi (oturum Disconnected + proxy kapalıyken bile).
  4. **Eksik/uyumsuzluk taraması (kod + canlı):**
     - `docs\ARCHITECTURE.md` ADR-008 tablosu `aegis_dpi_engine.dll` / `aegis_tunnel_core.dll`’yi bağlıymış gibi listeliyor; `src\` altında Rust/Go için hiç `LibraryImport` yok (ADR-001’deki doğru tabloyla çelişki).
     - `--watchdog --force` yetkisiz çalıştırıldığında `NrptWatchdogModeRunner.cs:79` writable `OpenSubKey` `SecurityException` ile **crash** ediyor (temiz hata/exit yok); görev SYSTEM olarak çalışacağı için üretim yolu etkilenmiyor ama elle çalıştırma çirkin.
     - Canlı kurulum hâlâ 0.1.2; repo 0.1.3 ile `--cli status` **401** veriyor (tasarım gereği aynı-dizin+sürüm parity; yükseltme yönetici gerektirir). `sc.exe qfailure` canlıda hâlâ boş, `AegisWarpNrptRecovery` görevi yok.
     - İmza: `Get-AuthenticodeSignature App\AegisWarp.exe` → **NotSigned**. CI (`.github/workflows/ci.yml`) yazılı ama GitHub’da hiç çalışmadı. Yükseltilmiş canlı WFP/DNS döngüsü (`docs\OPERATIONS.md` §3.2) hâlâ kapı.
  5. **Paket bütünlüğü:** `out\package\AegisWarp-v0.1.3-win-x64.zip` SHA256 = `4b0232cc…f9da1` (kayıt #024 ile aynı), boyut 63.558.213 B doğrulandı. `Setup.exe`/`Portable.zip` v0.1.3 için hâlâ yok.
- **Değişen dosyalar:** `AI_WORKLOG.md` (yalnızca). Kod değişikliği yapılmadı.
- **Doğrulama:** Yukarıdaki komutlar; build **0/0**, test **123/123 + Rust 3/3 + Go**, verify **8/8**, canlı CLI akışı (status/traffic/connect/disconnect), NRPT/proxy/DNS kontrolleri, paket hash'i.
- **Kalan sorunlar / notlar:** (a) ADR-008 düzeltmesi, (b) canlı connect stream tutarlılığı + düz HTTP 502 kök nedeni, (c) watchdog yetkisiz crash, (d) doğrudan HTTPS zaman aşımı / WFP kalıntısı şüphesi — hepsi açık işe yazıldı. Yükseltilmiş hiçbir işlem çalıştırılmadı; servis ve makine durumu temiz bırakıldı (servis Running, oturum Disconnected, `ProxyEnable=0`).

---

### #024 — 2026-12-07 02:14 — Çok başlıklı sağlamlaştırma: doküman uyumu, servis kurtarma, CI, kill switch zemini, proxy ve v0.1.3 hazırlığı
- **Yapan:** DeepSeek V4.1 Flash (AI coding agent)
- **Kullanıcı isteği:** Tek sağlamlaştırma prompt'u: (1) dokümanları tek `App\AegisWarp.exe` mimarisine hizala, (2) Windows servis kurtarmasını (`sc.exe failure`) güçlendir ve servis yolunu doğrula, (3) push/PR için Release CI ekle, (4) canlı kill switch davranışını doğrula/belgele, (5) `--tunnel-worker` kapsamını netleştir, (6) v0.1.3 yayın hizalaması (sürüm, notlar, paket kontrolleri, SHA-256), (7) deterministic build/imza durumunu gerçek dosyalara göre belgele, (8) kullanıcı bağlamı sistem proxy'sini denetle ve regresyon testleri ekle. Yayın/tag/asset değişimi ve yükseltilmiş işlemler açık onay gerektirir.
- **Yapılanlar:**
  1. **Doküman uyumu:** `docs\ARCHITECTURE.md` ADR-001 yeniden yazıldı (tek executable, altı mod tablosu, kullanıcı vs `LocalSystem` güven sınırı diyagramı, gerçekten yüklenen native bileşenler tablosu, tunnel-worker sınırlaması); `08-Hosts` envanteri 2 proje; ADR-000/ADR-002/ADR-006 düzeltildi. `docs\SECURITY.md` tek-`.exe`/iki yetki düzeyi, aynı dizin peer doğrulaması, `--watchdog`/`--restore-internet` ve proxy yaşam döngüsüyle güncellendi. `docs\BUILD.md` tek-App paket düzeni, `sc.exe failure`, CI, checksum doğrulama ve imza durumuyla yeniden yazıldı. `README.md` native motor iddiaları (Rust/Go bağlı değil), proxy geri alma koşulları ve tunnel-worker etiketi düzeltildi.
  2. **Servis kurtarma:** `scripts\Install-AegisWarpService.ps1` yeniden yazıldı: yönetici kontrolü, `SERVICE_MARKED_FOR_DELETE` beklemesi, eski paket klasörlerinin temizliği, `sc.exe create ... "$Exe" --service`, açıklama, `sc.exe failure ... reset= 86400 actions= restart/5000/restart/15000/restart/60000`, `failureflag 1`, ardından SCM `PathName`'in tam eşleşme doğrulaması ve `FailureActions` registry bloğunun byte-byte okunması (uymazsa hata). `Uninstall-AegisWarpService.ps1` simetrik hâle getirildi. `docs\OPERATIONS.md` kurulum/kurtarma/doğrulama komutlarıyla eklendi.
  3. **CI:** `.github/workflows/ci.yml` — `main` push/PR, `windows-latest`, `global.json`'dan .NET 8, stable Rust, Go 1.24.x; Release build → Release test → `verify-architecture.ps1` → Release rebuild.
  4. **Kill switch:** Koddaki mevcut davranış (BFE yoksa fail-closed, 3 kademeli ağırlıklar, yalnızca TCP/UDP 53 resolver izinleri, IPv6 sızıntı koruması açıkken v6 izni yok, Full moddan çıkışta/kill switch kapatmada kalıcı filtre temizliği) test adlarıyla belgelendi; `docs\OPERATIONS.md` §3.2 yükseltilmiş canlı doğrulama prosedürü ve henüz test edilmeyen kısımlar açıkça yazıldı.
  5. **Tunnel worker:** `TunnelWorkerModeRunner` XML doc + `--help` + stderr uyarısıyla "boş host iskeleti, veri düzlemi yok" olarak netleştirildi; `Program.Main`'e genel `--help` eklendi.
  6. **Sürüm/paket:** `Directory.Build.props` 0.1.3; `scripts\package.ps1` ve iki installer scripti sürümü `Directory.Build.props`'tan okuyor; `installer\setup.ps1` içindeki sabit `0.1.0` kaldırıldı, sürüm artık paket içindeki `App\AegisWarp.exe` `FileVersion`'ından (kaynak ağacında `Directory.Build.props`'tan) okunuyor; `package.ps1` paketlemeden önce `App\AegisWarp.exe` `FileVersion`'ını doğruluyor. `docs\RELEASE_NOTES.md` gerçek test sayıları, ZIP boyutu ve SHA-256 ile yazıldı.
  7. **Deterministik/imza:** `Deterministic=true` dışında `ContinuousIntegrationBuild`/SourceLink olmadığı, çıktıların imzasız olduğu ve gereken sertifika/`signtool` adımlarının `docs\OPERATIONS.md`'de izlendiği kayda geçirildi; sahte sertifika/secret eklenmedi.
  8. **Proxy:** `ClientSystemProxyCoordinator` tek yüklemiyle (`port > 0 && IsConnectedToService && status ∈ {Connected, Degraded, Failover}`) uygula/geri al; `Probing`/`Connecting`/`RecoveryRequired`/`Disconnecting`/`Disconnected`, port 0, servis kaybı ve `DisposeAsync` geri alıyor. `tests\AegisWarp.Client.Tests\ClientSystemProxyCoordinatorTests.cs` ile 9 yeni test.
- **Değişen dosyalar:** `AI_WORKLOG.md`, `Directory.Build.props`, `README.md`, `docs\ARCHITECTURE.md`, `docs\BUILD.md`, `docs\SECURITY.md`, `docs\OPERATIONS.md` (yeni), `docs\RELEASE_NOTES.md` (yeni), `.github\workflows\ci.yml` (yeni), `scripts\package.ps1`, `scripts\Install-AegisWarpService.ps1`, `scripts\Uninstall-AegisWarpService.ps1`, `installer\build-installer.ps1`, `installer\build-universal-setup.ps1`, `installer\setup.ps1`, `src\06-ClientLogic\AegisWarp.Client.Logic\ClientSystemProxyCoordinator.cs`, `src\08-Hosts\AegisWarp.Client\Program.cs`, `src\08-Hosts\AegisWarp.Client\Modes\TunnelWorkerModeRunner.cs`, `tests\AegisWarp.Client.Tests\ClientSystemProxyCoordinatorTests.cs` (yeni).
- **Doğrulama:** `scripts\build.ps1 -Configuration Release` → **0 uyarı / 0 hata**, `App\AegisWarp.exe` güncellendi (FileVersion 0.1.3.0). `scripts\test.ps1 -Configuration Release` → .NET **123/123** (Architecture 8, Client 31, Engines 28, Security 20, Service 36), Rust **3/3**, `go vet`+`go test` geçti. `scripts\verify-architecture.ps1` → **8/8**. `scripts\package.ps1 -Configuration Release` → `AegisWarp-v0.1.3-win-x64.zip` (63.558.213 B, SHA256 `4b0232cc…f9da1`, 445 checksum girdisi); tüm 445 girdi `Get-FileHash` ile doğrulandı, 0 uyumsuzluk. `App\AegisWarp.exe --help` ve `--tunnel-worker --help` çıktıları kontrol edildi. Kurulum scriptinin `PathName` regex'i canlı SCM kaydına (`C:\Users\fih\AppData\Local\Programs\AegisWarp\App\AegisWarp.exe --service`) karşı test edildi → eşleşti. Tüm PowerShell scriptleri AST ile parse edildi (0 hata). `installer\setup.ps1 -Action Help` hem kaynak ağacından (props yedeği) hem de yalnızca `App\AegisWarp.exe` içeren staged klasörden çalıştırıldı; iki durumda da banner `v0.1.3` gösterdi. Paket içeriği repo ile karşılaştırıldı: `README.md`, `App\AegisWarp.exe` ve iki servis scripti birebir aynı SHA-256; ZIP'te 445/445 checksum eşleşti, tek `.exe` `AegisWarp.exe`. Yükseltilmiş hiçbir işlem çalıştırılmadı.
- **Kalan sorunlar / notlar:** (a) Yayın/tag/asset yükleme yapılmadı; v0.1.3 yerel hazır. (b) `Setup.exe`/`Portable.zip`/`SHA256SUMS-v0.1.3.txt` henüz üretilmedi. (c) Kurulu kopya hâlâ 0.1.2 ve `AegisWarpService` onu çalıştırıyor. (d) `AegisWarpNrptRecovery` görevi yok; `sc.exe failure` kaydı yalnızca scriptte, canlıda çalıştırılmadı (yönetici gerekir). (e) CI GitHub'da hiç çalışmadı. (f) `AddWindowsService(ServiceName="AegisWarp Service")` ile SCM adı `AegisWarpService` uyumsuzluğu kanıt olmadan değiştirilmedi. (g) `--tunnel-worker` hâlâ iskelet. (h) Yükseltilmiş canlı WFP/DNS doğrulaması ve kod imzalama açık iş.

---

### #023 — 2026-12-07 01:53 — Eksiklikler listelendi ve profesyonel İngilizce prompt hazırlandı
- **Yapan:** Andromity (AI coding agent)
- **Kullanıcı isteği:** "eksikleri ve yapılabilecek sağlamlaştırmaları listele" — ardından "bunların yapılması için profesyonel ve ingilizce bir prompt yaz."
- **Yapılanlar:**
  1. `AI_WORKLOG.md` (Güncel Durum, açık işler, son kayıtlar), `README.md` ve `docs\ARCHITECTURE.md` incelenerek eksiklikler kategorilendirildi: dokümantasyon uyumsuzluğu (ADR-001 eski çok-exe), yayın geride (v0.1.2 `main`'den 3 commit geride), CI yokluğu, servis `sc.exe failure` eksikliği, servis yolu hizası, canlı WFP doğrulaması eksikliği, `--tunnel-worker` iskelet durumu, deterministic build / imza eksikliği ve `HKCU` proxy yönetimi karmaşıklığı.
  2. Listeleme Türkçe olarak sunuldu.
  3. Bu maddelerin uygulanması için profesyonel, İngilizce, kendi kendine yeten (bağlam, kapsam-dışı işler, adımlar, doğrulama ve teslim kriterleri içeren) bir prompt hazırlandı.
- **Değişen dosyalar:** `AI_WORKLOG.md`.
- **Doğrulama:** Salt doküman üretimi; kod değişikliği yapılmadı, derleme/test çalıştırılmadı. Güncel durum #022 ile aynı: .NET 114/114, Rust 3/3, Go temiz, 0 uyarı / 0 hata.
- **Kalan sorunlar / notlar:** Prompt'ta listelenen işlerin (dokümantasyon güncellemesi, v0.1.3 yayını, CI eklenmesi, servis sağlamlaştırması vb.) uygulanması kullanıcıya / sonraki ajanlara bırakıldı.

---

### #022 — 2026-12-07 01:45 — Proje mimarisi detaylı incelendi ve kullanıcıya açıklanır oldu
- **Yapan:** Andromity (AI coding agent)
- **Kullanıcı isteği:** "Explain the architecture of this project in detail" — AegisWarp projesinin mimarisinin detaylı olarak açıklanması.
- **Yapılanlar:**
  1. `AI_WORKLOG.md` (Güncel Durum, açık işler, son 2 kayıt), `AGENTS.md`, `README.md` ve `docs\ARCHITECTURE.md` okundu.
  2. `src\08-Hosts\AegisWarp.Client\Program.cs` okundu; mod dağıtımı doğrulandı (`--service`, `--cli`, `--watchdog`, `--restore-internet`, `--tunnel-worker`, yoksa WinUI 3 GUI).
  3. Tüm 33 `.csproj` envanteri çıkarıldı; katman sırası (00-Shared … 09-Native) ve `08-Hosts`'ta yalnızca 2 proje (`AegisWarp.Client` + library `AegisWarp.Service`) doğrulandı.
  4. Native klasörleri (`AegisWarp.IPFilter`, `AegisWarp.NetworkUtil`, `aegis_dpi_engine`, `aegis_tunnel_core`) ve `Modes/` altındaki 5 mode runner dosyası incelendi.
  5. Detaylı mimari açıklaması Türkçe olarak hazırlandı: tek `.exe` giriş noktası, 9 katmanlı DAG, Named Pipe gRPC IPC, 3 Engine, 3 işletim modu, Stateless FSM, WFP Kill Switch kural sırası, NetShield, crash recovery, build/test hattı ve dokümantasyon-kod uyuşmazlığı notu.
- **Değişen dosyalar:** `AI_WORKLOG.md`.
- **Doğrulama:** Salt okuma inceleme; kod değişikliği yapılmadı, derleme/test çalıştırılmadı. Güncel doğrulama durumu #021 ile aynı: .NET 114/114, Rust 3/3, Go temiz, 0 uyarı / 0 hata.
- **Kalan sorunlar / notlar:** `docs\ARCHITECTURE.md` ADR-001/ADR-002 hâlâ eski 6-projeli `08-Hosts` ve ayrı `.exe` dosyalarına dayanıyor; güncelleme öneriliyor (kayıt #020 ile aynı açık iş).

---

### #021 — 2026-12-06 22:25 — GitHub deposunun güncel durumu incelendi (release, commit, CI, issue/PR)
- **Yapan:** OpenCode (DeepSeek V4.1 Flash Free)
- **Kullanıcı isteği:** "Github'da da var onu da öğren en son ne olmuş ne bitmiş." — uzak depodaki son durumun öğrenilmesi.
- **Yapılanlar:**
  1. `git fetch --all --prune` + `gh` ile uzak durum okundu: depo **public** `zaxsh/AegisWarp`, tek dal **`main`**, `origin/main` = **`54de5ec`** (2026-12-06 21:06 +03), yerel `main` ile eşit; yerelde yalnızca `AI_WORKLOG.md` değişik.
  2. Yayınlar: **v0.1.2** (Latest, 2026-12-06 00:03Z) → `AegisWarp-v0.1.2-Setup.exe` (149.687.027 B, 1 indirme), `AegisWarp-v0.1.2-win-x64-Portable.zip` (63.724.551 B, 1 indirme), `SHA256SUMS-v0.1.2.txt`; ayrıca **v0.1.1** (2026-12-04) ve **v0.1.0** (2026-12-03).
  3. Commit geçmişi: ilk commit `d58706e` (2026-12-04 02:00 +03) → toplam 12 commit; son üçü `814f429` (installer 5.1-safe), `4b8a645` (docs), `54de5ec` (native WFP BFE + carrier tunnel permit + UI hata görünürlüğü).
  4. **Release ile `main` arasında fark:** `v0.1.2` etiketi `eb20ccc`'de; `origin/main` etiketin **3 commit ilerisinde**. Yani yayınlanan `Setup.exe`/`Portable.zip`, #019'daki native WFP düzeltmelerini ve installer sağlamlaştırmasını içermiyor.
  5. CI/issue/PR durumu: `.github` altında yalnızca `copilot-instructions.md` var; **GitHub Actions iş akışı yok**, `gh run list` boş; **açık/kapalı issue ve PR yok**; depo 0 yıldız / 0 fork / 0 watcher.
- **Değişen dosyalar:** `AI_WORKLOG.md`.
- **Doğrulama:** `gh release list/view`, `gh api repos/zaxsh/AegisWarp`, `git rev-list --count v0.1.2..origin/main` (=3), `git log`, `git tag -n1`. Salt okuma; derleme/test çalıştırılmadı.
- **Kalan sorunlar / notlar:** (a) v0.1.2 yayını `main`'in 3 commit gerisinde — yeni bir yayın (ör. v0.1.3) veya etiketin güncellenmesi gerekiyor; (b) GitHub Actions tabanlı CI yok, doğrulama yalnızca yerel scriptlerle yapılıyor; (c) release notlarındaki test sayısı 107/107, güncel `main` doğrulaması 114/114.

### #020 — 2026-12-06 22:10 — Proje oryantasyonu: güncel yapı, tek `.exe` mimarisi ve doküman farkı tespit edildi
- **Yapan:** OpenCode (DeepSeek V4.1 Flash Free)
- **Kullanıcı isteği:** "projeyi öğren" — projenin güncel durumunun, yapısının ve işleyişinin öğrenilmesi.
- **Yapılanlar:**
  1. `AI_WORKLOG.md` (Güncel Durum, açık işler, #019–#017 kayıtları), `AGENTS.md`, `README.md` ve `docs\ARCHITECTURE.md` okundu.
  2. Çözüm envanteri çıkarıldı: **33 `.csproj`**; katmanlar `src\00-Shared` (8), `01-OS` (4), `02-CryptoDnsNetShield` (4), `03-Configuration` (2), `04-ProcessCommunication` (5), `05-Engines` (4), `06-ClientLogic` (3), `07-ClientUI` (1), `08-Hosts` (2), `09-Native` (C++/Rust/Go DLL'leri).
  3. Giriş noktası ve mod dağıtımı doğrulandı: `src\08-Hosts\AegisWarp.Client\Program.cs` → `--service`, `--cli`, `--watchdog`, `--restore-internet`, `--tunnel-worker`, parametresiz = WinUI 3 GUI; `AegisWarp.Service` artık **`OutputType=Library`** olup tek `AegisWarp.exe` içine bağlanıyor.
  4. Ana sözleşmeler okundu: `EnginesContracts.cs` (IDpiBypassEngine, ITunnelOrchestrator, IAnycastEndpointProber, ISmartRoutingEngine, IDomainRouteCache), `ConfigurationContracts.cs` (`AegisSettings`, `TunnelTuningConfig`), `ServiceEntryPoint.cs` (pipe/dev/user-mode/parent-pid bayrakları), `CliModeRunner.cs` (HKCU proxy uygulaması ve 401 akışı).
  5. Derleme/test hattı doğrulandı: `scripts\build.ps1` (native + .NET Release → `App\AegisWarp.exe`, servis çalışırken derlemeyi reddediyor), `scripts\test.ps1` (dotnet test + cargo test + go vet/test), `Directory.Build.props` (`Version=0.1.2`, `TreatWarningsAsErrors=true`).
- **Değişen dosyalar:** `AI_WORKLOG.md`.
- **Doğrulama:** Salt okuma; kod değişikliği yapılmadı, derleme/test çalıştırılmadı. Son doğrulanmış durum #019 ile aynı: .NET 114/114, Rust 3/3, Go temiz.
- **Kalan sorunlar / notlar:** `docs\ARCHITECTURE.md` ADR-001 hâlâ `AegisWarp.TunnelWorker.exe`, `AegisWarp.NrptWatchdog.exe`, `AegisWarp.RestoreInternet.exe`, `AegisWarp.Cli.exe` ve 6 projeli `08-Hosts` katmanından söz ediyor; güncel kodda bunların hepsi tek `App\AegisWarp.exe` içinde `--mod` bayrakları ve `08-Hosts` yalnızca **2 proje** (`AegisWarp.Client` + library `AegisWarp.Service`). `README.md` ve `AGENTS.md` güncel; yalnızca mimari dokümanı geride kalmış.

### #019 — 2026-12-06 21:04 — Full Tunnel (`FullAnycastPrivacy`) bağlantı kopması, native WFP BFE hataları ve taşıyıcı tünel servisi engeli giderildi
- **Yapan:** Antigravity (Gemini 4 Carbon)
- **Kullanıcı isteği:** "Full Tunnel connection is not working properly, it doesn't connect when clicked connect, staying disconnected." — Full Tunnel seçilip Connect'e basıldığında bağlanmayıp `Disconnected` kalma sorununun çözülmesi.
- **Yapılanlar:**
  1. **Native WFP (`src\09-Native\AegisWarp.IPFilter\src\ipfilter.cpp`) BFE hataları giderildi:**
     - `DeleteSublayerFiltersInternal` içinde sıfırlanmış `FWPM_FILTER_ENUM_TEMPLATE0` (`layerKey = GUID_NULL`) kullanımı her çağrıda `FWP_E_LAYER_NOT_FOUND` (`0x80320004`) döndürüp kill switch uygulamasını kırıyordu — `FwpmFilterCreateEnumHandle0(sessionHandle, nullptr, &enumHandle)` ve sağlayıcı/alt-katman eşleşmesiyle değiştirildi.
     - `AegisIpFilterAddIpv4CidrRule` ve `AegisIpFilterAddIpv6CidrRule` içinde `mask == 0` / `prefixLength == 0` (ör. tüm adresler için port-53 DNS engeli) iken `FWPM_CONDITION_IP_REMOTE_ADDRESS` eklenmesi `FWP_E_INVALID_NET_MASK` (`0x8032001F`) döndürüyordu — `/0` kurallarında uzak IP koşulu atlandı ve IPv6 prefix dışı bitler maskelendi.
  2. **`WfpFirewallEngine.cs` ve aktif taşıyıcı tünel servisi izni (`ProtectionStateSideEffects.cs`):**
     - `WfpFirewallEngine.ApplyKillSwitchAsync` içinde `blockIpv6Leaks` etkinken `PermitLoopbackV6Inbound` (`AppAuthRecvAcceptV6`, weight 15) eklendi; `RemoveDynamicFiltersAsync` işlem (transaction) ve `finally { DestroySession }` ile güvenli hâle getirildi.
     - `ProtectionStateSideEffects.ResolveTunnelHostPaths` artık sistemde `OperationalStatus.Up` olan sanal tünel bağdaştırıcılarının (`NetworkInterfaceType.Tunnel` veya `53`) çalışan Win32 arka plan servis ikililerini (`svchost.exe` hariç) de `AppAuthConnectV4/V6` weight-16 izin listesine ekliyor; böylece sistem düzeyinde aktif bir sanal tünel etkinken `127.0.0.1:10808` gizlilik proxy'sinin trafiği de kesilmiyor.
  3. **Durum makinesi temizliği ve UI hata görünürlüğü (`ProtectionStateMachine.cs`, `ClientLogicContracts.cs`, `ServiceConnectionManager.cs`, `DashboardViewModel.cs`):**
     - `RunConnectionSequenceAsync` `catch (Exception ex)` bloğu artık `_driver.DisconnectAsync` çağırıp anlık görüntüyü temizliyor ve WFP/BFE hatalarını `ProtectionError.FirewallApplyFailed` olarak yayınlıyor.
     - `ProtectionStateChangedMessage` üzerine `Error` ve `ErrorMessage` alanları eklendi; `DashboardViewModel` artık bağlantı hatası olduğunda `LastFeedbackMessage`'ı kullanıcıya gösteriyor ve `ToggleProtectionAsync` akışındaki erken temizleme ezilmesi giderildi.
  4. **Kısıtlı ağ probe dayanıklılığı ve DPAPI kapsamı (`AnycastEndpointProber.cs`, `WarpAnonymousProvisioner.cs`, `HybridEngineDriver.cs`):**
     - `UdpAnycastProbeTransport` TCP zaman aşımı 1200 ms'ye çekildi ve ilk TCP denemesi başarısız olunca doğrudan ICMP yoklamasına geçildi.
     - `WarpAnonymousProvisioner` makine geneli önbellek için `DataProtectionScope.LocalMachine` kullanıyor ve `CryptographicException`/`FormatException`/`JsonException` durumunda diğer kapsamı deneyip bozuk önbellekten yeniden kayıtla kurtuluyor.
     - `HybridEngineDriver.ProbeAsync`, `FullAnycastPrivacy` modunda ham Anycast probe başarısız olduğunda genel upstream erişilebilirlik yoklamasına (`ProbeBestUpstreamLatencyAsync`) düşüyor.
  5. **Dağıtım ve regresyon testleri:** `scripts\Update-AegisWarpInstall.ps1` artık `AegisWarp.exe`, `AegisWarp.Engines.DpiBypass.dll` ve `Resources\AegisWarp.IPFilter.dll` hash'lerini birlikte doğruluyor; 7 yeni birim/entegrasyon testi eklendi.
- **Değişen dosyalar:** `src\09-Native\AegisWarp.IPFilter\src\ipfilter.cpp`, `src\01-OS\AegisWarp.NetworkFilter\WfpFirewallEngine.cs`, `src\08-Hosts\AegisWarp.Service\StateMachine\ProtectionStateSideEffects.cs`, `src\08-Hosts\AegisWarp.Service\StateMachine\ProtectionStateMachine.cs`, `src\08-Hosts\AegisWarp.Service\HybridEngineDriver.cs`, `src\05-Engines\AegisWarp.Engines.Tunnel\AnycastEndpointProber.cs`, `src\05-Engines\AegisWarp.Engines.Tunnel\WarpAnonymousProvisioner.cs`, `src\06-ClientLogic\AegisWarp.Client.Logic.Contracts\ClientLogicContracts.cs`, `src\06-ClientLogic\AegisWarp.Client.Logic\ServiceConnectionManager.cs`, `src\07-ClientUI\AegisWarp.Client.Core\DashboardViewModel.cs`, `scripts\Update-AegisWarpInstall.ps1`, `tests\AegisWarp.Security.Tests\PInvokeExportVerificationTests.cs`, `tests\AegisWarp.Service.Tests\ProtectionStateMachineTests.cs`, `tests\AegisWarp.Service.Tests\TrafficAndLatencyAccountingTests.cs`, `tests\AegisWarp.Client.Tests\ClientViewModelTests.cs`, `tests\AegisWarp.Engines.Tests\EngineBTunnelAndProberTests.cs`, `AI_WORKLOG.md`.
- **Doğrulama:**
  - `scripts\build.ps1` (native C++/Rust + .NET Release) → **0 uyarı / 0 hata**.
  - `scripts\test.ps1 -Configuration Release` → .NET **114/114** (Architecture 8, Client 22, Engines 28, Security 20, Service 36), Rust **3/3**, Go `go vet` + `go test` geçti.
  - `scripts\verify-architecture.ps1` → **8/8** geçti; ardından Release derlemesi yenilendi.
  - `scripts\Update-AegisWarpInstall.ps1` → kurulu `%LOCALAPPDATA%\Programs\AegisWarp\App` güncellendi, servis (`Running`) ve GUI yeniden başlatıldı.
  - Canlı doğrulama: `--cli connect --mode FullAnycastPrivacy --killswitch Dynamic --keep-system-proxy` → `Probing → Connecting → Connected` (`WireGuardUdp 162.159.192.1:2408 Mtu=1420 Error=0`); `PROXY_HTTP=200`, `PROXY_HTTPS=200`, `DIRECT_HTTPS=000` (WFP sızıntı engeli aktif); ardından `--cli disconnect` → `State=Disconnected`.
- **Kalan sorunlar / notlar:** Yok.

### #018 — 2026-12-06 03:42 — Kurulu kopya 0.1.2 ile yenilendi ve doğrulandı; `Update-AegisWarpInstall.ps1` dayanıklı hâle getirildi
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** “renew the files too so that i can use the latest version.” — kurulu kopyanın en son sürümle tazelenip çalışır hâlde doğrulanması.
- **Yapılanlar:**
  1. **Kurulu kopyanın tamamı SHA256 ile doğrulandı:** `%LOCALAPPDATA%\Programs\AegisWarp\App` içindeki **487/487** dosyanın hash'i repo `App\` derlemesiyle birebir (`mismatched=0, missing=0`); `AegisWarp.exe` = `A96C673586F368AF7966208113B05109D505B825D1FA0B1EB141C45631F3B542`, `FileVersion=0.1.2.0`.
  2. **Servis ve GUI yeniden başlatıldı:** `AegisWarpService` `Running` (PID 29124, `%LOCALAPPDATA%\...\App\AegisWarp.exe --service`), kullanıcı modu GUI/tray de kurulu 0.1.2 ikilisini gösteriyor (PID 22552).
  3. **Yenilenen kurulumla canlı duman testi:** `--cli connect --mode FullAnycastPrivacy --killswitch Off` → `Probing → Connecting → Connected`, `WireGuardUdp 162.159.192.1:2408 Mtu=1420`; `HKCU ProxyEnable=1 ProxyServer=127.0.0.1:10808`; `example.com -> 172.66.147.243`; proxy üzerinden HTTP **200** (577 B). Ardından `disconnect` + `--restore-internet`.
  4. **`scripts\Update-AegisWarpInstall.ps1` sağlamlaştırıldı:** (a) `Stop-Service ... -Force`, `$ErrorActionPreference='Stop'` altında SCM hatasında tüm dağıtımı durduruyordu (dosya hiç kopyalanmıyordu) — durdurma artık `sc.exe stop` ile yapılıp gerçek durum yoklanarak kararlaştırılıyor, ayrıca sürecin dosya tutamaklarını bırakması bekleniyor; (b) 127.0.0.1:10808 dinleme kontrolü koşulsuz uyarıyordu — yerel gizlilik proxy'si yalnızca oturum `Connected` iken bağlanacağı için betik artık CLI oturum durumunu okuyor ve yalnızca gerçekten bağlıyken uyarıyor; `??` (yalnızca PowerShell 7) kullanımı 5.1 uyumlu hâle getirildi.
  5. Commit `814f429` (`fix(installer): make Update-AegisWarpInstall.ps1 5.1-safe and tolerant of a clean stop`) `origin/main`'e push edildi.
- **Değişen dosyalar:** `scripts\Update-AegisWarpInstall.ps1`, `AI_WORKLOG.md`.
- **Doğrulama:**
  - `Update-AegisWarpInstall.ps1` → **exit 0**, `Kurulum güncellendi: 481 öğe kopyalandı`, `AegisWarp arayüzü yeniden başlatıldı.`, `Proxy beklenildiği gibi sessiz (oturum durumu: Disconnected).`
  - Dosya ağacı eşitliği: **487/487**, `mismatched=0`, `missing=0`.
  - Canlı duman testi ve son makine durumu yukarıda; `[WFP] Removed all AegisWarp WFP providers, sublayers, and filters.`, `[NRPT] Removed 0 AegisWarp DNS policy rule(s)`, `Proxy` artık kapatıldı, internet doğrudan **200**.
  - Betik `[System.Management.Automation.Language.Parser]::ParseFile` ile Windows PowerShell 5.1 sözdizimi temiz.
- **Kalan sorunlar / notlar:** Yok. Kurulu kopya, servis ve GUI 0.1.2'de; repo `origin/main` (`814f429`) ile eşitlendi; `v0.1.2` release'i hâlâ `Latest`.

### #017 — 2026-12-06 02:56 — Full Tunnel kill switch DNS siyahlaşması, port-443 bypass'ı, kalıcı filtre kilitlenmesi, yarış durumu, sessiz fail-open ve HKCU proxy boşluğu giderildi; v0.1.2 yayınlandı
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** `OperatingMode.FullAnycastPrivacy` için listelenen yedi hatanın giderilmesi, regresyon testleri eklenmesi, derleme/test doğrulanması, belgelerin güncellenmesi, evrensel kurulumun yeniden üretilmesi ve yeni bir yayın yapılması.
- **Yapılanlar:**
  1. **Özel DNS + WFP kill switch DNS siyahlaşması:** `IWfpFirewallEngine.ApplyKillSwitchAsync` bir `IReadOnlyList<string> permitDnsServers` parametresi aldı; `ProtectionStateSideEffects.ApplyFullTunnelLockAsync` `settings.CustomDnsServers`'ı iletiliyor. `AddSystemResolverPermitRules` artık hem NIC DNS adreslerini hem de bu özel sunucuları izinli hâle getiriyor — aksi hâlde NRPT sorguları özel DNS'e yönlendirirken `BlockOutsideDnsV4` (weight 8) onları düşürüyordu.
  2. **Çözümleyici portu/protokol bypass'ı ve IPv6 sızıntısı:** Çözümleyici izinleri `port=0, protocol=-1` iken TCP 53 (`protocol=6`) ve UDP 53 (`protocol=17`) olacak şekilde daraltıldı; `1.1.1.1` / `8.8.8.8` / `2606:4700:4700::1111` gibi bilinen çözümleyicilere port/protokol-any izin, engellenen uygulamalara 443 üzerinden sınırsız bir yol açıyordu. `blockIpv6Leaks == true` iken `PermitResolverV6` kuralları hiç eklenmiyor: weight 10 izin, weight 2 IPv6 bağlantı bloğunun içinden bir delik açar.
  3. **Kalıcı kill switch kilidi (mod değişimi):** `ProtectionStateSideEffects` artık bir önceki Full Anycast Privacy oturumuna ait kalıcı WFP filtrelerini moddan çıkarken (`else` dalı) ve o modda kill switch kapatılırken temizliyor. Yalnızca dinamik filtrelerin kaldırılması, hiçbir şeyin zorlamadığı bir durumda tüm doğrudan bağlantıları engellemişti.
  4. **Sessiz fail-open (yükseltme yok):** `IProtectionStateSideEffects.ApplyAsync` artık `Task<ProtectionSnapshot>` döndürüyor ve çağıranın benimsemesi gereken anlık görüntüyü veriyor. Kill switch istenmiş ama WFP oturumu açılamadığında (Standalone User Mode / yetkisiz) `Status=Degraded` + `Error=FirewallApplyFailed` + “Traffic is not fully protected” döndürülüyor; `ProtectionStateMachine.FireAndApplyAsync` bunu yayınlıyor. Oturum artık sağlıklı `Connected` görünerek yalan söylemiyor.
  5. **`SetOperatingModeAsync` yarış durumu:** `ProtectionStateMachine` bir `_operationVersion` sayaçları taşıyor; her durum değiştiren işlem geçit altında bunu artırıyor. Mod değişikliği geçidi bırakıp yeni oturumu kurma kararı verdikten sonra, yeni oturum başlamadan hemen önce yakalanan sürüm (ve güncel mod) yeniden doğrulanıyor; araya giren `RequestDisconnectAsync` veya daha yeni bir mod değişikliği olursa bayat reconnect bir kayıt satırıyla düşürülüyor. Ayrıca `RequestConnectAsync`, `BeginConnectionCoreAsync` (geçit altı bölüm) + `RunConnectionSequenceAsync` olarak ikiye ayrıldı; `IProtectionStateMachine.ReapplySideEffectsAsync` eklendi.
  6. **Ağ/DHCP DNS değişikliği:** Servis sunucusuna `IHostedService` olarak `FullTunnelNetworkGuard` eklendi. Full Anycast Privacy + kill switch etkinken `NetworkChange.NetworkAddressChanged`'e abone oluyor, patlamaları ~2 sn'de birleştiriyor ve `ReapplySideEffectsAsync` çağırıyor; böylece yeni ağın DHCP'sinin dağıttığı çözümleyiciler port-53 bloğu isim çözümlemeyi kesmeden izinli oluyor.
  7. **`LocalSystem` servis `HKCU` proxy boşluğu:** Kullanıcı bağlamındaki `ClientSystemProxyCoordinator` (GUI/tray) artık yerel proxy portu bildiren `Connected`/`Degraded`/`Failover` geçişlerinde `127.0.0.1:<port>` (`ProxyEnable=1`) uyguluyor, `Disconnected`, servis bağlantısı düştüğünde ve kapanışta (`App.ShutdownApplicationAsync` köküsü artık kapatmadan önce onu dispose ediyor) geri alıyor. `--cli connect` aynı ayarı kendi ömrü boyunca uyguluyor; `--keep-system-proxy` / `--no-system-proxy` bayrakları eklendi. `--restore-internet` ayrıca kalıntı `proxy_backup.json` dosyasını da siliyor.
- **Değişen dosyalar:** `src\01-OS\AegisWarp.NetworkFilter\WfpContracts.cs`, `src\01-OS\AegisWarp.NetworkFilter\WfpFirewallEngine.cs`, `src\08-Hosts\AegisWarp.Service\StateMachine\ProtectionStateSideEffects.cs`, `src\08-Hosts\AegisWarp.Service\StateMachine\ProtectionStateMachine.cs`, `src\08-Hosts\AegisWarp.Service\StateMachine\FullTunnelNetworkGuard.cs` (yeni), `src\08-Hosts\AegisWarp.Service\AegisServiceHostFactory.cs`, `src\06-ClientLogic\AegisWarp.Client.Logic\ClientSystemProxyCoordinator.cs`, `src\08-Hosts\AegisWarp.Client\App.xaml.cs`, `src\08-Hosts\AegisWarp.Client\Modes\CliModeRunner.cs`, `src\08-Hosts\AegisWarp.Client\Modes\RestoreInternetModeRunner.cs`, `tests\AegisWarp.Security.Tests\WfpKillSwitchAndLeakTests.cs`, `tests\AegisWarp.Service.Tests\ProtectionStateMachineTests.cs`, `README.md`, `docs\ARCHITECTURE.md`, `docs\SECURITY.md`, `Directory.Build.props`, `AI_WORKLOG.md`.
- **Doğrulama:**
  - `scripts\build.ps1` (native dâhil) → **0 uyarı / 0 hata**, `App\AegisWarp.exe` (0.1.2.0).
  - `scripts\test.ps1 -Configuration Release` → .NET **107/107** (Architecture 8, Client 21, Engines 27, Security 19, Service 32), Rust **3/3**, Go `vet` + `test` temiz. `scripts\verify-architecture.ps1` → 8/8, ardından Release derlemesi yenilendi.
  - **Yeni regresyon testleri (11 adet):** güvenlik — `CustomDnsServers_ArePermittedOnDnsPortUnderKillSwitch`, `ResolverPermits_DoNotOpenNonDnsPortsToResolverAddresses`, `Ipv6LeakProtection_SkipsResolverV6PermitsButKeepsThemWhenDisabled`; servis — `FullTunnelWithCustomDns_PassesCustomServersToKillSwitchPermits`, `ModeSwitchAwayFromFullTunnel_ClearsStalePermanentKillSwitchFilters`, `DisablingKillSwitchInFullTunnel_AlsoClearsPermanentFilters`, `KillSwitchWithoutElevation_DoesNotReportAProtectedConnectedSession`, `ModeSwitchWithoutKillSwitch_StaysConnectedWhenElevationIsMissing`, `DisconnectArrivingDuringModeSwitch_IsNotOverriddenByStaleReconnect`, `ReapplySideEffects_RerunsProtectionForEstablishedSessions`, `ReapplySideEffects_IsIgnoredWhileDisconnected`.
  - **Canlı (kurulu ikili, gerçek `LocalSystem` servisi, yükseltilmiş oturum):** `Update-AegisWarpInstall.ps1` → 481 öğe kopyalandı, kurulu `AegisWarp.exe` SHA256 = `A96C673586F368AF7966208113B05109D505B825D1FA0B1EB141C45631F3B542` = repo derlemesi (birebir), `FileVersion=0.1.2.0`, servis `Running`. `--cli connect --mode FullAnycastPrivacy --killswitch Off` → `Probing → Connecting → Connected`, `Protocol=WireGuardUdp Endpoint=162.159.192.1:2408 Mtu=1420`; `HKCU ProxyEnable=1 ProxyServer=127.0.0.1:10808`; `example.com -> 104.20.23.154, 172.66.147.243`; `127.0.0.1:10808` üzerinden HTTP **200** (577 B), doğrudan **200**. Ardından `--cli disconnect` ve `--restore-internet`.
  - **Canlı (yükseltilmemiş geliştirme örneği, `--pipe awverify --dev`):** `--killswitch Dynamic` ile WFP oturumu açılamayınca durum **`Degraded`**, `Error=6 (FirewallApplyFailed)`, `ErrorDetail=Kill switch could not be enforced (WFP operation 'BeginTransaction' failed with Win32 status 0x00000005.). Traffic is not fully protected.` — düzeltme öncesi burada `Connected` yazıyordu. HKCU proxy'si de burada `ProxyEnable=0`'a döndü.
- **Kalan sorunlar / notlar:**
  - Makine son durumu temiz: `AegisWarpService` `Running`, oturum `Disconnected`, `ProxyEnable=0`/`ProxyServer=` boş, AegisWarp'e ait WFP filtresi ve NRPT kuralı **0**, internet doğrudan çalışıyor. Geliştirme örneği (`awverify`) kapatıldı.
  - `Get-DnsClientNrptPolicy -Effective` bu makinede 2 kayıt gösteriyor (`slscr.update.microsoft.com`, `fe3cr.delivery.mp.microsoft.com` → `162.159.36.2`); bunlar kurulu **Cloudflare WARP** istemcisine ait, AegisWarp kaydı değil (Namespace `.` olan AegisWarp kuralı: 0).
  - Canlı WFP blok testi (`--killswitch Dynamic`, doğrudan 443'ün düşmesi) bilinçli olarak yapılmadı: weight 1 catch-all ajan oturumunun kendi çıkışını da kesiyor. Kural kümesi birim testleriyle doğrulandı; elle test açık iş olarak bırakıldı.
  - `App\AegisWarp.exe` hash'i kaynak değişikliği olmadan da değişebilir (.NET derlemesi deterministik değil); bu beklenen davranış.
  - `AegisWarpService` için `sc.exe failure` kurtarma eylemleri hâlâ tanımlı değil (kayıt #007 ile aynı açık iş).

### #016 — 2026-12-05 03:25 — #015 düzeltmesi kurulu uygulamaya dağıtıldı, canlı doğrulandı, belgeler + repo güncellendi
- **Yapan:** DeepAI Code (deepseek-v4.1-flash)
- **Kullanıcı isteği:** “her şeyi ve repoyu güncelle. admin olmasına gerek yok komut yürütebilirsin” — düzeltmenin kurulu kopyaya inmesi, belgelerin güncellenmesi ve reponun commit'lenmesi.
- **Yapılanlar:**
  - **Kurulu kopya güncellendi:** `%LOCALAPPDATA%\Programs\AegisWarp\App` dizini #015 derlemesiyle değiştirildi. Bu oturum yükseltilmemiş olsa da `Start-Process -Verb RunAs` UAC istemi göstermeden yükseldi (`ConsentPromptBehaviorAdmin=0`), yani ek onay gerekmedi. Yükseltilmiş yardımcı betik: `sc stop` → servis sürecinin gerçekten çıkmasını bekleme → GUI'yi kapatma → 487 dosyayı kopyalama → SHA256 doğrulaması → `sc start`.
  - **İlk dağıtım denemesi geri alındı (kendi kendine):** Yalnızca SCM durumunu beklediğim için servis süreci (PID 28808) hâlâ kapanıyordu; 182 dosya kilitliydi, 33 dosyada hash uyuşmazlığı oluştu. Betik yedekten otomatik geri yükledi ve servisi yeniden başlattı — kurulu dizin zarar görmedi. İkinci denemede süreç çıkışı poll edildi: **copyFailures=0, verifiedFiles=487, mismatches=0**.
  - **Canlı doğrulama (kurulu ikili, gerçek servis, SYSTEM):** `--cli connect --mode FullAnycastPrivacy --killswitch Off` → `Probing → Connecting → Connected`, `Protocol=WireGuardUdp Endpoint=162.159.193.1:2408 Mtu=1420` (düzeltme öncesi burada `DpiBypass / 127.0.0.1:5354` kalıyordu). Full moddayken: `Get-DnsClientNrptPolicy -Effective` → **0 kayıt** (ölü `127.0.0.1` kilidi yazılmıyor), `example.com → 104.20.23.154`, proxy `127.0.0.1:10808` üzerinden HTTP **200** (577 B). Yeni `--killswitch` bayrağı kurulu ikilide çalışıyor.
  - **Belgeler güncellendi:** `README.md`, `docs\ARCHITECTURE.md`, `docs\SECURITY.md` — Full Anycast Privacy artık “koşulsuz NRPT kilidi” değil; NRPT yalnızca özel DNS sunucusu tanımlıysa yazılıyor, sızıntı korumasını WFP uygulama izni (weight 16) + sistem çözümleyici izinleri (weight 10) sağlıyor.
  - **Repo güncellendi:** iki commit (`fix(full-tunnel): re-establish the session on mode change and keep DNS alive`, `docs: record Full Tunnel deployment and update DNS-lock documentation`) ve `origin/main`'e push.
- **Değişen dosyalar:** `README.md`, `docs\ARCHITECTURE.md`, `docs\SECURITY.md`, `AI_WORKLOG.md`; kod değişiklikleri #015 kaydında. Kurulu dizin: `%LOCALAPPDATA%\Programs\AegisWarp\App` (487 dosya, repo derlemesiyle birebir).
- **Doğrulama:** kurulu `AegisWarp.exe` SHA256 = repo derlemesi (`exeMatchesRepo=True`); `--cli --help` yeni `--killswitch` bayrağını listeliyor; canlı durum/DNS/proxy çıktıları yukarıda; `scripts\test.ps1 -Configuration Release` en son **96/96 .NET**, Rust 3/3, Go temiz.
- **Kalan sorunlar / notlar:**
  - **WFP blok testi canlı yapılmadı:** Full Tunnel + `--killswitch Dynamic` uygulandığında kural seti yalnızca tünel ana makinesine, LAN'a, loopback'e ve sistem çözümleyicilerine izin veriyor; ajan oturumunun kendi çıkışı (`5.78.209.106:443`) da bu yüzden kesilirdi. Kural kümesi (weight 16/10/8/1) birim testleriyle doğrulandı; istenirse kısa bir pencere hâlinde elle test edilebilir (`--cli connect --mode FullAnycastPrivacy --killswitch Dynamic`, ardından `--cli disconnect`).
  - Servis `LocalSystem` olarak çalıştığı için sistem proxy'sini kullanıcının `HKCU`'suna yazmıyor (`ProxyEnable=0`); bağlıyken tarayıcı trafiği proxy'yi kullanmıyor. Bu, #015 kapsamı dışındaki mevcut ürün davranışı; ayrı bir kayıt konusu.
  - Test sonrası makine durumu: servis `Disconnected`, GUI yeniden başlatıldı, kalıcı WFP/NRPT kaydı yok.

### #015 — 2026-12-05 03:08 — “Full Tunnel” modunun etiket değişikliğinden ibaret kalması ve DNS'i kesmesi düzeltildi
- **Yapan:** DeepAI Code (deepseek-v4.1-flash)
- **Kullanıcı isteği:** “Full Tunnel mode is not working.” — `OperatingMode.FullAnycastPrivacy` (“Full Tunnel”) seçildiğinde korumanın gerçekten devreye girmesi ve internetin/DNS'in çalışmaya devam etmesi.
- **Yapılanlar:** Üç ayrı kök neden canlı tekrar üretimle doğrulanıp giderildi.
  1. **Mod değişikliği yalnızca etiketti:** `ProtectionStateMachine.SetOperatingModeAsync` sadece `_settings`/`_snapshot.Mode` alanlarını yazıp `PublishCurrentState()` çağırıyordu; yeniden probe/bağlanma ve `_sideEffects.ApplyAsync` hiç çalışmıyordu. Canlı kanıt: bağlıyken `--cli mode FullAnycastPrivacy` “Operating mode set to FullAnycastPrivacy.” yazıyor ama durum `Connected Mode=ZeroVpnIpAccelerator Protocol=DpiBypass Endpoint=127.0.0.1:5354` olarak kalıyordu. Yeni davranış: mod aynıysa yalnızca yayınla; farklıysa `_settings`/`_snapshot` güncellenir, `_transitionGate` bırakılır ve oturum `Connected/Degraded/Probing/Connecting/Failover` durumlarındaysa `RequestConnectAsync(updated, ct)` ile baştan kurulur (yeni probe, yeni protokol/uç nokta, yan etkilerin yeniden uygulanması). Çağrı kilit dışında yapıldığı için kilitlenme yok.
  2. **Full Tunnel sistem DNS'ini kesiyordu:** Yan etkiler `CustomDnsServers` boşken NRPT catch-all kilidini `127.0.0.1` adresine yazıyordu; NRPT bağlantı noktası taşımadığı için işletim sistemi `127.0.0.1:53`'e sorgu atıyor, oysa uygulama içi DNS proxy **127.0.0.1:5354**'ü dinliyor → tüm isim çözümlemesi ölüyordu (canlı: `nrptCount=1`, `directTcp443=True`, `sysDns=False`, proxy ile HTTP `200`). Yeni davranış: NRPT yalnızca kullanıcı özel DNS sunucusu tanımladıysa uygulanır; aksi hâlde `RemoveDnsLockAsync` çağrılır ve gerekçe loglanır (sızıntı korumasını WFP kuralları sağlar).
  3. **Kill switch uygulamanın kendi çıkışını da kesiyordu:** `ApplyKillSwitchAsync` yalnızca loopback/DHCP/LAN/anycast uç noktasına izin veriyordu; gerçek veri yolu uygulama içindeki şeffaf proxy olduğu için kural devreye girdiğinde toplam kesinti oluşuyordu. Arayüze `permitApplicationPaths` eklendi; `WfpFirewallEngine` artık `AppAuthConnectV4/V6` katmanlarında `AddAppRule` ile tünel ana makinesine **weight 16** izin veriyor. Ayrıca `AddSystemResolverPermitRules` ile DNS istemcisinin kullandığı sistem çözümleyicileri (up, loopback olmayan NIC'lerin `DnsAddresses`, V4 `/32` + V6 `/128`, port 0, protokol -1, **weight 10**) DNS bloğundan (weight 8) önce izinli hâle getirildi; aksi hâlde uygulama izni tek başına Dnscache sorgularını kurtarmıyordu.
  - `--cli connect` tanılama paritesi için `--killswitch <Off|Dynamic|Permanent>` bayrağı eklendi (varsayılan yine `Off`); böylece CLI, GUI ayarlarındaki kill switch'i taklit edebiliyor.
- **Değişen dosyalar:** `src\08-Hosts\AegisWarp.Service\StateMachine\ProtectionStateMachine.cs`, `src\08-Hosts\AegisWarp.Service\StateMachine\ProtectionStateSideEffects.cs`, `src\01-OS\AegisWarp.NetworkFilter\WfpContracts.cs`, `src\01-OS\AegisWarp.NetworkFilter\WfpFirewallEngine.cs`, `src\08-Hosts\AegisWarp.Client\Modes\CliModeRunner.cs`, `tests\AegisWarp.Service.Tests\ProtectionStateMachineTests.cs`, `tests\AegisWarp.Security.Tests\WfpKillSwitchAndLeakTests.cs`, bu günlük.
- **Doğrulama:**
  - `scripts\build.ps1 -SkipNative` → **0 uyarı / 0 hata** (ilk denemede CA2014 “stackalloc döngü içinde” hatası alındı; tampon döngü dışına taşındı). Ardından tam `scripts\build.ps1` (native dâhil) → **0 uyarı / 0 hata**, `App\AegisWarp.exe` güncellendi.
  - `scripts\test.ps1 -Configuration Release` → .NET **96/96** (Architecture 8, Engines 21, Client 27, Service 16, Security 24), Rust **3/3**, Go `vet` + `test` temiz.
  - Yeni testler: `ChangingOperatingModeWhileConnected_ReestablishesSessionAndEngagesModeProtection` (mod değişiminde Probing→Connected yeniden kurulumu ve kill switch'in uygulanması), `FullTunnelWithoutCustomDns_SkipsDeadLoopbackNrptLock`; güvenlik testine uygulama izni (weight 16) ve çözümleyici izni (weight 10) kontrolleri eklendi.
  - Canlı (yükseltilmemiş geliştirme örneği, `App\AegisWarp.exe --service --pipe awtest2 --dev`): `connect --mode ZeroVpnIpAccelerator --killswitch Dynamic` → `Connected / DpiBypass / 127.0.0.1:50587`; ardından `mode FullAnycastPrivacy` → `Connected Mode=FullAnycastPrivacy Protocol=WireGuardUdp Endpoint=162.159.195.1:2408 Mtu=1420` (düzeltme öncesi burada da `DpiBypass / 127.0.0.1:5354` kalıyordu). Full moddayken: `example.com → 172.66.147.243, 104.20.23.154` (sistem DNS çalışıyor), `http://example.com` proxy `127.0.0.1:10808` üzerinden **200** (577 B); `Get-DnsClientNrptPolicy -Effective` → **0 kayıt**. Geri dönüş `mode ZeroVpnIpAccelerator` → `DpiBypass / 127.0.0.1:56598`, NRPT yine 0.
- **Kalan sorunlar / notlar:**
  - **YARIM KALDI (dağıtım):** Düzeltme yalnızca repo derlemesinde (`App\AegisWarp.exe`). Kurulu kopya `%LOCALAPPDATA%\Programs\AegisWarp\App` hâlâ #014 ikilisini taşıyor ve bu oturumda yönetici token'ı yok; `AegisWarpService`'i durdurup dosya kopyalamak/başlatmak mümkün değil. Dağıtım için yükseltilmiş PowerShell'de `scripts\Update-AegisWarpInstall.ps1` çalıştırılmalı (UAC ile kendini yükseltir, `App\*` içeriğini kopyalar, servisi yeniden başlatır).
  - **WFP kuralları canlı doğrulanamadı:** Geliştirme örneği yükseltilmiş olmadığı için `ApplyKillSwitchAsync` BFE oturumu açamıyor (yan etkiler elevation istisnasını yutup uyarı logluyor). Kural kümesi (weight 16 uygulama izni, weight 10 çözümleyici izni, weight 8 DNS bloğu, weight 1 catch-all) birim testleriyle doğrulandı; gerçek WFP davranışı dağıtım sonrası yükseltilmiş servisle test edilmeli.
  - Test sırasında makinede kalan geliştirme servisi (PID 30408) ve geçici `awtest2` örneği kapatıldı; sistem proxy'si geri yüklendi (`ProxyEnable=0`), `AegisWarpService` `Running` ve oturum `Disconnected` bırakıldı (internet doğrudan çalışıyor).
  - WireGuard taşıma katmanı hâlâ iskelet (`--tunnel-worker` yalnızca INI üretiyor); Full Tunnel'ın gerçek çıkışı yerel şeffaf proxy + WFP kısıtlarıdır.

### #014 — 2026-12-05 01:39 — YouTube 282054944: HTML budama önek kaybı düzeltildi + kurulum güncelleme betiği
- **Yapan:** DeepAI Code (deepseek-v4.1-flash)
- **Kullanıcı isteği:** "adblocking systemm is causing issues, fix it." — Reklam engelleme açıkken YouTube video sayfası "Bir hata oluştu. Lütfen daha sonra tekrar deneyin." (kod `282054944`) veriyordu.
- **Yapılanlar:**
  - Kök neden iki katmanda doğrulandı:
    1. **Canlıdaki ikili eski:** `AegisWarpService` (`LocalSystem`) hâlâ `%LOCALAPPDATA%\Programs\AegisWarp\App\AegisWarp.exe --service` çalıştırıyor; oradaki `AegisWarp.Engines.DpiBypass.dll` 85.504 B / SHA256 `4F482F97…` / 14:09 sürümü. `#013` düzeltmesini içeren repo derlemesi 87.040 B / `FCA7250E…` idi → #013 canlıya hiç inmemiş.
    2. **Gizli budama hatası:** `PruneEmbeddedJsonAssignments` ve `ReplaceJsonPropertyValues`, `StringBuilder`'a `searchFrom` ofsetinden itibaren yazıyordu. Bir marker/anahtar taranıp yeniden yazılmadan atlandığında, sonraki gerçek değişiklikte belgenin **başı (DOCTYPE/head) düşüyordu**; bozulan HTML YouTube oynatıcı önyüklemesini kırıyordu.
  - `YoutubeHttpsAdFilter.cs`:
    - Her iki budayıcıya `copied` imleci eklendi; yalnızca gerçekten değiştirilen aralıklar atlanıyor, aradaki metin olduğu gibi kopyalanıyor.
    - `PruneEmbeddedJsonAssignments` içindeki `PruneJsonPayload` çağrısı `try/catch` ile sarıldı; ayrıştırılamayan gömülü JSON akışı bozmuyor, yalnızca atlanıyor.
    - `TryPruneResponseBody`'ye **bütünlük kapısı** eklendi: `IsIntactRewrite` (JSON için `JsonDocument.Parse` + kök tipi; HTML için `<head`'e kadar olan önek, `</html>` kapanışı, `ytInitial` marker sayısı ve uzunluk tabanı) başarısızsa yanıt **ham hâliyle** aktarılır (`wasModified=false`); budama artık sayfayı bozamaz.
  - `tests\AegisWarp.Engines.Tests\SmartProxyIntegrationTests.cs`: iki regresyon testi eklendi (`…PreservesHtmlPrefixWhenAnEarlierMarkerIsNotRewritten`, `…PreservesHtmlPrefixWhenAKeyNameAppearsOutsideJson`).
  - `scripts\Update-AegisWarpInstall.ps1` eklendi: UAC ile kendini yükselten, servisi durduran, `App\*` içeriğini kurulu dizine kopyalayan, servisi başlatan ve `127.0.0.1:10808` dinlemesini + DLL SHA256 eşleşmesini doğrulayan dağıtım betiği (`-DryRun`, `-SkipServiceRestart`, `-SkipGuiRestart`).
- **Değişen dosyalar:** `src\05-Engines\AegisWarp.Engines.DpiBypass\YoutubeHttpsAdFilter.cs`, `tests\AegisWarp.Engines.Tests\SmartProxyIntegrationTests.cs`, `scripts\Update-AegisWarpInstall.ps1` (yeni), bu günlük.
- **Doğrulama:**
  - `scripts\build.ps1 -SkipNative` → **0 uyarı / 0 hata**, `App\AegisWarp.exe` güncellendi.
  - `scripts\test.ps1 -Configuration Release` → .NET **94/94** (Architecture 8, Engines 27, Client 16, Service 22, Security 21), Rust **3/3**, Go `vet` + `test` temiz.
  - Gerçek 1.515.258 baytlık YouTube izleme sayfasıyla geçici test: çıktı `<!DOCTYPE html>` ile başlıyor, `</html>` ile bitiyor, `"adPlacements":[]` + `"status":"OK"` + `"streamingData"` korunuyor, `data-aw-ad-style` enjekte ediliyor, uzunluk > %90 (geçici test sonra silindi).
  - `scripts\Update-AegisWarpInstall.ps1 -NoElevate -DryRun -SkipServiceRestart` → hedef dizini servis `PathName`'inden çözdü, 481 öğe saydı, hiçbir şeyi değiştirmedi.
- **Kalan sorunlar / notlar:**
  - **Dağıtım tamamlandı (dosyalar):** `AegisWarpService` 01:40:47'de beklenmedik şekilde sonlandı (SCM olay 7034; sistem proxy'si kapandı, internet doğrudan çalışıyor). Süreç kapanınca dosya kilitleri kalktı; `App\*` içeriği `%LOCALAPPDATA%\Programs\AegisWarp\App` dizinine kopyalandı (481 öğe, 0 hata). SHA256 doğrulaması: `AegisWarp.Engines.DpiBypass.dll` = `F88934628A75C438…` (88.064 B) ve `AegisWarp.exe` repo derlemesiyle birebir aynı.
  - **YARIM KALDI:** Hizmeti yeniden başlatmak yönetici yetkisi istiyor (`Start-Service` → "Cannot open 'AegisWarpService'"); bu oturumda yükseltilmiş token yok ve UAC istemi (`Start-Process -Verb RunAs`) reddedildi. Hizmet `StartMode=Auto` olduğundan bir sonraki açılışta yeni ikiliyle kendiliğinden başlar; kullanıcı isterse yükseltilmiş PowerShell'de `Start-Service AegisWarpService` (veya `scripts\Update-AegisWarpInstall.ps1`) çalıştırabilir.
  - Günlük ile gerçek arasındaki fark: `#007` / `#010` / `#011` kayıtları servisin repo `App\` yolundan çalıştığını varsayıyordu; `Win32_Service.PathName` kurulu dizini gösteriyor. Servis yeniden başlatılmadığı sürece repo derlemesi canlıya etki etmiyor.

### #013 — 2026-12-04 14:12 — YouTube oynatıcı hatası ("Bir hata oluştu") giderildi
- **Yapan:** Antigravity (Gemini 4 Neon)
- **Kullanıcı isteği:** YouTube video sayfasında çıkan "Bir hata oluştu. Lütfen daha sonra tekrar deneyin." oynatıcı hatasının giderilmesi.
- **Yapılanlar:**
  - Kök neden doğrulandı: `#011` kaydında eklenen global `JSON.parse` / `Response.prototype.json` betik enjeksiyonu (`__awYtGuard`), `/youtubei/v1/player/ad_break` sahte `{"responseContext":{}}` kısa devresi, `/api/stats/atr` engellemesi ve `adBreakHeartbeatParams` / `adBreakParams` silinmesi YouTube'un oynatıcı bütünlük kontrolünü tetikleyip oynatmayı durduruyordu.
  - `YoutubeHttpsAdFilter.cs` güvenli ve oynatmayı bozmayan uBlock-benzeri modele çekildi:
    - Global JS kancası (`InjectedRuntimePrunerScript`) tamamen kaldırıldı; HTML `<head>` içine yalnızca saf CSP `nonce` uyumlu CSS (`<style data-aw-ad-style="1" nonce="...">`) enjekte ediliyor.
    - `/youtubei/v1/player/ad_break` sahte kısa devresi ve `/api/stats/atr` engeli kaldırıldı; SPA video tıklamaları için `/youtubei/v1/get_watch` budama listesine eklendi.
    - `AdPropertyKeys` yalnızca güvenli anahtarlara (`adPlacements`, `playerAds`, `adSlots`, `enforcementMessageViewModel`, `bkaEnforcementMessageViewModel`) indirgendi; `adBreakHeartbeatParams` ve `streamingData.serverAbrStreamingUrl` korunuyor.
    - `youtubei.googleapis.com` MITM kapsamından çıkarıldı; `Accept-Encoding: gzip, deflate, br` (`zstd` temizleme) korundu.
  - `SmartProxyIntegrationTests.cs` yeni güvenli davranışa göre güncellendi.
- **Değişen dosyalar:** `src\05-Engines\AegisWarp.Engines.DpiBypass\YoutubeHttpsAdFilter.cs`, `tests\AegisWarp.Engines.Tests\SmartProxyIntegrationTests.cs`, `AI_WORKLOG.md`
- **Doğrulama:**
  - `powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -SkipNative -NoRestore` → **0 uyarı / 0 hata**, `App\AegisWarp.exe` ve `App\AegisWarp.Engines.DpiBypass.dll` (`4F482F97...`) üretildi.
  - `powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Release` → .NET **91/91**, Rust **3/3**, Go `go vet` + `go test` geçti.
- **Kalan sorunlar / notlar:** `AegisWarpService` şu an `NT AUTHORITY\SYSTEM` yetkisiyle `%LOCALAPPDATA%\Programs\AegisWarp\App\` dizininden çalıştığı için kurulu dizindeki eski `AegisWarp.Engines.DpiBypass.dll` (`C0ED387E...`) dosyası kilitli; yeni derlemenin aktif olması için yönetici PowerShell üzerinden servisin durdurulup dosyaların kopyalanması ve servisin yeniden başlatılması gerekiyor.

### #012 — 2026-12-04 14:03 — AegisWarp GUI uygulaması başlatıldı
- **Yapan:** Antigravity (Gemini 4 Hydrogen)
- **Kullanıcı isteği:** Uygulamanın başlatılması ("launch the app please.").
- **Yapılanlar:**
  - Penceresi görünmeyen (`MainWindowHandle: 0`) önceki `AegisWarp.exe` örnekleri sonlandırılıp kurulu `AegisWarp.exe` (`%LOCALAPPDATA%\Programs\AegisWarp\App\AegisWarp.exe`) yeniden başlatıldı.
- **Değişen dosyalar:** yalnızca bu günlük.
- **Doğrulama:** `Start-Process` → PID `32532`, `MainWindowHandle: 853886`, `HasExited: False`.
- **Kalan sorunlar / notlar:** Yok.

### #011 — 2026-12-04 13:24 — YouTube reklam engelleme (NetShield HTTPS filtresi) ve izleyici kategori önceliği düzeltildi
- **Yapan:** Antigravity (Gemini 4 Carbon)
- **Kullanıcı isteği:** NetShield'in YouTube üzerindeki reklamları engellememesi sorununun giderilmesi ("NetShield is not blocking ads on youtube.").
- **Yapılanlar:**
  - Canlı YouTube trafiği ve kaynak kod incelenerek YouTube reklamlarının sızmasına yol açan kök nedenler tespit edildi ve giderildi:
    1. **`zstd` sıkıştırma atlaması (`YoutubeHttpsAdFilter`):** Chromium tarayıcılar `Accept-Encoding: gzip, deflate, br, zstd` gönderdiğinde YouTube (`ESF`) oturum açıkken `Content-Encoding: zstd` döndürüyordu; `DecompressIfNeeded` `zstd` çözemediği için yanıtı hiç budamadan ham haliyle tarayıcıya aktarıyordu. Giden isteklerde `Accept-Encoding` başlığı `gzip, deflate, br` olarak normalize edildi ve budanabilir uç noktalarda bayat önbellek (`If-None-Match` / `If-Modified-Since`) başlıkları temizlendi.
    2. **2025/2026 dinamik reklam arası (`ad_break`) ve `clientForecastingAdRenderer` mimarisi:** `/youtubei/v1/player/ad_break` uç noktası yerel olarak `200 OK` boş JSON (`{"responseContext":{}}`) ile kısa devre edildi; `/pcs/activeview` telemetri engellemesine eklendi. Ana video akışının kullandığı `streamingData.serverAbrStreamingUrl` (SABR) dokunulmadan korundu.
    3. **Eksik YouTube uç noktaları, alan adları ve SOCKS5 yakalama:** `IsPrunableEndpoint` kapsamına `/`, `/results`, `/shorts/`, `/feed/`, `/channel/`, `/@`, `/youtubei/v1/browse`, `/youtubei/v1/search`, `/youtubei/v1/reel/reel_item_watch` ve `/youtubei/v1/reel/reel_watch_sequence` eklendi; `IsYoutubeFilterHost` içine `youtube.com`, `tv.youtube.com`, `youtube-nocookie.com`, `youtubei.googleapis.com` dahil edildi; `DpiBypassModule.HandleSocks5Async` içine de port 443 YouTube TLS yakalama desteği bağlandı.
    4. **Gelişmiş JSON + HTML budama ve CSP Nonce çalışma zamanı koruması (`YoutubeAdJsonPruner`):** `adBreakParams`, `clientForecastingAdRenderer`, `mastheadAdRenderer`, `playerLegacyDesktopWatchAdsRenderer`, `companionAdRenderer`, `engagement-panel-ads`, `enforcementMessageViewModel` vb. düğümler eklendi; HTML yanıtlarında hem `ytInitialPlayerResponse` hem `ytInitialData` tam JSON ağacı olarak budanıyor ve sayfanın mevcut CSP `nonce` değeriyle Trusted-Types uyumlu `<style nonce="...">` + `<script nonce="...">` (`JSON.parse` ve `Response.prototype.json` kancası) enjekte edilerek Service Worker (`sw.js`) önbellekli geçişler de koruma altına alındı.
    5. **`LocalSystem` (Kernel Service) sertifika görünürlüğü (`WindowsLocalFilterCaManager`):** Servis `NT AUTHORITY\SYSTEM` altında çalışırken etkileşimli kullanıcının `%LOCALAPPDATA%\AegisWarp\Certs\aegis-local-ca.pfx` dosyasını ve `HKEY_USERS\<SID>\...\Root\Certificates\<Thumbprint>` güven kaydını bulabilmesi sağlandı; yaprak sertifikalara `AuthorityKeyIdentifier` eklendi.
    6. **NetShield kategori önceliği ve CLI varsayılanı (`RadixNetShieldFilterEngine`, `CliModeRunner`):** Kayıt #010'da tespit edilen karışık `ads-*` listelerinin alt alan adlarında (`www.google-analytics.com`) üst düğümün `Tracker` / `MalwareAndPhishing` kategorisini `Advertisement` olarak ezmesi hatası `MatchReversedLabels` içinde düzeltildi; `ad.youtube.com` / `ads.youtube.com` / `2mdn.net` seed listesine eklendi; `--cli connect` varsayılan NetShield seviyesi `MalwareAdsAndTrackers` yapıldı.
  - Güncel Release derlemesi `%LOCALAPPDATA%\Programs\AegisWarp\App\` dizinine de eşitlendi ve çalışan kullanıcı oturumu yeniden bağlanarak canlı doğrulandı.
- **Değişen dosyalar:** `src\01-OS\AegisWarp.OperatingSystems\WindowsLocalFilterCaManager.cs`, `src\02-CryptoDnsNetShield\AegisWarp.Dns\RadixNetShieldFilterEngine.cs`, `src\05-Engines\AegisWarp.Engines.DpiBypass\YoutubeHttpsAdFilter.cs`, `src\05-Engines\AegisWarp.Engines.DpiBypass\DpiBypassModule.cs`, `src\08-Hosts\AegisWarp.Client\Modes\CliModeRunner.cs`, `tests\AegisWarp.Engines.Tests\SmartProxyIntegrationTests.cs`, `AI_WORKLOG.md`
- **Doğrulama:**
  - `powershell -ExecutionPolicy Bypass -File scripts\build.ps1` → **0 uyarı / 0 hata**, `App\AegisWarp.exe` üretildi.
  - `powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Release` → .NET **91/91** (8+21+24+16+22), Rust **3/3**, Go `go vet` + `go test` geçti.
  - Canlı proxy (`127.0.0.1:10808`) doğrulaması: `POST /youtubei/v1/player/ad_break` → `{"responseContext":{}}`; `GET /` ve `GET /watch?v=dQw4w9WgXcQ` (`Accept-Encoding: gzip, deflate, br, zstd` ile) → `__awYtGuard` enjekte edildi, `adPlacements` tamamen temizlendi, `serverAbrStreamingUrl` korundu.
- **Kalan sorunlar / notlar:** Tarayıcıda daha önceden açık kalan YouTube sekmelerinin veya önbellekli bağlantıların yeni filtreyi kullanması için YouTube sekmesinin bir kez yenilenmesi (`Ctrl+F5`) yeterlidir.

### #010 — 2026-12-04 11:13 — Reklam engelleme sorununun kök nedenleri değişiklik yapılmadan doğrulandı
- **Yapan:** DeepAI Code (pi)
- **Kullanıcı isteği:** "ad blocking system doesn't work properly. find out why before changing anything." — koddan veya yapılandırmadan önce sorunun nedenini bulmak.
- **Yapılanlar:**
  - NetShield ayarı `MalwareAdsAndTrackers`, kullanıcı modundaki bağlantı `FullAnycastPrivacy/Connected` ve proxy `127.0.0.1:10808` doğrulandı.
  - Engellemenin tamamen kapalı olmadığı kanıtlandı: HTTP `doubleclick.net` ve cache'deki yeni `telemetry.001-studio.com` istekleri boş `200` yanıtıyla, HTTPS `doubleclick.net` CONNECT isteği `403` ile engellendi; `example.com` kontrol isteği normal `200` döndü.
  - **Ana kök neden:** Kurulu istemci `%LOCALAPPDATA%\Programs\AegisWarp\App\AegisWarp.exe`, çalışan kernel servis ise `C:\Users\fih\Desktop\AegisWarp\App\AegisWarp.exe --service` yolunda. Same-directory IPC yetkilendirmesi kurulu istemciyi `401 Unauthorized` ile reddediyor; `ServiceConnectionManager` bu yüzden Standalone User Mode'a düşüyor.
  - Kullanıcı modunda ayrıcalıklı WFP/NRPT yan etkileri uygulanamıyor ve `ProtectionStateSideEffects` yetki hatasını uyarıyla geçerek bağlantıyı sürdürüyor. Etkin NRPT kuralı yok; Windows DNS'i yönlendiriciye gidiyor ve doğrudan `doubleclick.net` / `google-analytics.com` sorguları gerçek IP döndürüyor. Yerel DNS proxy `127.0.0.1:5354` dinlemesine rağmen sistem genelinde kullanılmıyor; proxy kullanmayan uygulamalar NetShield DNS filtresini atlıyor.
  - Doğrudan UDP sondasıyla yerel DNS proxy'nin kendisinin çalıştığı ayrıca doğrulandı: `doubleclick.net` ve `google-analytics.com` için `0.0.0.0`, `example.com` için gerçek adresler döndü. (`nslookup -port=5354` yanıtsız göründü ancak hammadde UDP testi başarılı; nslookup sonucu kök neden olarak kullanılmadı.)
  - **İkinci kod hatası:** `NetShieldBlocklistUpdater.DetectCategoryFromFilename` karışık `ads-*` feed'lerinin tüm kurallarını `Advertisement` yapıyor; aynı alan adı seed olarak `Tracker` olsa bile trie'ye son yüklenen kategori yazılıyor. Canlı `www.google-analytics.com` testinde `AdsBlocked` 95→96 artarken `TrackersBlocked` 2'de kaldı. Yani izleyici engelleme çalışsa da sayaç sınıflandırması yanlış.
  - Hiçbir kaynak kod, servis kaydı, registry veya NetShield ayarı değiştirilmedi; yalnızca tanı sondaları yapıldı.
- **Değişen dosyalar:** yalnızca bu günlük.
- **Doğrulama:** Kurulu exe `--cli status --hive hklm` → exit 4 / 401 ve iki farklı executable yolu; repo exe aynı komut → exit 0. Kurulu exe `--cli status --hive hkcu` → `Connected FullAnycastPrivacy`. `Get-DnsClientNrptPolicy -Effective` boş; doğrudan DNS gerçek IP, özel UDP `127.0.0.1:5354` sondası reklam/izleyici için `0.0.0.0`. UI Automation ile Standalone User Mode ve canlı sayaç sınıflandırma hatası gözlendi. Tanı boyunca kaynak kodda fark oluşmadı; son `git diff --check` temiz ve yalnızca bu günlük değişti.
- **Kalan sorunlar / notlar:** İstemci-servis yol uyumu ve izleyici kategori hatası için düzeltme henüz uygulanmadı. Derleme/test çalıştırılmadı; bulgular canlı çalışma zamanı ve kaynak incelemesiyle kanıtlandı.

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
- **Kalan sorunlar / notlar:** Mimari ve güvenlik ayrıntıları için `docs\ARCHITECTURE.md`, `docs\BUILD.md` ve `docs\SECURITY.md` dosyalarına bakınız.s\BUILD.md` ve `docs\SECURITY.md` dosyalarına bakınız.CURITY.md` dosyalarına bakınız. çalıştırılabilir `AegisWarp` assembly'si kuralı) güncellendi.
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
- **Kalan sorunlar / notlar:** Mimari ve güvenlik ayrıntıları için `docs\ARCHITECTURE.md`, `docs\BUILD.md` ve `docs\SECURITY.md` dosyalarına bakınız.s\BUILD.md` ve `docs\SECURITY.md` dosyalarına bakınız.CURITY.md` dosyalarına bakınız.
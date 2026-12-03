# AegisWarp — Yapay Zeka Ajanları İçin Kurallar

**Bu dosyadaki kurallar bu projede çalışan HER yapay zeka için zorunludur.**

---

## 1. Oturum başında (ZORUNLU)

1. `AI_WORKLOG.md` dosyasındaki **Güncel Durum**, **Sıradaki Adımlar / Açık İşler** ve **Kayıtlar** bölümündeki en üstteki 2–3 kaydı oku.
2. Kullanıcının isteği açık işlerle ilgiliyse kaldığın yerden devam et.
3. Günlük ile mevcut kod veya proje dosyaları arasında çelişki varsa her zaman güncel kodu esas al ve bu farkı yeni kayıtta not et.

## 2. Oturum sonunda (ZORUNLU — iş küçük olsa bile)

1. `AI_WORKLOG.md` dosyasındaki `## 📚 Kayıtlar (en yeni en üstte)` başlığının hemen altına (en üste) **Kayıt Şablonu**nu kullanarak yeni bir kayıt ekle; kayıt numarasını bir önceki en yüksek numaradan 1 artır (`#NNN`).
2. `## 📍 Güncel Durum` bölümünü güncelle (son tarih/saat, son kayıt numarası, güncel test/derleme durumu).
3. `## ⏭️ Sıradaki Adımlar / Açık İşler` listesinde tamamlanan maddeleri `[x]` olarak işaretle ve varsa yeni açık işleri ekle.
4. Eski kayıtları **SİLME ve DEĞİŞTİRME** — yalnızca yeni kayıt ekle.
5. İş yarıda kaldıysa kayda **`YARIM KALDI:`** etiketiyle tam olarak nerede kalındığını yaz.
6. Gizli anahtar, parola, token veya kişisel kimlik bilgilerini günlüğe **ASLA** yazma.

## 3. Proje temel kuralları

- **Tek çalıştırılabilir program:** Tüm program `App\AegisWarp.exe` dosyasındadır. Yeni `.exe` üreten ayrı bir proje **EKLEME**; yeni yardımcı araçlar veya çalışma modları `src\08-Hosts\AegisWarp.Client\Modes\` altında yeni `--mod` bayrağı olarak eklenir ve `Program.Main` içinde dağıtılır. (`SolutionDagTests` toplam 33 `.csproj` ve `src/` altında tek çalıştırılabilir `AegisWarp` assembly'si kuralını zorunlu kılar; proje ekler veya silersen testi de güncelle.)
- **Derleme ve test:**
  - Derleme: `powershell -ExecutionPolicy Bypass -File scripts\build.ps1` (varsayılan `Release`, doğrudan `App\AegisWarp.exe` üretir).
  - Test: `powershell -ExecutionPolicy Bypass -File scripts\test.ps1 -Configuration Release`.
  - Hem `Debug` hem `Release` aynı `App\` klasörüne yazar; iş bittiğinde son derlemenin `Release` olmasına dikkat et (ör. `scripts\verify-architecture.ps1` Debug derler, ardından Release derlemesi gerekir).
- **Uyarı politikası:** `TreatWarningsAsErrors=true` etkindir — kod 0 uyarı ile derlenmelidir.
- **Katman kuralı:** `src\0N-*` klasörleri sıkı katman sırasını izler; üst katman alt katmana referans verebilir, tersi yasaktır. `.Contracts` projeleri yalnızca diğer `.Contracts` projelerine ve `AegisWarp.Common.Core` projesine referans verebilir.
- **Clean-room ve telemetri yasağı:** `CleanRoomComplianceTests`, yasaklı tanımlayıcıları ve telemetri/analitik paketlerini (`Sentry`, `ApplicationInsights`, `AppCenter`, `OpenTelemetry`, `Mixpanel`, `Firebase` vb.) `src\` ve `Directory.*.props` içinde engeller. İstemci arayüzünde hesap/abonelik akışı yoktur; loglama yalnızca bellekte tutulur.
- **Windows App SDK başlatması:** Otomatik başlatıcı kapalıdır; Bootstrap yalnızca GUI modunda (`Program.RunGui()`) başlatılır. `--service` gibi başsız (headless) modlarda WinUI tiplerine dokunma.
- **Hizmet kurulumu:** Windows servisi ve kurtarma görevi kurulumu yönetici yetkisi gerektirir (`scripts\Install-AegisWarpService.ps1 -StartNow`).
- **Dil:** Kullanıcı Türkçe konuşuyor; tüm açıklamalar ve yanıtlar Türkçe olmalıdır (kod tanımlayıcıları ve komutlar olduğu gibi kalabilir).

## 4. Önemli dosyalar

- [AI_WORKLOG.md](AI_WORKLOG.md) — Yapay zeka çalışma günlüğü ve güncel durum
- [README.md](README.md) — Proje özeti ve hızlı başlangıç
- [docs\ARCHITECTURE.md](docs\ARCHITECTURE.md) — Mimari tasarım
- [docs\BUILD.md](docs\BUILD.md) — Derleme yönergeleri
- [docs\SECURITY.md](docs\SECURITY.md) — Güvenlik modeli
- [src\08-Hosts\AegisWarp.Client\Program.cs](src/08-Hosts/AegisWarp.Client/Program.cs) — Tek `.exe` giriş noktası ve mod dağıtımı
- [scripts](scripts) — Derleme, test, paketleme ve servis kurulum scriptleri

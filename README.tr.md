<p align="center"><img src="docs/images/ohm-logo.png" alt="Ohm" width="96"></p>

<h1 align="center">Ohm</h1>

<p align="center"><strong>Kablosuz fare, kulaklık, oyun kolu ve klavyenizin pil seviyesi, Windows sistem tepsisinde.</strong></p>

<p align="center">
  <a href="../../actions/workflows/build.yml"><img src="../../actions/workflows/build.yml/badge.svg" alt="Derleme durumu"></a>
  <img src="https://img.shields.io/badge/durum-%C3%B6n%20s%C3%BCr%C3%BCm-FFC21F?labelColor=1D1B18" alt="Durum: ön sürüm">
  <img src="https://img.shields.io/badge/platform-Windows%20x64-FFC21F?labelColor=1D1B18" alt="Windows x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/lisans-AGPL--3.0-FFC21F?labelColor=1D1B18" alt="Lisans: AGPL-3.0"></a>
</p>

<p align="center"><a href="README.md">English</a> · <strong>Türkçe</strong> · <a href="README.pt-BR.md">Português</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <a href="README.ru.md">Русский</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><img src="docs/images/ohm-panel-tr.png" alt="Koyu ve açık temada Ohm paneli ve Görünüm sayfası (örnek cihazlar)" width="100%"></p>

Ohm, sistem tepsisinde duran ve kablosuz cihazlarınızın pil seviyesini gösteren küçük bir Windows uygulamasıdır.
DillanCidral'ın [Joule](https://github.com/DillanCidral/Joule) projesinden türetilmiştir ve aynı [AGPL-3.0](LICENSE) lisansıyla dağıtılır.

> **Durum: ön sürüm (beta).** Tek bir Windows 11 bilgisayarda, SteelSeries Arctis Nova 5 ve VXE R1 PRO MAX ile denendi; diğer
> cihazların çoğu Ohm derlemelerinde henüz denenmedi. En yeni kod **GitHub Actions artifact** olarak da derlenir
> (Actions → *Build* → son çalıştırma → *Artifacts*).
## Özellikler

- **Panel**: tepsi simgesine tıklayınca bağlı bütün cihazlar, seviyesi kadar dolan birer pil olarak, en zayıfı üstte.
- **Kendi renkleriniz**: vurgu rengi, açık veya koyu tema, kompakt panel.
- **Kenar widget'ı**: ekran kenarında pil halkaları; tam ekran uygulamalarda gizlenir.
- **Tepsi simgesi**: en düşük yüzdeye göre dolan pil, şarj animasyonu, üzerine gelince ve sağ tıklayınca cihaz başına pil.
- **Otomatik yenileme**: sorulması gereken cihazlar 5 dakikada bir yeniden okunur (1, 15, 30 veya kapalı), oyunda ve tam ekranda asla.
- **Kalan süre** ("yaklaşık 15 sa kaldı") ve seçtiğiniz seviyede **fişten çekme hatırlatması**, Bluetooth cihazlarda da
  ([nasıl çalıştığı ve istisnalar](docs/supported-devices.md#charging-state)).
- Cihaz başına **pil geçmişi**, yalnızca bilgisayarınızda tutulur.
- **Görev çubuğu göstergesi** (isteğe bağlı, **varsayılan kapalı**): cihaz simgeleri ve yüzdeler görev çubuğunun içinde,
  gizli simgeler okunun solunda, yer yoksa Başlat düğmesinin hemen solunda.
- **Bağlanma bildirimi** ve seçtiğiniz sınırla **düşük pil uyarısı**.
- **Diller**: English, Português, Français, Español, Русский, Türkçe, 繁體中文. 0.3.1 sürümünden itibaren hepsi tamdır; Portekizce, Fransızca, Rusça, İspanyolca ve Çincenin yeni metinlerini henüz ana dili konuşan biri okumadı.
- USB alıcı/kablo, Bluetooth ve oyun kolu API'leriyle pil okur. Okumadığı bir sayıyı asla göstermez.

## Desteklenen cihazlar

2,4 GHz alıcı, kablo veya Bluetooth ile fare, klavye, kulaklık ve oyun kolları. Liste Joule'dan devralındı; yukarıda
adı geçen iki cihaz dışında durumlar Joule'un testlerini yansıtır ve Ohm derlemelerinde **yeniden doğrulanmadı**. Bkz. [docs/supported-devices.md](docs/supported-devices.md).

## Sistem gereksinimleri

Windows x64, yapı 19041 (Windows 10 2004) veya üstü. Paketler bağımsızdır: ayrıca .NET kurmanız gerekmez.

## İndirme ve çalıştırma

Yayımlanan sürümler [Releases](../../releases) sayfasındadır; Ohm 0.x iken *Pre-release* olarak işaretlenir. Henüz sürüm yoksa derleme artifact'larını kullanın.

| | Setup | Portable |
|---|---|---|
| Dosya | `Ohm-Setup-vX.Y.Z-win-x64.exe` | `Ohm-Portable-vX.Y.Z-win-x64.zip` (veya tek `.exe`) |
| Kurulum | Kullanıcı bazlı, yönetici yetkisi gerekmez, *Yüklü uygulamalar*'da görünür | Yok: çıkarın ve `Ohm.exe`'yi çalıştırın |
| Veri | `%LOCALAPPDATA%\Ohm` (program `%LOCALAPPDATA%\OhmApp` içindedir) | `Ohm.exe`'nin yanındaki `Data` klasörü |
| Güncelleme | GitHub Releases'i denetler (Ohm 0.x iken ön sürümler dahil), arka planda indirir ve yalnızca siz tıklayınca uygular | Yok: yeni Portable paketini indirin |
| Windows ile başlat | Ayarlardan açana kadar kapalı | Ayarlardan açana kadar kapalı |

İki paket aynı kaynaktan üretilir. Görev çubuğu göstergesi her ikisinde de ilk çalıştırmada kapalıdır.
İndirdiklerinizi `SHA256SUMS.txt` ile karşılaştırın (bu bütünlüğü doğrular, **kod imzası değildir**).

**SmartScreen:** paketler kod imzalı değildir; Windows SmartScreen uyarı verebilir. *Daha fazla bilgi* → *Yine de çalıştır*.

Ohm Portable ile kurulu Ohm ayrı veri ve ayrı "Windows ile başlat" kaydı kullanır; tek örnek kilidini paylaştıkları için birini çalıştırın.

## Kaynak koddan derleme

Windows ve [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) gerekir.

```powershell
dotnet build src/BatteryTray -c Release
dotnet run --project tools/diag -c Release -- --selftest      # otomatik denetimler
dotnet run --project src/BatteryTray -- --demo                # örnek cihazlar, donanım gerekmez
powershell -ExecutionPolicy Bypass -File tools\package.ps1    # Setup + Portable, out\packages içine
```

GitHub Actions her push'ta aynısını yapar: `.github/workflows/build.yml` (artifact) ve `release.yml` (`vX.Y.Z` etiketinde taslak release).
Sürüm numarası yalnızca `Directory.Build.props` içindedir.

## Bilinen sınırlamalar

- Kod imzalı değil (SmartScreen uyarısı).
- Velopack Setup'ın sihirbazı yoktur: kurulum konumu, isteğe bağlı masaüstü kısayolu, lisans sayfası ve dil seçimi yok.
  Kullanıcı bazlı kurar ve Başlat menüsü kısayolu ekler.
- Görev çubuğu göstergesi gerçek Windows'ta doğrulanma aşamasındadır: sağ-sol konum, Win+Tab, yanıp sönme ve kaybolma
  tanılama kayıtlarıyla inceleniyor ([docs/TANILAMA-TR.md](docs/TANILAMA-TR.md)). Varsayılan olarak kapalıdır.
- Başlat menüsü veya hızlı ayarlar açıkken gösterge görünmez: Windows o sırada görev çubuğunu bütün normal pencerelerin
  üstüne çıkarır. Menü kapanınca geri gelir.
- CI'daki UI duman testi bilgilendirme amaçlıdır; etkileşimli masaüstü gerektirir.

## Sorun bildirme ve katkı

Bu depoda bir issue açın. Görev çubuğu sorunlarında görev çubuğu günlüğünü ekleyin ([docs/TANILAMA-TR.md](docs/TANILAMA-TR.md)).
Bkz. [CONTRIBUTING.md](CONTRIBUTING.md), [SECURITY.md](SECURITY.md). Windows elle test listesi:
[docs/WINDOWS-TEST-CHECKLIST-TR.md](docs/WINDOWS-TEST-CHECKLIST-TR.md).

## Lisans ve atıflar

Ohm, DillanCidral'ın [Joule](https://github.com/DillanCidral/Joule) projesini temel alır ve [AGPL-3.0](LICENSE) ile lisanslıdır; bu lisans, özgün
telif bildirimleri ve atıflar korunmuştur. Üçüncü taraf lisanslar: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
Joule'a kod ve çeviriyle katkı verenlere de teşekkürler: [@Ali-Fani](https://github.com/Ali-Fani), [@BatuhanUyurca](https://github.com/BatuhanUyurca), [@DiogoLss](https://github.com/DiogoLss), [@mochi0820](https://github.com/mochi0820), [@TukaLeHibou](https://github.com/TukaLeHibou), [@wrldwideme](https://github.com/wrldwideme); fikirleri için Daniel Palma ve Yim'e.

Ohm, anılan hiçbir markayla bağlantılı değildir. Adlar ve ticari markalar sahiplerine aittir.

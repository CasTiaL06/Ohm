<p align="center"><img src="docs/images/ohm-logo.png" alt="Ohm" width="96"></p>

<h1 align="center">Ohm</h1>

<p align="center"><strong>Kablosuz fare, kulaklık, oyun kolu ve klavyenizin pil seviyesi, Windows sistem tepsisinde.</strong></p>

<p align="center">
  <a href="../../actions/workflows/build.yml"><img src="../../actions/workflows/build.yml/badge.svg" alt="Derleme durumu"></a>
  <img src="https://img.shields.io/badge/durum-%C3%B6n%20s%C3%BCr%C3%BCm-FFC21F?labelColor=1D1B18" alt="Durum: ön sürüm">
  <img src="https://img.shields.io/badge/platform-Windows%20x64-FFC21F?labelColor=1D1B18" alt="Windows x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/lisans-AGPL--3.0-FFC21F?labelColor=1D1B18" alt="Lisans: AGPL-3.0"></a>
</p>

<p align="center"><a href="README.md">English</a> · <strong>Türkçe</strong></p>

Ohm, sistem tepsisinde duran ve kablosuz cihazlarınızın pil seviyesini gösteren küçük bir Windows uygulamasıdır.
DillanCidral'ın [Joule](https://github.com/DillanCidral/Joule) projesinden türetilmiştir ve aynı [AGPL-3.0](LICENSE) lisansıyla dağıtılır.

> **Durum: ön sürüm.** Henüz resmi bir sürüm yayımlanmadı ve bu derlemeler gerçek Windows bilgisayarlarında henüz doğrulanmadı.
> Test derlemelerine **GitHub Actions artifact** olarak ulaşılır (Actions → *Build* → son çalıştırma → *Artifacts*).
> Ekran görüntüleri ilk doğrulanmış derlemeden sonra eklenecek.

## Özellikler

- **Panel**: tepsi simgesine tıklayınca bağlı bütün cihazlar, en zayıfı üstte.
- **Kenar widget'ı**: ekran kenarında pil halkaları; tam ekran uygulamalarda gizlenir.
- **Tepsi simgesi**: dinamik pil rengi, şarj animasyonu, üzerine gelince cihaz başına pil.
- **Görev çubuğu göstergesi** (isteğe bağlı, **varsayılan kapalı**): cihaz simgeleri ve yüzdeler görev çubuğunun içinde,
  gizli simgeler okunun solunda, yer yoksa hava durumu bileşeninin yanında.
- **Bağlanma bildirimi** ve seçtiğiniz sınırla **düşük pil uyarısı**.
- **Diller**: English, Português, Français, Русский, Türkçe, 繁體中文.
- USB alıcı/kablo, Bluetooth ve oyun kolu API'leriyle pil okur. Okumadığı bir sayıyı asla göstermez.

## Desteklenen cihazlar

2,4 GHz alıcı, kablo veya Bluetooth ile fare, klavye, kulaklık ve oyun kolları. Liste Joule'dan devralındı; durumlar
yukarı akış testlerini yansıtır ve Ohm derlemelerinde **yeniden doğrulanmadı**. Bkz. [docs/supported-devices.md](docs/supported-devices.md).

## Sistem gereksinimleri

Windows x64, yapı 19041 (Windows 10 2004) veya üstü. Paketler bağımsızdır: ayrıca .NET kurmanız gerekmez.

## İndirme ve çalıştırma

Resmi sürümler yayımlandığında [Releases](../../releases) sayfasında görünecek. O zamana kadar derleme artifact'larını kullanın.

| | Setup | Portable |
|---|---|---|
| Dosya | `Ohm-Setup-vX.Y.Z-win-x64.exe` | `Ohm-Portable-vX.Y.Z-win-x64.zip` (veya tek `.exe`) |
| Kurulum | Kullanıcı bazlı, yönetici yetkisi gerekmez, *Yüklü uygulamalar*'da görünür | Yok: çıkarın ve `Ohm.exe`'yi çalıştırın |
| Veri | `%LOCALAPPDATA%\Ohm` | `Ohm.exe`'nin yanındaki `Data` klasörü |
| Güncelleme | GitHub Releases'i denetler (yalnızca kararlı sürümler), arka planda indirir ve yalnızca siz tıklayınca uygular | Yok: yeni Portable paketini indirin |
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
- CI'daki UI duman testi bilgilendirme amaçlıdır; etkileşimli masaüstü gerektirir.

## Sorun bildirme ve katkı

Bu depoda bir issue açın. Görev çubuğu sorunlarında görev çubuğu günlüğünü ekleyin ([docs/TANILAMA-TR.md](docs/TANILAMA-TR.md)).
Bkz. [CONTRIBUTING.md](CONTRIBUTING.md), [SECURITY.md](SECURITY.md). Windows elle test listesi:
[docs/WINDOWS-TEST-CHECKLIST-TR.md](docs/WINDOWS-TEST-CHECKLIST-TR.md).

## Lisans ve atıflar

Ohm, DillanCidral'ın [Joule](https://github.com/DillanCidral/Joule) projesini temel alır ve [AGPL-3.0](LICENSE) ile lisanslıdır; bu lisans, özgün
telif bildirimleri ve atıflar korunmuştur. Üçüncü taraf lisanslar: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Ohm, anılan hiçbir markayla bağlantılı değildir. Adlar ve ticari markalar sahiplerine aittir.

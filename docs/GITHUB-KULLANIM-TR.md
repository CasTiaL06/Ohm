# GitHub kullanım kılavuzu (GitHub Desktop, Türkçe)

Hiçbir adımı sizin yerinize yapmıyoruz: depoyu siz oluşturur, siz yayımlarsınız. İlk aşamada yalnızca test paketleri üretilir.

## 1–4. Depo oluşturma, kod ekleme, ilk commit, push
1. [GitHub Desktop](https://desktop.github.com/)'ı kurun ve GitHub hesabınızla giriş yapın.
2. **File → New repository…** Name: `Ohm`. Local path: bir klasör seçin. **Initialize with README, Git ignore ve License kutularını boş bırakın** (projede zaten var). **Create repository**.
3. `Ohm-Source-Code-GitHub-Ready.zip` dosyasına sağ tıklayıp **Tümünü ayıkla** yapın. Çıkan klasörün **içindeki her şeyi** (klasörün kendisini değil) 2. adımda oluşan `Ohm` klasörüne kopyalayın.
   `.github` ve `.config` gizli klasörlerdir: Dosya Gezgini → **Görünüm → Göster → Gizli öğeler** açık olmalı. `.github` içindeki `workflows` klasörü mutlaka kopyalanmalı.
4. GitHub Desktop'ta sol listede dosyalar görünür. `bin`, `obj`, `.log` veya `.exe` dosyası **görünmemeli**. Alt solda Summary: `Initial commit` yazıp **Commit to main**'e tıklayın. Sonra üstte **Publish repository** → ilk testler için **Keep this code private** seçili kalsın → **Publish repository**. (Bu işlem depoyu GitHub'da oluşturur ve kodu gönderir.)

## 5. Actions'ı kontrol etme
Tarayıcıda depo sayfanız → **Actions** sekmesi. Bir uyarı düğmesi görürseniz **I understand my workflows, go ahead and enable them** deyin. **Build** iş akışı push ile kendiliğinden başlar (yaklaşık 10–25 dakika). Yeşil tik = başarılı, kırmızı çarpı = hata.

## 6. Setup ve Portable test paketlerini indirme
Actions → **Build** → en üstteki çalıştırma → sayfanın altındaki **Artifacts** bölümü → `Ohm-0.1.0-ci.N-win-x64` (ZIP olarak iner). İçinde: `Ohm-Setup-v…-win-x64.exe`, `Ohm-Portable-v…-win-x64.zip`, `Ohm-Portable-v…-win-x64.exe`, `SHA256SUMS.txt` ve Velopack güncelleme dosyaları.
Test sırası için `docs/WINDOWS-TEST-CHECKLIST-TR.md` dosyasına bakın.

## 7. Derleme hatası olursa
Actions → başarısız çalıştırma → soldaki kırmızı işe (`build`) tıklayın → kırmızı çarpılı adımı genişletip hata satırlarını kopyalayın. Tüm kayıtlar için sağ üstteki ⚙ simgesi → **Download log archive**. Bu metni veya ZIP'i bana gönderin.

## 8–10. Yeni sürüm: sürüm numarası, etiket, taslak release
Yalnızca gerçek Windows testleri geçince ve benim onayınızla:
1. `Directory.Build.props` içindeki `<Version>` değerini değiştirin (örn. `0.1.1`) ve `CHANGELOG.md` içine aynı numarayla `## [0.1.1] - tarih` bölümü ekleyin. Commit edip push edin; **Build** yeşil olmalı.
2. GitHub Desktop → **History** sekmesi → son commit'e sağ tık → **Create Tag…** → `v0.1.1` (başında `v`, numara `Directory.Build.props` ile birebir aynı) → **Create tag**. Sonra üstte **Push origin** (etiket de gönderilir).
3. **Release (draft)** iş akışı çalışır; sürüm numarasını, CHANGELOG bölümünü ve testleri doğrular, **taslak** bir Release oluşturur. Hiçbir şey otomatik yayımlanmaz.
4. Depo sayfası → **Releases** → **Draft** olan sürümü açın → dosyaları ve notları gözden geçirin → ancak hazırsanız **Publish release**.

## Notlar
- Uygulama içi güncelleme, yalnızca release'in üretildiği depodaki **yayımlanmış kararlı** sürümleri görür. Depo özel (private) kaldığı sürece uygulama güncellemeleri okuyamaz; güncelleme istiyorsanız depoyu siz herkese açık yapmalısınız (Settings → General → Danger Zone). Bunu sizin yerinize yapmam.
- Görev çubuğu sorunları gerçek Windows'ta doğrulanmadan kararlı `v1.0.0` yayımlamayın.
- Paketler kod imzalı değildir; SmartScreen uyarısı beklenir.
- **Release iş akışı "Tag version … does not match" hatası verirse:** etiket numarası `Directory.Build.props` ve `CHANGELOG.md` ile aynı değil demektir. Etiketi silmek yerine sürümü bir artırın (örn. `0.1.2`), üçünü de aynı numarayla güncelleyip push edin ve yeni etiketi oluşturun. Hatalı etiket kalsa da zarar vermez.

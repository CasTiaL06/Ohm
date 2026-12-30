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

## 8–10. Yeni sürüm yayımlama (Release)
Kullanıcılar Actions'a girmez; Setup ve Portable dosyaları Release sayfasının **Assets** bölümünde olur. Bunu bir **etiket** (tag) başlatır. Sıra önemlidir: önce numarayı güncelleyin, sonra etiketleyin.

**A. Sürüm numarasını güncelleyin (etiketten ÖNCE)**
1. `Directory.Build.props` dosyasını bir metin düzenleyiciyle açın ve `<Version>0.1.3</Version>` değerini yeni numarayla değiştirin (örn. `0.1.4`).
2. `CHANGELOG.md` içinde en üste `## [0.1.4] - tarih` başlıklı bir bölüm ekleyin ve altına değişiklikleri yazın. Sürüm notları bu bölümden otomatik alınır.
3. GitHub Desktop'ta **Commit to main**, sonra **Push origin**. **Build** iş akışının yeşil bittiğini bekleyin.

**B. Etiketi oluşturun**
4. GitHub Desktop → **History** sekmesi → az önce yaptığınız en üstteki commit'e sağ tık → **Create Tag…**
5. Etiket adı: `v0.1.4` (başında `v`; numara `Directory.Build.props` ile **birebir aynı** olmalı) → **Create tag**.
6. Üstteki **Push origin** düğmesine tıklayın (etiket de gönderilir).

**C. Otomatik derlemeyi izleyin**
7. GitHub'da **Actions** → **Release** iş akışı → `v0.1.4` çalıştırması. Yaklaşık 15–30 dakika sürer. Hepsi yeşil olmalı.
8. Test veya derleme başarısız olursa **hiçbir Release oluşmaz** (yarım kalırsa taslak silinir). Kırmızı adımın hata metnini bana gönderin.

**D. Taslağı inceleyip yayımlayın**
9. Depo ana sayfası → sağdaki **Releases** → en üstte **Draft** etiketli `[Beta] Ohm v0.1.4`.
10. **Assets** bölümünde şu dosyalar olmalı: `Ohm-Setup-v0.1.4-win-x64.exe`, `Ohm-Portable-v0.1.4-win-x64.exe`, `Ohm-Portable-v0.1.4-win-x64.zip`, `SHA256SUMS.txt`, `.nupkg` ve `releases…`/`RELEASES` dosyaları. Sürüm notlarını okuyun.
11. Hazırsanız sağ üstteki kalem simgesi → sayfanın altında **Set as a pre-release** işaretli olduğunu kontrol edin (Beta için işaretli gelir) → **Publish release**. Yayımlamadan önce paketleri gerçek Windows'ta test edin.

**Hata durumları**
- **"Tag … does not match Directory.Build.props":** etiketi numarayı güncellemeden oluşturmuşsunuz. Etiketi silmeyin ve iş akışını "Re-run" yapmayın (eski commit'i tekrar çalıştırır). Numarayı bir artırıp A adımlarını yapın ve yeni etiket oluşturun.
- **"A published release for … already exists" / "already has files attached":** Releases sayfasında **elle** Release oluşturmayın; "Draft a new release" düğmesi etiketle birlikte yayımlanmış bir Release yaratır. Yalnızca etiketi gönderin, Release'i iş akışı taslak olarak kendisi oluşturur. Dosyasız elle yapılmış Release varsa iş akışı onu taslağa çevirip dosyaları ekler. İçinde dosya olan yayımlanmış bir Release varsa dokunmaz: o Release'i silin (etiket kalır) ve **Re-run all jobs** yapın.

## Notlar
- Uygulama içi güncelleme, yalnızca release'in üretildiği depodaki **yayımlanmış kararlı** sürümleri görür. Depo özel (private) kaldığı sürece uygulama güncellemeleri okuyamaz; güncelleme istiyorsanız depoyu siz herkese açık yapmalısınız (Settings → General → Danger Zone). Bunu sizin yerinize yapmam.
- `SECURITY.md`, güvenlik açığı bildirimlerini GitHub'ın gizli formuna yönlendirir. Form, depo herkese açıkken Settings → Advanced Security → **Private vulnerability reporting** → Enable ile açılır; kapalıysa "Report a vulnerability" düğmesi görünmez.
- Görev çubuğu sorunları gerçek Windows'ta doğrulanmadan kararlı `v1.0.0` yayımlamayın.
- Paketler kod imzalı değildir; SmartScreen uyarısı beklenir.
- **Release iş akışı "Tag version … does not match" hatası verirse:** etiket numarası `Directory.Build.props` ve `CHANGELOG.md` ile aynı değil demektir. Etiketi silmek yerine sürümü bir artırın (örn. `0.1.2`), üçünü de aynı numarayla güncelleyip push edin ve yeni etiketi oluşturun. Hatalı etiket kalsa da zarar vermez.

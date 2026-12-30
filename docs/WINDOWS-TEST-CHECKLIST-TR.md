# Windows elle test listesi

Bu listedeki hiçbir madde CI veya statik incelemeyle doğrulanmış sayılmaz. Sonuçları (geçti/kaldı + not) not edin. Görev çubuğu için önce `docs/TANILAMA-TR.md` ile tanılamayı açın.

## Görev çubuğu göstergesi (temiz kullanıcı hesabında veya ayar dosyası silinmiş)
- [ ] İlk açılışta gösterge **kapalı** (Ayarlar → Pil göstergeleri → Görev çubuğu göstergesi).
- [ ] Açınca gösterge ilk görününce saatin üstünde değil, görev çubuğunun içinde.
- [ ] Sağda yer varken gizli simgeler okunun hemen solunda; hiçbir uygulama açıp kapatmadan 5 dakika boyunca taraf değiştirmiyor.
- [ ] Sağ taraf gerçekten dolunca (çok pencere aç) tam boy olarak Başlat düğmesinin hemen soluna geçiyor; yer açılınca birkaç saniye içinde sağa dönüyor. Görev çubuğu sola yaslıyken sağda kalıp daralıyor.
- [ ] Tray'den panel aç/kapat, pil yüzdesine tıkla, tarayıcıya geç: gösterge kaybolmuyor/yanıp sönmüyor.
- [ ] Win+Tab, Alt+Tab, görev çubuğu önizlemeleri, sanal masaüstü geçişi: gösterge geri geliyor. (Başlat menüsü ve hızlı ayarlar açıkken görünmemesi bilinen bir Windows sınırıdır, hata değildir.)
- [ ] Tam ekran oyundan masaüstüne 15-20 kez hızlı Alt+Tab: gösterge en geç 1,5 saniyede geri geliyor, oyunun üstünde hiç görünmüyor.
- [ ] Tam ekran videonun üstündeki küçük bir pencereye tıklayınca gösterge gizli kalıyor, videodan çıkınca geri geliyor.
- [ ] Explorer'ı yeniden başlat (Görev Yöneticisi → Windows Gezgini → Yeniden başlat): gösterge doğru yerde dönüyor.
- [ ] Sorun olursa `Taskbar` günlüğünü kaydet (`TANILAMA-TR.md`, bölüm 3).

## Setup
- [ ] Setup'ı çalıştır: UAC isteği yok, Başlat menüsünde **Ohm**, *Yüklü uygulamalar*'da **Ohm**, ikon doğru.
- [ ] Kurulumdan sonra "Windows ile başlat" **kapalı**; görev çubuğu göstergesi **kapalı**.
- [ ] Ayarı değiştir (ör. dil), uygulamayı kapat/aç: ayar korunuyor.
- [ ] Aynı Setup'ı tekrar çalıştır: ikinci kurulum kaydı oluşmuyor.
- [ ] Daha yeni bir sürümü kur (ayrı bir test sürümüyle): ayarlar korunuyor, eski sürüm çalışırken de başarılı oluyor mu not edin.
- [ ] *Yüklü uygulamalar*'dan kaldır: uygulama dosyaları ve kısayol gidiyor; `%LOCALAPPDATA%\Ohm` verisi **silinmiyor**.

## Portable
- [ ] ZIP'i boş bir klasöre çıkar, `Ohm.exe`'yi çalıştır: UAC yok, kurulum kaydı yok, kısayol yok.
- [ ] `Data` klasörü `Ohm.exe`'nin yanında oluşuyor; kurulu Ohm'un ayarları (`%LOCALAPPDATA%\Ohm`) kullanılmıyor.
- [ ] Klasörü başka bir yere taşı: çalışıyor ve ayarlar geliyor.
- [ ] Salt okunur bir klasörde çalıştır: anlaşılır hata penceresi, sessiz yedek konuma geçiş yok.
- [ ] Görev çubuğu göstergesi ilk çalıştırmada kapalı; güncelleme düğmesi/otomatik güncelleme yok.
- [ ] Tek `.exe`'yi (zip dışı) çalıştırınca açılıyor mu not edin.

## Güncelleme (yalnızca ilk release yayımlandıktan sonra)
- [ ] Kurulu sürüm, GitHub'daki daha yeni **yayımlanmış** sürümü buluyor, indiriyor ve **yalnızca tıklayınca** uyguluyor.
- [ ] Taslak (draft) sürümler güncelleme olarak görünmüyor.

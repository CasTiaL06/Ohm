# Görev çubuğu göstergesi — tanılama kaydı (Türkçe)

## 1. Tanılamayı açma
1. Ohm tray simgesine tıklayıp paneli açın.
2. **Ayarlar**'ı açın.
3. **Pil göstergeleri** sayfasını açın. **Görev çubuğu göstergesi** bölümünde göstergenin açık olduğundan emin olun (**Görev çubuğu göstergesini aç**).
4. **Göstergeyi yapılandır**'a tıklayın.
5. **Görev çubuğu konum değişikliklerini kaydet** anahtarını açıp pencereyi kapatın (kaydedilir).

Tanılama kapalıyken bile önemli olaylar (ilk yerleşim, taraf değişimi, gizleme/gösterme, tarama hataları) kaydedilir. Anahtar, tarama başına ayrıntılı boşluk hesaplarını da ekler.

## 2. Sorunu yeniden üretme
Ohm'u tamamen kapatıp yeniden açın ve sorunu oluşturun (ilk açılış, Win+Tab, pencere önizlemesi, panel açma vb.). Yaklaşık 30 saniye bekleyin.

## 3. Kayda ulaşma
**Yol A (uygulamadan):** Ayarlar → **Gelişmiş** → **Cihaz tanılama** → **Görev çubuğu günlüğü** düğmesi → bir yere kaydedin (`Ohm-taskbar-log.txt`).

**Yol B (dosyadan):** `Win + R` → `%LOCALAPPDATA%\Ohm` → Enter → `ohm.log` (önceki kayıt: `ohm.log.old`). Test kanalı kullanıyorsanız klasör `Ohm Desktop Test`'tir.

Yalnızca `Taskbar` ile başlayan satırlar yeterlidir. Satırlarda kullanıcı adı veya cihaz adresi yoktur; yine de göndermeden önce gözden geçirin.

## 4. Satırlar ne anlatır
- `Taskbar startup:` ayar değeri, sürüm, Windows sürümü.
- `Taskbar side … → …:` taraf seçimi ve nedeni; `bar`, `anchor`, `free=[…]` (sağ/sol boş alan, piksel), `need=` (gösterge boyutu).
- `Taskbar no placement:` iki tarafta da yer yok, gösterge gizli kalır.
- `Taskbar layout scan failed:` UI Automation hatası ve nedeni, sonraki deneme süresi.
- `Taskbar shown/hidden/recovered/native visibility lost/cloak changed:` görünürlük olayları.
- `Taskbar scan stats:` tarama sayısı, ortalama ve en uzun süre (yalnızca tanılama açıkken, her 50 taramada).
- `Taskbar placement: reason=… setWindowPos=z-order only|move … msSinceForegroundChange=…:` pencere çağrısının nedeni ve sonucu; son ön plan değişikliğinden kaç ms sonra yapıldığı.
- `Taskbar foreground changed: class=…` ve `Taskbar shell transition started/ended:` ön plan penceresi sınıfı (başlık yazılmaz) ve Win+Tab benzeri geçişler.
- `Taskbar guard raise: noticed by z-order|foreground, took … ms:` görev çubuğu öne geçti, gösterge geri yükseltildi (yalnızca tanılama açıkken).
- `Taskbar t=… fullscreen=ON/OFF, noticed by …` ve `Taskbar t=… hidden/shown:` tam ekrana giriş ve çıkış ile göstergenin gizlenip geri gelmesi, milisaniyeli saatle.
- `Taskbar z-order contention:` görev çubuğu 10 saniyede 10 kez göstergenin üstüne çıktı; yükseltmeler 4 saniye durdu.
- `Memory:` (her 5 dakikada, yalnızca tanılama açıkken) `workingSet`, `private`, `managedHeap` ayrı ölçümlerdir; birbirinin yerine kullanılmaz. Günlük dosyasındaki `Memory` satırları da "Görev çubuğu günlüğü" dışa aktarmasına dahildir.

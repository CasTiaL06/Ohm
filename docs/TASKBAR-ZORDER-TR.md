# Görev çubuğu göstergesi: Z-order sınırları ve alternatifler

Bu belge `Ohm-taskbar-log2.txt` (Windows 11, build 26300) ve kaynak kod okumasına dayanır. "Doğrulandı" yazmayan her şey kanıtlanmamış çıkarımdır.

## Logdan kesin olanlar
- Her `placement` satırında `foreground=Shell_TrayWnd`, `behindShell=True`, `setWindowPos=z-order only`, `msSinceForegroundChange=46–62`. Gösterge koordinatı hiç değişmiyor, DWM cloak 0, pencere yeniden oluşturulmuyor.
- Görev çubuğu **etkinleştirildiğinde** (tray ikonuna veya görev çubuğuna tıklama) Explorer onu üst katmanın en üstüne alıyor ve gösterge altında kalıyor. Biz ~50 ms sonra geri yükseltiyoruz. Yanıp sönme bu aralıktır (yaklaşık 3 kare).
- Göstergeye tıklayıp paneli açmak (`Chrome → Ohm paneli`) logda `Shell_TrayWnd` etkinleşmesi üretmiyor, yani o an yükseltme gerekmiyor.
- Win+Tab: `ForegroundStaging` ardından `XamlExplorerHostIslandWindow`. Bitince `Chrome` ön plana dönüyor ve gösterge ~47 ms'de geri yükseltiliyor.

## Windows'un desteklenen API'leriyle önlenemeyenler
1. **Görev çubuğu etkinleşince üste çıkması.** Görev çubuğu ve gösterge aynı "topmost" katmanında. Bir topmost pencere etkinleşince katmanın en üstüne gider. Etkinleşmeyi biz engelleyemeyiz. Belgelenmiş API ile yapılabilecek en iyisi tepkiyi hızlandırmaktır: şu an foreground olayında hemen bir kontrol, sonra 40/150/400/1000 ms. Hızlandırma sorunu ortadan kaldırmaz.
2. **Win+Tab sırasında görünmemek.** Task View'ın XAML adası görev çubuğunu da sahiplenen daha yüksek bir pencere katmanında çalışıyor olabilir. Normal masaüstü katmanındaki bir pencere, TOPMOST olsa bile ondan yukarı çıkamaz. (Bu katman yapısı belgelenmemiştir; çıkarım.) Görev çubuğunun görünür kalması Explorer'ın kendi ayrıcalığıdır. Yeni tanılama satırı `foregroundWindowAboveStrip` ve `cloak` ile bunun cloak mı yoksa katman mı olduğunu ayıracak.

## Değerlendirilen alternatifler
| Seçenek | Z-order sorununu çözer mi | Sorun |
|---|---|---|
| Mevcut WPF üst pencere (WS_EX_NOACTIVATE, TOOLWINDOW, TOPMOST) | Hayır, geri yükseltme | Çalışıyor; yeni foreground kancası ile ~50 ms |
| Native Win32 katmanlı pencere | **Hayır**, aynı katman | Çizimi baştan yazmak gerekir (renk, ikon, animasyon, DPI), regresyon riski yüksek. Uygulama zaten WPF yüklediği için RAM kazancı küçük ve ölçülmedi |
| Görev çubuğuna `SetParent` veya sahip (owner) yapma | Evet, kağıt üzerinde | Yasaklı ve kırılgan: Win11 görev çubuğu XAML, Explorer güncellemesinde bozulur |
| Explorer'a DLL enjekte etme, DeskBand | Evet | Win11'de destek yok, enjeksiyon yasaklı |
| UIAccess (imzalı, güvenli konumda) | Kısmen | Kod imzası ve Program Files gerekir, Portable/kullanıcı bazlı kurulumla uyumsuz, Task View'ın üstüne yine çıkamaz |
| Sürekli Topmost / sık zamanlayıcı | Hayır | Reddedildi |

## Kaçınılabilir olabilecek tek neden (doğrulanmadı)
Panel **etkin pencereyken** gizlenirse (`click outside` veya `auto-close`, çünkü göstergeye tıklama panelin etkinliğini almaz) Windows etkinliği z-order'daki sonraki pencereye, yani topmost görev çubuğuna verebilir. Bu durumda görev çubuğu etkinleşir ve gösterge yanıp söner. Yeni log satırı `Taskbar panel hiding: reason=…, panelIsActive=…` ile ardından gelen `Taskbar foreground changed: class=Shell_TrayWnd` bunu doğrulayacak ya da çürütecek.
Doğrulanırsa seçenekler: (a) panele `WS_EX_NOACTIVATE` verip etkinleşmeden göstermek (klavye ve odak davranışı değişir, ana panel tasarım/davranış riski), (b) odağı başka pencereye vermek (yasak). İkisi de **onayınızı** bekler.

## RAM
Ölçülmedi. Statik okumada ikon (`DestroyIcon` doğru) ve fırça (dondurulmuş) sızıntısı görülmedi. Deneysel GC/PGO ayarları geri alındı. `Memory:` satırları artık göstergenin açık/kapalı ve panelin canlı/serbest olduğu anları işaretliyor.

## v0.1.4 gerçek Windows testi sonrası
- Göstergeye tıklayınca yanıp sönme bitti. Foreground olayında hemen yapılan ilk kontrol ve kısa takip kontrolleri işe yaradı.
- Tray ikonuna tıklayınca yanıp sönme sürüyor: tray ikonu görev çubuğunun kendisi, tıklayınca Explorer görev çubuğunu etkinleştirir ve üste alır. Göstergeye tıklamada böyle bir etkinleşme yok; bu yüzden aynı mekanizma tray ikonuna **uygulanamaz**. Yapılabilen tek şey tepkiyi kısaltmak: v0.1.5'te foreground olayından sonra ~130 ms boyunca kare başına bir kontrol.
- Alt+Tab/Win+Tab: strip hiçbir geçiş sırasında gizlenmiyor (`Hide` yok), yalnızca dokunulmuyor. Geçiş bitince foreground olayı kareli kontrolleri ve tarama patlamasını başlatır.

## v0.1.5 gerçek Windows testi (log)
- Tray tıklamalarında göstergenin geri yükseltilmesi `msSinceForegroundChange` ile: 27 kez 0 ms, 12 kez 15-32 ms. Yani çoğu durumda görev çubuğu zaten üstteydi ve ön plan olayının içinde geri alındı. Kalan birkaç yükseltme (172 ms - 5,7 sn) ön plan olayı olmadan, Explorer'ın kendi kararıyla oluştu; bunları olay olmadan yakalamanın ucuz bir yolu yok.
- Çözünürlük geçişleri (1920x1080 ↔ 1280x960): gecikmenin nedeni kodda. Geçiş sırasında ilk tarama yarı kurulmuş bir yerleşim döndürüyordu ("no room", anchor 885 sonra 857; dönüşte anchor 1497 sonra 1525), sonraki taramalar başarısız olunca 4-8 sn geri çekilme başlıyordu.

## v0.1.6 sonrası: tray ikonu yanıp sönmesi, son değerlendirme
Zincir: tray ikonuna tıklama → Explorer görev çubuğunu etkinleştirir ve üstte konumlandırır (çekirdekte, tıklamanın kendisinin sonucu) → ön plan olayı bize ulaşır → biz geri yükseltiriz. Göstergenin kapalı kaldığı süre, olay ile geri yükseltme arasındaki süredir; bir DWM karesi (~16 ms) bu aralığa denk gelirse bir kare yanıp söner. Logda `msSinceForegroundChange` 27 kez 0 ms, 12 kez 15-32 ms idi.

Değerlendirilen ve **uygulanmayan** yollar:
- Tıklamadan önce davranmak için düşük seviye fare kancası (`WH_MOUSE_LL`): her fare hareketinde çalışır, CPU maliyeti ve izleme/antivirüs şüphesi; sürekli kanca yasağıyla çelişir.
- `EVENT_SYSTEM_CAPTURESTART`: yakalama, etkinleşmeden sonra gelir; daha erken sinyal vermez (doğrulanmadı).
- Görev çubuğuna sahip/ebeveyn yapmak, enjeksiyon, UIAccess: yasaklı, kırılgan ya da kod imzası gerektirir.

Uygulanan tek şey: geri yükseltmeyi olayın ilk işi yapmak (`RaiseIfBehindNow`). Önceden günlük yazımı ve tam `Place()` hesabından sonra yapılıyordu. Etki ölçülmedi; yanıp sönmenin tamamen biteceği garanti edilmez. Desteklenen API'lerle tamamen önlemek mümkün görünmüyor.

## v0.1.7 testi: art arda tray tıklaması ve çekişme koruması
Her tıklama birkaç meşru yükseltme üretir (hızlı yol, kare kontrolleri, panel göster/gizle). Eski politika hepsini aynı sayıyordu (10 / 10 sn, sonra 4 sn duraklama), bu yüzden 7-10 tıklama gerçek bir çekişme olmadan korumayı tetikliyordu. Ayrım: gerçek çekişmede göstergenin yükseltmesi ön plan penceresini değiştirmez, yani yükseltmenin yanında bir ön plan/panel olayı yoktur. v0.1.8'de "olaya bağlı" (olaydan sonra 1,5 sn içinde; üst sınır 60 / 10 sn, 1 sn duraklama) ve "açıklanamayan" (sıkı sınır 10 / 10 sn, 4 sn duraklama) yükseltmeler ayrı sayılır; biri diğerini engellemez.

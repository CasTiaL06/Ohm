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
**v0.2.7'de ölçüldü ve düzeltildi (24 Aralık 2026).** Gösterge açıkken 2 saniyede bir yapılan tarama her seferinde bellek bırakıyordu. Gerçek kullanımda Ohm 10 saatte 209 MB'tan 336 MB'a çıktı. Yönetilen bellek ve tanıtıcı sayısı bu sırada sabitti, yani artış UI Automation'ın kendi belleğindeydi. Gezgin'deki artışın çoğu ancak Ohm kapanınca geri geliyordu.

| Tarama başına kalan (ısınmadan sonra) | Ohm | Windows Gezgini |
|---|---|---|
| Önce | 5-6 KB | 20-29 KB |
| Sonra (art arda 1.600 tarama, yaklaşık bir saatlik kullanım) | 0 | 0 |

Neden: `FindAll` canlı öğeler döndürüyordu ve görev çubuğunun öğesi her taramada `FromHandle` ile yeniden isteniyordu. Artık yalnızca gereken üç değer isteniyor (`AutomationElementMode.None`) ve görev çubuğunun öğesi saklanıyor. Çubuk değişince, tarama hata verince ya da hiç düğme görünmeyince yeniden isteniyor. Çubuktaki değişiklikler görülmeye devam ediyor: bir program açılıp kapanınca sayı 21, 22, 21 oldu. **Ölçülmedi:** bütün bir gün.

Statik okumada ikon (`DestroyIcon` doğru) ve fırça (dondurulmuş) sızıntısı görülmedi. Deneysel GC/PGO ayarları geri alındı. `Memory:` satırları artık göstergenin açık/kapalı ve panelin canlı/serbest olduğu anları işaretliyor.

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

## v0.2.7: ayrı nöbetçi iş parçacığı (`TaskbarStripGuard`)
İki gecikme kaynağı koddan bulundu:
- `TaskbarRaisePolicy` her yükseltmeden sonra 120 ms bekletiyordu. Explorer tek tıklamada görev çubuğunu iki kez öne alırsa gösterge ikinci seferde bu süre boyunca kapalı kalıyordu. Bekleme artık yalnızca olaya bağlı olmayan yükseltmelerde var. Üst sınırlar (60 / 10 sn ve 10 / 10 sn) aynı.
- Kontrol arayüz iş parçacığındaydı. Panel çizilirken ya da tarama sonucu işlenirken olay sırada bekliyordu.

Nöbetçi, Explorer işleminin `EVENT_OBJECT_REORDER` olayını (yalnızca masaüstünün doğrudan alt pencereleri) ve `EVENT_SYSTEM_FOREGROUND` olayını dinler. Enjeksiyon, zamanlayıcı ya da sürekli yoklama yoktur; olay yokken uyur. Kurallar aynıdır: tam ekranda, Görev Görünümü'nde, önizlemelerde ve cloak sırasında dokunmaz.

Ölçüm (görev çubuğu yerine deneme penceresi, her satır 150 tekrar, 22 Aralık 2026). Süre: pencerenin öne geçmesinden göstergenin yeniden üstte olmasına kadar.

| Arayüz | Olay arayüzde dinlenirse (ortanca / %95) | Nöbetçi (ortanca / %95) |
|---|---|---|
| Boşta | 0,06 / 0,10 ms | 0,11 / 0,20 ms |
| 8 ms'lik işler | 7,24 / 7,53 ms | 0,11 / 0,21 ms |
| 40 ms'lik işler | 19,30 / 39,49 ms | 0,18 / 39,46 ms |

Sınırlar: arayüz uzun süre kilitliyse nöbetçi de ara sıra onu bekler (son satırın %95 değeri). Bir ekran karesi tam bu aralığa denk gelirse kısa bir yanıp sönme hâlâ olabilir. Tanılama açıkken `Taskbar guard raise: noticed by z-order | foreground` satırı her yükseltmeyi gösterir.

**Gerçek kullanımda doğrulandı (22-24 Aralık 2026 günlüğü):** Explorer gerçek görev çubuğunda `EVENT_OBJECT_REORDER` üretiyor. 165 yükseltmenin 165'i `z-order` ile fark edildi, hata yok. Geri yükseltme çağrısının süresi: ortanca 2,2 ms, %95 4,2 ms, en uzun 11,3 ms. Aynı sürede eski hızlı yol 7 kez daha görev çubuğunu göstergenin üstünde buldu. **Hâlâ ölçülmedi:** Explorer'ın öne geçmesi ile olayın bize ulaşması arasındaki süre ve göze görünen yanıp sönme.

## Tray simgesi taşınırken kaybolma (25 Aralık 2026)
Gizli simgeler menüsünde simge taşınırken Explorer görev çubuğunu art arda öne alıyor (günlükte aynı saniyede 46 yükseltme). İki sınır da doluyordu: olaya bağlı 60 / 10 sn, taşıma 1,5 sn'yi geçince 10 / 10 sn. Gösterge duraklama boyunca kapalı kalıyordu. Bu, sayılardan ve koddan çıkarıldı; duraklamalar nöbetçide günlüğe yazılmıyordu.

İlk çözüm (test8-test11) her yükseltmeye karşılık veriyordu. Gerçek taşımada (26 Aralık) 16 saniyede 1700 yükseltme oldu: gösterge görünür kaldı ama hızlı titredi. Kullanıcının kararıyla (test12) artık taşıma başına yalnızca 3 yükseltme yapılıyor, sonra gösterge taşıma bitene kadar görev çubuğunun altında kalıyor. Tıklama 1-2 yükseltme yapar, etkilenmez. Düğme bırakıldıktan 0,3 sn sonra geri geliyor; nöbetçi bunu 30 ms'de bir bakarak fark ediyor. Günlük satırı: `Taskbar guard: N raises while a mouse button was held…, strip hidden=X ms`.

Deneme penceresiyle: 300 öne geçmede 3 yükseltme, bırakınca 381 ms sonra geri geldi. **Gerçek taşımada test12 henüz denenmedi.**

## Başlat menüsü ve hızlı ayarlar açıkken görünmeme (ölçüldü, 22 Aralık 2026)
Göstergenin bölgesi ekrandan piksel piksel okundu; `GetWindowBand` yalnızca bu denemede kullanıldı, uygulamada yok.

| Durum | Göstergenin pikselleri | Görev çubuğunun katmanı | Göstergenin katmanı |
|---|---|---|---|
| Normal | 558 | 1 | 1 |
| Başlat menüsü açık | **0** | **6** | 1 |
| Hızlı ayarlar, simgeye fareyle tıklanarak | **0** | ölçülmedi | ölçülmedi |
| Hızlı ayarlar, Win+A (görev çubuğu zaten ön plandayken) | 558 | 1 | 1 |
| Bildirimler, Win+N (görev çubuğu zaten ön plandayken) | 558 | 1 | 1 |

Windows görev çubuğunu bazı menülerde normal programların çıkamadığı bir katmana taşıyor. `GetWindow(GW_HWNDPREV)` bu sırada "gösterge üstte" diyor, yani `taskbarAboveStrip=False` göstergenin göründüğünü **kanıtlamaz**. Nöbetçi bunu çözemez. Menü kapanınca gösterge kendiliğinden geri geliyor.
Denenmeyen tek yol, göstergeyi görev çubuğuna sahip (owner) yapmak; yukarıdaki tabloda yasaklı ve kırılgan olarak duruyor, proje sahibinin kararı gerekir.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using BatteryTray.Interop;
using BatteryTray.Ui;

namespace OhmHidWatch;

/// <summary>
/// Pasif HID kaydedici. Cihaza HICBIR sey yazmaz: yalnizca zaten akan giris raporlarini dinler.
///  - Her DEGISEN rapor milisaniye damgasiyla kaydedilir (ayni rapor tekrarlari sayilir).
///  - Windows'un cihaz gelis/gidis bildirimleri kaydedilir (yalnizca VID:PID ve arayuz no).
///  - Seri numarasi, cihaz yolu, bilgisayar adi, kullanici adi KAYDEDILMEZ.
///  - Fare/klavye koleksiyonlari acilmaz (uygulamadaki ayni koruma).
///  - 1 / 2 / 3 tuslari zaman cizelgesine "kablo takildi / cikarildi / not" isareti koyar.
/// </summary>
internal static class Program
{
    private const int MaxHandles = 24;
    private const int MaxTimelineLines = 50_000;

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly ConcurrentQueue<string> Pending = new();
    private static readonly List<string> Timeline = new();
    private static HashSet<string> _filter = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> Companions = new(StringComparer.OrdinalIgnoreCase);   // same vendor, other PID, appeared during the run
    private static long _rescanAt;
    private static int _otherDeviceEvents;
    private static int _timelineDropped;

    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch (IOException) { }

        int seconds = 180;
        string only = "1038:2232";
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i].ToLowerInvariant();
            if (arg is "-h" or "--help" or "/?") { Console.WriteLine(Usage); return 0; }
            if (arg == "--seconds" && i + 1 < args.Length && int.TryParse(args[++i], out int s)) seconds = Math.Clamp(s, 10, 900);
            else if (arg == "--only" && i + 1 < args.Length) only = args[++i];
        }
        _filter = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => v.Replace("-", ":").ToUpperInvariant()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_filter.Count == 0 || _filter.Any(v => !Regex.IsMatch(v, "^[0-9A-F]{4}:[0-9A-F]{4}$")))
        {
            Console.WriteLine("Hatali --only degeri. Ornek: --only 1038:2232");
            return 2;
        }

        DateTime startedLocal = DateTime.Now;
        Console.WriteLine("Ohm HID dinleme araci - yalnizca dinler, cihaza hicbir sey gondermez.");
        Console.WriteLine($"Hedef cihaz (VID:PID): {string.Join(", ", _filter)}   Sure: {seconds} sn");
        Console.WriteLine();
        Console.WriteLine("NASIL KULLANILIR:");
        Console.WriteLine("  1) Kulaklik acik ve USB alici takili iken bekleyin.");
        Console.WriteLine("  2) Sarj kablosunu TAKIN ve hemen klavyede 1 tusuna basin.");
        Console.WriteLine("  3) 10-15 sn bekleyin. Kabloyu CIKARIN ve hemen 2 tusuna basin.");
        Console.WriteLine("  4) 10-15 sn bekleyin. Bir kez daha takip cikarin (1 ve 2).");
        Console.WriteLine("  5) Kulakligi KAPATIN ve 4 tusuna basin; 10-15 sn sonra ACIN ve 5 tusuna basin. Bir kez daha tekrarlayin.");
        Console.WriteLine("  6) Sure bitince rapor dosyasi kaydedilir. (Not eklemek icin 3 tusu.)");
        Console.WriteLine();

        // Windows cihaz olaylari (gizli pencere + kendi mesaj dongusu).
        Dispatcher? dispatcher = null;
        DeviceWatch? watch = null;
        using var ready = new ManualResetEventSlim();
        var watchThread = new Thread(() =>
        {
            try
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                watch = new DeviceWatch();
                watch.HidChanged += OnHidChanged;
                watch.DevicesChanged += () => Log("OLAY", "Windows: cihaz agaci degisti");
            }
            catch (Exception ex) { Log("UYARI", $"Windows cihaz olaylari dinlenemedi: {ex.GetType().Name}"); }
            finally { ready.Set(); }
            if (watch is not null) Dispatcher.Run();
        }) { IsBackground = true, Name = "DeviceWatch" };
        watchThread.SetApartmentState(ApartmentState.STA);
        watchThread.Start();
        ready.Wait(3000);

        var readers = new List<(HidPassiveReader Reader, Capture Capture)>();
        var all = new List<Capture>();
        var collectionsNote = new List<string>();
        OpenNew(readers, all, collectionsNote);
        if (readers.Count == 0)
            Console.WriteLine("UYARI: Dinlenecek uygun HID koleksiyonu bulunamadi (cihaz takili mi, VID:PID dogru mu?). Yine de olaylar kaydedilecek.");

        long startMs = Clock.ElapsedMilliseconds, nextStatus = 10_000;
        while (Clock.ElapsedMilliseconds - startMs < seconds * 1000L)
        {
            PollKeys();
            Drain();
            if (_rescanAt != 0 && Clock.ElapsedMilliseconds >= _rescanAt)
            {
                _rescanAt = 0;
                DropLost(readers);
                OpenNew(readers, all, collectionsNote);
            }
            long elapsed = Clock.ElapsedMilliseconds - startMs;
            if (elapsed >= nextStatus)
            {
                nextStatus += 10_000;
                Console.WriteLine($"  [{elapsed / 1000,3}/{seconds} sn] kaydedilen degisen rapor: {all.Sum(c => c.Changed)}");
            }
            Thread.Sleep(25);
        }

        foreach (var (reader, _) in readers)
        {
            try { reader.Dispose(); } catch (Exception) { }
        }
        foreach (var capture in all) capture.FlushRepeats();
        try { dispatcher?.Invoke(() => watch?.Dispose()); dispatcher?.InvokeShutdown(); } catch (Exception) { }
        Drain();

        string path = WriteReport(startedLocal, seconds, all, collectionsNote);
        Console.WriteLine();
        Console.WriteLine($"Rapor kaydedildi: {path}");
        Console.WriteLine("Bu TXT dosyasini gonderebilirsiniz. Seri numarasi, cihaz yolu ve bilgisayar adi icermez.");
        Console.WriteLine("Kapatmak icin Enter'a basin.");
        try { Console.ReadLine(); } catch (IOException) { }
        return 0;
    }

    private const string Usage = """
        OhmHidWatch.exe [--seconds N] [--only VID:PID[,VID:PID]]
          --seconds N   kayit suresi, 10-900 sn (varsayilan 180)
          --only ...    dinlenecek cihaz(lar), ornek 1038:2232 (varsayilan SteelSeries Arctis Nova 5 alicisi)
        Cihaza hicbir sey yazmaz. Fare/klavye koleksiyonlarini acmaz.
        Calisirken: 1 = kablo takildi, 2 = kablo cikarildi, 3 = not,
                    4 = kulaklik kapatildi, 5 = kulaklik acildi, 6 = Ohm'da Yenile'ye basildi.
        """;

    // ------------------------------------------------------------------ zaman cizelgesi

    private static void Log(string kind, string text)
    {
        double sec = Clock.ElapsedMilliseconds / 1000.0;
        Pending.Enqueue($"+{sec,9:0.000}s  {DateTime.Now:HH:mm:ss.fff}  {kind,-7} {text}");
    }

    private static void Drain()
    {
        while (Pending.TryDequeue(out string? line))
        {
            if (Timeline.Count < MaxTimelineLines) Timeline.Add(line);
            else _timelineDropped++;
            if (!line.Contains(" RAPOR  ")) Console.WriteLine(line);   // her rapor ekrana yazilmaz; olaylar ve isaretler yazilir
        }
    }

    private static void PollKeys()
    {
        try
        {
            while (Console.KeyAvailable)
            {
                switch (Console.ReadKey(true).KeyChar)
                {
                    case '1': Log("ISARET", ">>> KABLO TAKILDI"); break;
                    case '2': Log("ISARET", ">>> KABLO CIKARILDI"); break;
                    case '3': Log("ISARET", ">>> NOT"); break;
                    case '4': Log("ISARET", ">>> KULAKLIK KAPATILDI"); break;
                    case '5': Log("ISARET", ">>> KULAKLIK ACILDI"); break;
                    case '6': Log("ISARET", ">>> OHM'DA YENILE'YE BASILDI"); break;
                }
            }
        }
        catch (InvalidOperationException) { }   // girdi yonlendirilmis: tus isareti yok
    }

    // ------------------------------------------------------------------ Windows cihaz olaylari

    private static readonly Regex IdPattern = new(@"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})(?:&mi_([0-9a-f]{2}))?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static void OnHidChanged(string path, bool arrived)
    {
        // Yol seri numarasi icerebilir: yalnizca VID, PID ve arayuz numarasi alinir, yolun kendisi atilir.
        var m = IdPattern.Match(path);
        string id = m.Success ? $"{m.Groups[1].Value}:{m.Groups[2].Value}".ToUpperInvariant() : "";
        string mi = m.Success && m.Groups[3].Success ? $" arayuz={m.Groups[3].Value.ToUpperInvariant()}" : "";
        if (m.Success && _filter.Contains(id))
        {
            Log("AYGIT", $"HID koleksiyonu {(arrived ? "GELDI" : "GITTI")}: {id}{mi}");
            if (arrived) _rescanAt = Clock.ElapsedMilliseconds + 600;   // yeni arayuzleri dinlemeye al
        }
        else if (m.Success && _filter.Any(f => f.StartsWith(id[..4], StringComparison.OrdinalIgnoreCase)))
        {
            // Ayni uretici, baska PID: kablo takinca beliren yardimci cihaz olabilir. Yalnizca VID:PID ve arayuz kaydedilir.
            Log("AYGIT+", $"AYNI URETICI, baska cihaz {(arrived ? "GELDI" : "GITTI")}: {id}{mi}");
            if (arrived)
            {
                Companions.TryAdd(id, 0);
                _rescanAt = Clock.ElapsedMilliseconds + 600;
            }
        }
        else Interlocked.Increment(ref _otherDeviceEvents);
    }

    // ------------------------------------------------------------------ dinleme

    private static void OpenNew(List<(HidPassiveReader Reader, Capture Capture)> readers, List<Capture> all, List<string> note)
    {
        foreach (var col in HidInventory.Scan())
        {
            if (!_filter.Contains(col.HardwareId) && !Companions.ContainsKey(col.HardwareId)) continue;
            if (HidInventory.IsSystemReserved(col.UsagePage, col.Usage) || col.InputLen <= 0) continue;
            if (readers.Any(r => string.Equals(r.Reader.Path, col.Path, StringComparison.OrdinalIgnoreCase)) || HidPassiveReader.IsOpen(col.Path)) continue;
            if (readers.Count >= MaxHandles) break;

            var capture = new Capture(all.Count + 1, col);
            var reader = HidPassiveReader.Open(col, capture.Add);
            if (reader is null)
            {
                Log("UYARI", $"#{capture.Index} {capture.Label} acilamadi (baska program kullaniyor olabilir)");
                continue;
            }
            readers.Add((reader, capture));
            all.Add(capture);
            note.Add($"#{capture.Index}  {col.HardwareId}  sayfa/kullanim={col.UsagePage:X4}/{col.Usage:X2}  giris={col.InputLen} bayt  cikis={col.OutputLen}  ozellik={col.FeatureLen}  \"{col.Product}\" / {col.Manufacturer}");
            Log("ACILDI", $"#{capture.Index} {capture.Label} giris={col.InputLen} bayt");
        }
    }

    private static void DropLost(List<(HidPassiveReader Reader, Capture Capture)> readers)
    {
        for (int i = readers.Count - 1; i >= 0; i--)
        {
            if (!readers[i].Reader.DeviceLost) continue;
            Log("KAPANDI", $"#{readers[i].Capture.Index} {readers[i].Capture.Label}: cihaz gitti/handle kapandi");
            try { readers[i].Reader.Dispose(); } catch (Exception) { }
            readers[i].Capture.FlushRepeats();
            readers.RemoveAt(i);
        }
    }

    private sealed class Capture
    {
        private readonly object _gate = new();
        private byte[]? _last;
        private int _repeats;
        private readonly SortedDictionary<int, SortedSet<byte>> _values = new();

        public Capture(int index, HidCollection col)
        {
            Index = index;
            Label = $"{col.UsagePage:X4}/{col.Usage:X2}";
        }

        public int Index { get; }
        public string Label { get; }
        public int Total { get; private set; }
        public int Changed { get; private set; }
        public int Repeated { get; private set; }

        public void Add(byte[] report)
        {
            lock (_gate)
            {
                Total++;
                if (_last is not null && report.AsSpan().SequenceEqual(_last))
                {
                    _repeats++;
                    Repeated++;
                    return;
                }
                FlushRepeatsLocked();
                _last = (byte[])report.Clone();
                Changed++;
                for (int i = 0; i < report.Length; i++)
                {
                    if (!_values.TryGetValue(i, out var set)) _values[i] = set = new SortedSet<byte>();
                    if (set.Count < 16) set.Add(report[i]);
                }
                Log("RAPOR", $"#{Index} {Label} kimlik=0x{report[0]:X2} uzunluk={report.Length}  {BitConverter.ToString(report).Replace('-', ' ')}");
            }
        }

        public void FlushRepeats()
        {
            lock (_gate) FlushRepeatsLocked();
        }

        private void FlushRepeatsLocked()
        {
            if (_repeats > 0) Log("TEKRAR", $"#{Index} {Label}: bir onceki rapor {_repeats} kez daha ayni geldi");
            _repeats = 0;
        }

        public IEnumerable<string> ChangingBytes()
        {
            lock (_gate)
            {
                foreach (var (index, set) in _values)
                {
                    if (set.Count < 2) continue;
                    string values = string.Join(" ", set.Select(b => b.ToString("X2")));
                    yield return $"      bayt[{index}] {(set.Count >= 16 ? "16+ farkli deger: " : "")}{values}";
                }
            }
        }
    }

    // ------------------------------------------------------------------ rapor

    private static string WriteReport(DateTime started, int seconds, List<Capture> all, List<string> collections)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Ohm HID dinleme raporu");
        sb.AppendLine($"Arac surumu: 1.1.0   Baslangic: {started:yyyy-MM-dd HH:mm:ss}   Sure: {seconds} sn   Windows: {Environment.OSVersion.Version}");
        sb.AppendLine($"Hedef (VID:PID): {string.Join(", ", _filter)}");
        sb.AppendLine("Gizlilik: cihaza hicbir sey yazilmadi. Seri numarasi, cihaz yolu, bilgisayar adi ve kullanici adi kaydedilmedi.");
        sb.AppendLine("Zaman: +saniye = aracin baslamasindan beri; yanindaki saat yerel saattir (milisaniye).");
        sb.AppendLine();
        sb.AppendLine("== Dinlenen koleksiyonlar ==");
        if (collections.Count == 0) sb.AppendLine("  (hicbiri acilamadi)");
        foreach (string c in collections) sb.AppendLine("  " + c);
        sb.AppendLine();
        sb.AppendLine("== Ozet ==");
        foreach (var c in all)
        {
            sb.AppendLine($"  #{c.Index} {c.Label}: toplam {c.Total} rapor, {c.Changed} degisen, {c.Repeated} tekrar");
            foreach (string line in c.ChangingBytes()) sb.AppendLine(line);
        }
        sb.AppendLine($"  Hedef disi cihaz olaylari (ayrintisi kaydedilmedi): {_otherDeviceEvents}");
        sb.AppendLine();
        sb.AppendLine("== Zaman cizelgesi ==");
        foreach (string line in Timeline) sb.AppendLine(line);
        if (_timelineDropped > 0) sb.AppendLine($"  ... {_timelineDropped} satir daha vardi, sinira ({MaxTimelineLines}) takildi.");

        string name = $"Ohm-HidWatch-{started:yyyyMMdd-HHmmss}.txt";
        foreach (string? dir in new[] { Path.GetDirectoryName(Environment.ProcessPath), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.GetTempPath() })
        {
            if (string.IsNullOrEmpty(dir)) continue;
            try
            {
                string full = Path.Combine(dir, name);
                File.WriteAllText(full, sb.ToString(), new UTF8Encoding(true));
                return full;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return "(dosya yazilamadi)";
    }
}

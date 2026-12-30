using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// One passive handle on the collection where a device announces charging by itself. Reuses HidPassiveReader (read only,
/// refuses mouse/keyboard collections). The parser says what a report announces, or null (not understood: ignored).
/// </summary>
internal interface IReportSource : IDisposable
{
    bool DeviceLost { get; }
}

/// <summary>The real thing: a read-only HidPassiveReader.</summary>
internal sealed class PassiveReaderSource : IReportSource
{
    private readonly HidPassiveReader _reader;

    private PassiveReaderSource(HidPassiveReader reader) => _reader = reader;

    public bool DeviceLost => _reader.DeviceLost;

    public void Dispose() => _reader.Dispose();

    public static IReportSource? Open(HidCollection collection, Action<byte[]> onReport) =>
        HidPassiveReader.Open(collection, onReport) is { } reader ? new PassiveReaderSource(reader) : null;
}

internal sealed class ChargeEventListener
{
    private readonly Func<HidCollection, bool> _pick;
    private readonly Func<byte[], Announcement?> _parse;
    private readonly Func<HidCollection, Action<byte[]>, IReportSource?> _open;
    private readonly Func<string, bool> _isOpen;
    private readonly object _gate = new();
    private IReportSource? _reader;
    private ChargeEvent? _charge;
    private LevelEvent? _level;
    private PowerEvent? _power;
    private DateTime? _lastHeardUtc;
    private Announcement _lastAnnounced;
    private DateTime _lastRaisedUtc;

    /// <summary>The same report again within this time needs no second repaint.</summary>
    private static readonly TimeSpan RepeatGap = TimeSpan.FromSeconds(1);

    /// <summary>Right after switching on the device repeats its charging state; that is not somebody touching the cable.</summary>
    private static readonly TimeSpan PowerOnBurst = TimeSpan.FromSeconds(2);

    public ChargeEventListener(Func<HidCollection, bool> pick, Func<byte[], Announcement?> parse,
        Func<HidCollection, Action<byte[]>, IReportSource?>? open = null, Func<string, bool>? isOpen = null)
    {
        _pick = pick;
        _parse = parse;
        _open = open ?? ((collection, onReport) => PassiveReaderSource.Open(collection, onReport));
        _isOpen = isOpen ?? (path => HidPassiveReader.IsOpen(path));
    }

    public event Action? Changed;

    public bool IsListening
    {
        get { lock (_gate) return _reader is { DeviceLost: false }; }
    }

    /// <summary>When the last cable announcement arrived; unlike <see cref="Latest"/> it survives a lost device.</summary>
    public DateTime? LastHeardUtc
    {
        get { lock (_gate) return _lastHeardUtc; }
    }

    public ChargeEvent? Latest
    {
        get { lock (_gate) return _charge; }
    }

    /// <summary>Everything heard since the listener opened, or null when nothing was.</summary>
    public DeviceAnnouncements? Announced
    {
        get
        {
            lock (_gate)
                return _charge is null && _level is null && _power is null ? null : new DeviceAnnouncements(_charge, _level, _power);
        }
    }

    private void Forget()
    {
        _charge = null;
        _level = null;
        _power = null;
        _lastAnnounced = default;
    }

    public void Ensure(IReadOnlyList<HidCollection> collections)
    {
        IReportSource? lost = null;
        lock (_gate)
        {
            if (_reader is { DeviceLost: true })
            {
                lost = _reader;
                _reader = null;
                Forget();   // after a disconnect the last announcement says nothing about now
            }
        }
        lost?.Dispose();

        lock (_gate)
        {
            if (_reader is not null) return;
            foreach (var collection in collections)
            {
                if (!_pick(collection) || HidInventory.IsSystemReserved(collection.UsagePage, collection.Usage) || collection.InputLen <= 0) continue;
                if (_isOpen(collection.Path)) continue;
                var reader = _open(collection, Feed);
                if (reader is null) continue;
                _reader = reader;
                return;
            }
        }
    }

    public void Stop()
    {
        IReportSource? reader;
        lock (_gate)
        {
            reader = _reader;
            _reader = null;
            Forget();
        }
        reader?.Dispose();   // outside the lock: the reader thread may be waiting for it in Feed
    }

    /// <summary>Called by the reader thread for every report (also by tests).</summary>
    internal void Feed(byte[] report)
    {
        Announcement? parsed;
        try { parsed = _parse(report); }
        catch (IndexOutOfRangeException) { return; }
        if (parsed is not { } heard) return;
        lock (_gate)
        {
            // The time always moves, even for a repeated value: a real read may have said something else in between.
            var now = DateTime.UtcNow;
            if (heard.On is { } on) _power = new PowerEvent(on, now);
            if (heard.Percent is { } percent) _level = new LevelEvent(percent, now);
            if (heard.Charging is { } charging)
            {
                _charge = new ChargeEvent(charging, now);
                if (_power is not { On: true } switchedOn || now - switchedOn.SinceUtc > PowerOnBurst) _lastHeardUtc = now;
            }
            // Not for on/off: its time just moved, so the look after PowerSettle below has to move with it.
            if (_lastAnnounced == heard && heard.On is null && now - _lastRaisedUtc < RepeatGap) return;
            _lastAnnounced = heard;
            _lastRaisedUtc = now;
        }
        Changed?.Invoke();
        // A power change is only applied once it settled: look once more then (one shot, not a loop).
        if (heard.On is not null)
            Task.Delay(AnnouncementOverlay.PowerSettle + TimeSpan.FromMilliseconds(100)).ContinueWith(_ => Changed?.Invoke(), TaskScheduler.Default);
    }
}

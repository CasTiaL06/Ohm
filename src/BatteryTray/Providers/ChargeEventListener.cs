using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// One passive handle on the collection where a device announces charging by itself. Reuses HidPassiveReader (read only,
/// refuses mouse/keyboard collections). The parser says "charging", "not charging" or null (not understood: ignored).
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
    private readonly Func<byte[], bool?> _parse;
    private readonly Func<HidCollection, Action<byte[]>, IReportSource?> _open;
    private readonly Func<string, bool> _isOpen;
    private readonly object _gate = new();
    private IReportSource? _reader;
    private bool? _charging;
    private DateTime _sinceUtc;
    private DateTime? _lastHeardUtc;

    public ChargeEventListener(Func<HidCollection, bool> pick, Func<byte[], bool?> parse,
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

    /// <summary>When the last recognised announcement arrived; unlike <see cref="Latest"/> it survives a lost device.</summary>
    public DateTime? LastHeardUtc
    {
        get { lock (_gate) return _lastHeardUtc; }
    }

    public ChargeEvent? Latest
    {
        get { lock (_gate) return _charging is { } charging ? new ChargeEvent(charging, _sinceUtc) : null; }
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
                _charging = null;   // after a disconnect the last announcement says nothing about now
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
            _charging = null;
        }
        reader?.Dispose();   // outside the lock: the reader thread may be waiting for it in Feed
    }

    /// <summary>Called by the reader thread for every report (also by tests).</summary>
    internal void Feed(byte[] report)
    {
        bool? charging;
        try { charging = _parse(report); }
        catch (IndexOutOfRangeException) { return; }
        if (charging is null) return;
        lock (_gate)
        {
            if (_charging == charging) return;
            _charging = charging;
            _sinceUtc = DateTime.UtcNow;
            _lastHeardUtc = _sinceUtc;
        }
        Changed?.Invoke();
    }
}

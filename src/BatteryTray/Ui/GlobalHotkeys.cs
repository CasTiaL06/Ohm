using System.Runtime.InteropServices;
using System.Windows.Interop;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal sealed class GlobalHotkeys(Action showPanel, Action refresh) : IDisposable
{
    private readonly Dictionary<int, (string Text, bool Registered)> _registrations = new();
    private HwndSource? _source;

    public string? Apply(string? panel, string? refreshKey)
    {
        // Release both changed registrations before assigning either replacement. This permits swapping two shortcuts.
        bool changed = ReleaseChanged(1, panel) | ReleaseChanged(2, refreshKey);
        if (changed)
        {
            foreach (var (id, entry) in _registrations)
                if (!entry.Registered) _registrations.Remove(id);
        }
        string? panelError = Update(1, panel);
        string? refreshError = Update(2, refreshKey);
        return panelError is not null && refreshError is not null ? $"{panelError} · {refreshError}" : panelError ?? refreshError;
    }

    private bool ReleaseChanged(int id, string? text)
    {
        if (!_registrations.TryGetValue(id, out var current) ||
            string.Equals(current.Text, text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) return false;
        if (current.Registered && _source is not null) UnregisterHotKey(_source.Handle, id);
        _registrations.Remove(id);
        return true;
    }

    private string? Update(int id, string? text)
    {
        string value = text?.Trim() ?? "";
        if (_registrations.TryGetValue(id, out var current) && string.Equals(current.Text, value, StringComparison.OrdinalIgnoreCase))
            return current.Registered || value.Length == 0 ? null : Error(value);
        if (value.Length == 0)
        {
            _registrations.Remove(id);
            return null;
        }
        bool registered = false;
        if (Hotkey.TryParse(value, out var key))
        {
            registered = RegisterHotKey(Source().Handle, id, key.Modifiers | 0x4000, key.Key);
            if (!registered) Log.Write($"RegisterHotKey [{id}]: Win32 error {Marshal.GetLastWin32Error()}.");
        }
        _registrations[id] = (value, registered);
        return registered ? null : Error(value);
    }

    private string Error(string shortcut) => $"{shortcut} · {L.T("Shortcut unavailable or already in use", "Shortcut unavailable or already in use")}";

    private HwndSource Source()
    {
        if (_source is not null) return _source;
        _source = new HwndSource(new HwndSourceParameters("OhmHotkeys") { ParentWindow = new IntPtr(-3) });
        _source.AddHook(HandleMessage);
        return _source;
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr id, IntPtr value, ref bool handled)
    {
        if (message != 0x0312) return IntPtr.Zero;
        if (id.ToInt32() == 1) showPanel();
        else if (id.ToInt32() == 2) refresh();
        handled = true;
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source is not { } source) return;
        foreach (var (id, entry) in _registrations)
            if (entry.Registered) UnregisterHotKey(source.Handle, id);
        source.Dispose();
        _source = null;
        _registrations.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}

using System.Runtime.InteropServices;
using System.Windows.Interop;
using Lancir.App.Views;
using Lancir.Core.Services;

namespace Lancir.App.Services;

/// <summary>
/// Genel kısayol tuşu Ctrl+Shift+H: oyun öndeyken bile oyun içi başarım listesi panelini açar/kapatır. Görünmez bir mesaj penceresine
/// kaydedilir; ayar kapatılınca bırakılır.
/// </summary>
public sealed class RecentAchievementsHotkey : IDisposable
{
    private const int Id = 0x4C41; // "LA"
    private const int WmHotkey = 0x0312;
    private const uint ModControl = 0x0002, ModShift = 0x0004, ModNoRepeat = 0x4000, KeyH = 0x48;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly SettingsService _settings;
    private readonly DebugLogService _log;
    private HwndSource? _source;
    private bool _registered;

    public RecentAchievementsHotkey(SettingsService settings, DebugLogService log)
    {
        _settings = settings;
        _log = log;
    }

    /// <summary>UI iş parçacığında çağrılır.</summary>
    public void Start()
    {
        _source = new HwndSource(new HwndSourceParameters("LancirHotkeys") { Width = 0, Height = 0, WindowStyle = 0 });
        _source.AddHook(Hook);
        Apply();
        _settings.SettingsChanged += () => _source?.Dispatcher.BeginInvoke(Apply);
    }

    private void Apply()
    {
        if (_source is null)
        {
            return;
        }

        var want = _settings.Load().AchievementRecentHotkey;
        if (want && !_registered)
        {
            _registered = RegisterHotKey(_source.Handle, Id, ModControl | ModShift | ModNoRepeat, KeyH);
            if (!_registered)
            {
                _log.Log("Ctrl+Shift+H kısayolu kaydedilemedi (başka bir uygulama kullanıyor olabilir).");
            }
        }
        else if (!want && _registered)
        {
            UnregisterHotKey(_source.Handle, Id);
            _registered = false;
        }
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == Id)
        {
            handled = true;
            AchievementPanel.Toggle();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source is not null)
        {
            if (_registered)
            {
                UnregisterHotKey(_source.Handle, Id);
            }

            _source.Dispose();
            _source = null;
        }
    }
}

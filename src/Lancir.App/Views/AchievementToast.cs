using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lancir.App.Services;
using Lancir.Core.Services;
using Lancir.Core.Steam;

namespace Lancir.App.Views;

/// <summary>
/// Başarım bildirimi: seçilen köşede (öndeki pencerenin monitöründe), odak çalmadan beliren küçük bir kart. Birden fazla bildirim sırayla gösterilir.
/// </summary>
public sealed class AchievementToast : Window
{
    private static readonly Queue<Func<AchievementToast>> Waiting = new();
    private static bool _showing;


    /// <summary>Global oranı bunun altındaki başarım nadir sayılır.</summary>
    private const double RareThreshold = 10;

    private static AppSettings Options =>
        (App.Services?.GetService(typeof(SettingsService)) as SettingsService)?.Load() ?? new AppSettings();

    private string _pos = "BottomRight";
    private double _scale = 1;
    private bool _soundOn = true;
    private readonly bool _rare;
    private readonly bool _completed;
    private readonly bool _progress;

    /// <summary>Ayardaki arka plan rengi + saydamlık; yazı rengi arka planın parlaklığına göre açık ya da koyu.</summary>
    internal static (Color Back, Color Text) Palette()
    {
        var o = Options;
        Color back;
        try
        {
            back = (Color)ColorConverter.ConvertFromString(string.IsNullOrWhiteSpace(o.AchievementToastBackground) ? "#181A1F" : o.AchievementToastBackground);
        }
        catch (FormatException)
        {
            back = Color.FromRgb(0x18, 0x1A, 0x1F);
        }

        back.A = (byte)Math.Round(Math.Clamp(o.AchievementToastOpacity, 40, 100) * 2.55);
        var luminance = (0.2126 * back.R + 0.7152 * back.G + 0.0722 * back.B) / 255;
        return (back, luminance > 0.6 ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White);
    }

    private static SolidColorBrush Tint(Color c, byte alpha) => new(Color.FromArgb(alpha, c.R, c.G, c.B));

    private void SetupWindow(int appId = 0)
    {
        var eff = ToastSettings.Effective(Options, appId);
        _pos = eff.Position;
        _scale = eff.Scale / 100.0;
        _soundOn = eff.Sound;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = Math.Clamp(Options.AchievementToastWidth, 260, 520) * _scale;
        Focusable = false;
        if (!string.IsNullOrWhiteSpace(Options.AchievementToastFont))
        {
            FontFamily = new FontFamily(Options.AchievementToastFont);
        }

        Opacity = 0;
        Loaded += (_, _) => Place();
        SourceInitialized += (_, _) => MakeOverlay();
    }

    private static readonly Color Gold = Color.FromRgb(0xF2, 0xB4, 0x5A);
    private static readonly Color Silver = Color.FromRgb(0xC8, 0xD0, 0xDC);
    private static readonly Color Bronze = Color.FromRgb(0xD9, 0x8A, 0x5B);
    private static readonly Color Accent = Color.FromRgb(0x6C, 0x8C, 0xFF);

    /// <summary>Nadirlik kademesi (altın ≤%5, gümüş ≤%10, bronz ≤%15) ve adı; vurgu kapalıysa ya da oran yoksa kademe yok.</summary>
    internal static (Color Color, string? Name) Tier(double? rarity)
    {
        if (!Options.AchievementRareHighlight || rarity is not { } r)
        {
            return (Accent, null);
        }

        return r <= 5 ? (Gold, Loc.T("Altın"))
            : r <= 10 ? (Silver, Loc.T("Gümüş"))
            : r <= 15 ? (Bronze, Loc.T("Bronz"))
            : (Accent, null);
    }

    /// <summary>Büyük harfe, uygulama diliyle çevirir (Türkçede i → İ, ı → I).</summary>
    private static string Upper(string text) => text.ToUpper(AppLanguage.Culture);

    /// <summary>Bir bildirim stilinin görünüm ayarları.</summary>
    private sealed record Look(
        string Id, string Name, Color? Back, Color? Fore, Color? Accent, double Radius, bool Bar, double Icon, bool Round,
        double Ring, bool Header, bool Description, bool Game, string? Font, double Border, bool Glow, bool SideSlide, double Pad,
        Color? BorderColor = null, bool Gradient = false);

    /// <summary>Seçilebilir stiller. İlk stil (Lancir) kullanıcının renk/yazı tipi ayarlarına uyar; diğerleri kendi renklerini kullanır.</summary>
    internal static readonly string[] StyleIds =
        ["Lancir", "SteamModern", "SteamOriginal", "Epic", "PlayStation", "Xbox", "Glass", "Arcade", "Slim"];

    internal static string StyleName(string id) => id switch
    {
        "SteamModern" => "Steam Modern",
        "SteamOriginal" => "Steam Original",
        "Epic" => "Epic Games",
        "PlayStation" => "PlayStation",
        "Xbox" => "Xbox",
        "Glass" => "Glass",
        "Arcade" => "Arcade",
        "Slim" => "Slim",
        _ => "Lancir",
    };

    private static Look LookFor(string? id) => id switch
    {
        "SteamModern" => new(id, "", Color.FromRgb(0x16, 0x20, 0x2D), Colors.White, Color.FromRgb(0x66, 0xC0, 0xF4),
            6, false, 56, false, 0, true, true, true, "Motiva Sans, Segoe UI", 1, false, false, 12, Color.FromRgb(0x2A, 0x47, 0x5E)),
        "SteamOriginal" => new(id, "", Color.FromRgb(0x1B, 0x28, 0x38), Colors.White, Color.FromRgb(0xC7, 0xD5, 0xE0),
            3, false, 64, false, 0, false, true, true, "Segoe UI", 1, false, false, 10, Color.FromRgb(0x3D, 0x5C, 0x78), true),
        "Epic" => new(id, "", Color.FromRgb(0x20, 0x20, 0x20), Colors.White, Colors.White,
            2, true, 52, false, 0, false, true, true, "Segoe UI", 0, false, true, 12),
        "PlayStation" => new(id, "", Color.FromRgb(0x2A, 0x2D, 0x35), Colors.White, Color.FromRgb(0x00, 0x70, 0xD1),
            22, false, 48, true, 0, true, false, true, "Segoe UI", 1, false, true, 12, Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), true),
        "Xbox" => new(id, "", Color.FromRgb(0x1E, 0x1E, 0x1E), Colors.White, Color.FromRgb(0x10, 0x7C, 0x10),
            34, false, 52, true, 3, false, false, true, "Segoe UI", 1, false, true, 12, Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
        "Glass" => new(id, "", Color.FromArgb(0xFF, 0x10, 0x14, 0x1C), Colors.White, Color.FromRgb(0xE8, 0xEE, 0xFF),
            16, false, 52, true, 1, true, true, true, "Segoe UI", 1, true, false, 12, Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
        "Arcade" => new(id, "", Colors.Black, Color.FromRgb(0x39, 0xFF, 0x14), Color.FromRgb(0x39, 0xFF, 0x14),
            0, false, 48, false, 2, true, true, true, "Consolas", 2, false, false, 12, Color.FromRgb(0x39, 0xFF, 0x14)),
        "Slim" => new(id, "", Colors.Black, Colors.White, Color.FromRgb(0x6C, 0x8C, 0xFF),
            8, true, 34, true, 0, false, false, true, "Segoe UI", 1, false, false, 7, Color.FromArgb(0x33, 0x80, 0x80, 0x80)),
        _ => new("Lancir", "", null, null, null, 12, true, 60, true, 2, true, true, true, null, 1, true, false, 12),
    };

    private Look _look = LookFor(null);

    private Border Card(UIElement child, Color back, Color accent, bool glow, bool strong)
    {
        var look = _look;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        if (look.Bar)
        {
            grid.Children.Add(new Border
            {
                Width = look.Id == "Slim" ? 4 : 5,
                Background = new SolidColorBrush(accent),
                CornerRadius = new CornerRadius(Math.Max(0, look.Radius - 1), 0, 0, Math.Max(0, look.Radius - 1)),
            });
        }

        Grid.SetColumn(child, 1);
        grid.Children.Add(child);

        Brush background = new SolidColorBrush(back);
        if (look.Gradient)
        {
            var top = Color.FromArgb(back.A, (byte)Math.Min(255, back.R + 22), (byte)Math.Min(255, back.G + 22), (byte)Math.Min(255, back.B + 24));
            var bottom = Color.FromArgb(back.A, (byte)(back.R / 2), (byte)(back.G / 2), (byte)(back.B / 2));
            background = new LinearGradientBrush(top, bottom, 90);
        }

        var edge = look.BorderColor ?? Color.FromArgb(0x33, 0x80, 0x80, 0x80);
        var thick = strong ? Math.Max(2, look.Border + 1) : look.Border;
        var radius = new CornerRadius(look.Radius);
        return new Border
        {
            CornerRadius = radius,
            Margin = new Thickness(10),
            Background = background,
            BorderBrush = (glow || strong) && look.Glow ? new SolidColorBrush(accent) : new SolidColorBrush(edge),
            BorderThickness = new Thickness(thick),
            Effect = glow && look.Glow
                ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.65, Color = accent }
                : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.5 },
            Child = new Border { Child = grid, CornerRadius = new CornerRadius(Math.Max(0, look.Radius - 1)), ClipToBounds = look.Radius > 0 },
            LayoutTransform = new ScaleTransform(_scale, _scale),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
    }

    /// <summary>Oyunun stili: oyun bazında seçilmişse o, yoksa genel ayar.</summary>
    internal static string StyleFor(int appId)
    {
        var options = Options;
        return appId != 0 && options.AchievementToastStyleByGame is { } map && map.TryGetValue(appId, out var id)
            && StyleIds.Contains(id) ? id : options.AchievementToastStyle;
    }

    private AchievementToast(string title, string description, string? iconUrl, double? rarity, string? game, bool completed,
        (double Current, double Max)? progress = null, int appId = 0)
    {
        _look = LookFor(StyleFor(appId));
        var look = _look;
        SetupWindow(appId);
        if (look.Font is { } font && look.Id != "Lancir")
        {
            FontFamily = new FontFamily(font);
        }

        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        var (back, fore) = Palette();
        if (look.Id != "Lancir")
        {
            var alpha = back.A;
            back = look.Back ?? back;
            back.A = look.Id == "Glass" ? (byte)Math.Min(alpha, (byte)0xA0) : alpha;
            fore = look.Fore ?? fore;
        }

        _completed = completed;
        _progress = progress is not null;
        var (tint, tierName) = progress is null ? Tier(rarity) : (Accent, (string?)null);
        var baseAccent = look.Accent ?? Accent;
        var special = tierName is not null || completed;
        // Kademe/tamamlanma rengi her stilde öne çıkar; sıradan başarımda stilin kendi vurgusu kullanılır.
        tint = special ? (completed ? Gold : tint) : baseAccent;
        if (look.Id == "Arcade" && special)
        {
            tint = Color.FromRgb(0xFF, 0xB0, 0x00);
        }

        var iconSize = look.Icon;
        var icon = new Border
        {
            Width = iconSize,
            Height = iconSize,
            CornerRadius = new CornerRadius(look.Round ? iconSize / 2 : Math.Min(6, look.Radius)),
            Background = Tint(fore, 0x33),
            BorderBrush = new SolidColorBrush(tint),
            BorderThickness = new Thickness(look.Ring),
            Margin = new Thickness(0, 0, look.Id == "Slim" ? 10 : 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (!string.IsNullOrWhiteSpace(iconUrl))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(iconUrl);
                bitmap.DecodePixelWidth = (int)(iconSize * 2);
                bitmap.EndInit();
                icon.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
            }
            catch (Exception ex) when (ex is UriFormatException or NotSupportedException)
            {
            }
        }

        _rare = progress is null && Options.AchievementRareHighlight && rarity is < RareThreshold;
        var header = progress is not null ? Loc.T("İlerleme") : completed ? Loc.T("Tüm başarımlar tamamlandı!") : _rare ? Loc.T("Nadir başarım açıldı") : Loc.T("Başarım açıldı");
        var slim = look.Id == "Slim";
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (look.Header || special)
        {
            texts.Children.Add(new TextBlock
            {
                Text = Upper(header),
                FontSize = slim ? 9.5 : 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(tint),
                Margin = new Thickness(0, 0, 0, 2),
            });
        }

        if (look.Game && !string.IsNullOrWhiteSpace(game) && !slim)
        {
            texts.Children.Add(new TextBlock
            {
                Text = game,
                FontSize = 11.5,
                Foreground = Tint(fore, 0x99),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        texts.Children.Add(new TextBlock
        {
            Text = slim && !string.IsNullOrWhiteSpace(game) ? $"{title} · {game}" : title,
            FontSize = slim ? 13 : 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(fore),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 1, 0, 0),
        });
        if (look.Description && !string.IsNullOrWhiteSpace(description))
        {
            texts.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Foreground = Tint(fore, 0xCC),
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 34,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0),
            });
        }

        if (progress is { } p && p.Max > 0)
        {
            var fraction = Math.Clamp(p.Current / p.Max, 0, 1);
            texts.Children.Add(new ProgressBar
            {
                Minimum = 0,
                Maximum = 1,
                Value = fraction,
                Height = slim ? 4 : 6,
                Margin = new Thickness(0, slim ? 4 : 8, 0, 0),
                Foreground = new SolidColorBrush(tint),
                Background = Tint(fore, 0x33),
                BorderThickness = new Thickness(0),
            });
            texts.Children.Add(new TextBlock
            {
                Text = $"{p.Current.ToString("0.#", AppLanguage.Culture)}/{p.Max.ToString("0.#", AppLanguage.Culture)} · %{(fraction * 100).ToString("0", AppLanguage.Culture)}",
                FontSize = 11.5,
                Foreground = Tint(fore, 0xCC),
                Margin = new Thickness(0, 4, 0, 0),
            });
        }
        else if (rarity is { } r && !slim)
        {
            var percent = "★ %" + r.ToString("0.#", AppLanguage.Culture);
            texts.Children.Add(new TextBlock
            {
                Text = tierName is null ? percent : percent + " · " + tierName,
                FontSize = 11.5,
                FontWeight = tierName is null ? FontWeights.Normal : FontWeights.SemiBold,
                Foreground = tierName is null ? Tint(fore, 0x99) : new SolidColorBrush(tint),
                Margin = new Thickness(0, 5, 0, 0),
            });
        }

        var row = new DockPanel { Margin = new Thickness(look.Pad + 2, look.Pad, look.Pad + 4, look.Pad) };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(texts);

        Content = Card(row, back, tint, glow: _rare || completed || tierName is not null, strong: completed);
    }

    /// <summary>Son açılan başarımlar kartı (kısayol tuşu): en yeni beş kayıt.</summary>
    private AchievementToast(IReadOnlyList<AchievementHistoryEntry> recent)
    {
        SetupWindow();
        var (back, fore) = Palette();
        var list = new StackPanel();
        list.Children.Add(new TextBlock
        {
            Text = Upper(Loc.T("Son açılan başarımlar")),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Gold),
            Margin = new Thickness(0, 0, 0, 6),
        });
        if (recent.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = Loc.T("Henüz açılan başarım yok."), Foreground = Tint(fore, 0xCC), FontSize = 12.5 });
        }

        foreach (var e in recent)
        {
            list.Children.Add(new TextBlock
            {
                Text = e.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(fore),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 4, 0, 0),
            });
            var game = string.IsNullOrWhiteSpace(e.Game) ? "" : e.Game + " · ";
            list.Children.Add(new TextBlock
            {
                Text = game + TimeText.Relative(e.UnlockedUtc),
                FontSize = 11.5,
                Foreground = Tint(fore, 0x99),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        list.Margin = new Thickness(14, 12, 16, 12);
        Content = Card(list, back, Gold, glow: false, strong: false);
    }

    // ---- en üst, odak almayan katman (Game Bar bildirimleri gibi): tam ekran optimizasyonlu oyunların üstünde görünür ----

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    private const int QunsRunningD3DFullScreen = 3;

    /// <summary>Bir oyun gerçek (exclusive) Direct3D tam ekranda mı: bu modda hiçbir pencere oyunun üstünde görünmez.</summary>
    public static bool IsExclusiveFullScreen() =>
        SHQueryUserNotificationState(out var state) == 0 && state == QunsRunningD3DFullScreen;

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void MakeOverlay()
    {
        var style = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        style |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT; // tıklamalar oyuna geçer
        SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(style));
        KeepOnTop();
    }

    private void KeepOnTop() =>
        SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);

    /// <summary>Bildirimi sıraya ekler; sırada başka yoksa hemen gösterir.</summary>
    public static void Show(string title, string description, string? iconUrl, double? rarity, string? game = null, bool completed = false, int appId = 0)
    {
        Waiting.Enqueue(() => new AchievementToast(title, description, iconUrl, rarity, game, completed, null, appId));
        if (!_showing)
        {
            Next();
        }
    }

    /// <summary>Sayaçlı başarım ilerlemesi (ör. 3/30): açılma bildirimi gibi sıraya girer, daha kısa kalır.</summary>
    public static void ShowProgress(string title, string? iconUrl, string? game, double current, double max, int appId = 0)
    {
        Waiting.Enqueue(() => new AchievementToast(title, "", iconUrl, null, game, false, (current, max), appId));
        if (!_showing)
        {
            Next();
        }
    }

    private static DispatcherTimer? _deferTimer;

    private static void Next()
    {
        if (Waiting.Count == 0)
        {
            _showing = false;
            return;
        }

        // Gerçek exclusive tam ekranda görünmez: kısa bir ses çalınır, bildirimler oyun tam ekrandan çıkınca
        // (Alt+Tab ya da oyun kapanınca) sırayla gösterilir.
        if (IsExclusiveFullScreen())
        {
            _showing = true;
            PlaySound(false, false);

            _deferTimer ??= CreateDeferTimer();
            _deferTimer.Start();
            return;
        }

        _showing = true;
        var toast = Waiting.Dequeue()();
        toast.Show();
        PlaySound(toast._rare, toast._completed, toast._progress, toast._soundOn);

        toast.Animate();
    }

    private static DispatcherTimer CreateDeferTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            if (!IsExclusiveFullScreen())
            {
                timer.Stop();
                _showing = false;
                Next();
            }
        };
        return timer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    private const uint MonitorDefaultToPrimary = 1, SWP_NOZORDER = 0x0004;

    /// <summary>
    /// Bildirim, o an öndeki pencerenin (oyunun) bulunduğu monitörde çıkar. Konum fiziksel piksellerle verilir; pencere önce
    /// o monitöre taşınır ki WPF o ekranın DPI ölçeğine uysun, ardından gerçek boyutuyla köşeye yerleştirilir.
    /// </summary>
    private void Place()
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(GetForegroundWindow(), MonitorDefaultToPrimary), ref info))
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 8;
            Top = area.Bottom - ActualHeight - 8;
            return;
        }

        var work = info.Work;
        SetWindowPos(Handle, IntPtr.Zero, work.Left, work.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            GetWindowRect(Handle, out var r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            var position = _pos;
            var gap = (int)Math.Round(8 * VisualTreeHelper.GetDpi(this).DpiScaleX);
            var x = position.EndsWith("Left", StringComparison.Ordinal) ? work.Left + gap
                : position.EndsWith("Center", StringComparison.Ordinal) ? work.Left + (work.Right - work.Left - w) / 2
                : work.Right - w - gap;
            var y = position.StartsWith("Top", StringComparison.Ordinal) ? work.Top + gap
                : position == "Center" ? work.Top + (work.Bottom - work.Top - h) / 2
                : work.Bottom - h - gap;
            SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        });
    }

    private static System.Windows.Media.MediaPlayer? _player;

    /// <summary>
    /// Tamamlanma → nadir → normal sırasıyla seçili ses dosyası, yoksa Windows sesi. .wav SoundPlayer ile, diğer biçimler
    /// (mp3, ogg, flac, m4a, aac) Windows medya oynatıcısıyla çalınır. İlerleme bildirimi sessizdir.
    /// </summary>
    private static void PlaySound(bool rare, bool completed, bool progress = false, bool enabled = true)
    {
        var o = Options;
        var volume = Math.Clamp(o.AchievementToastVolume, 0, 100) / 100.0;
        if (!enabled || progress || volume <= 0)
        {
            return;
        }

        var candidates = new List<string>();
        if (completed)
        {
            candidates.Add(o.AchievementCompleteSoundFile);
        }

        if (rare || completed)
        {
            candidates.Add(o.AchievementRareSoundFile);
        }

        candidates.Add(o.AchievementToastSoundFile);
        foreach (var file in candidates.Where(f => !string.IsNullOrWhiteSpace(f) && System.IO.File.Exists(f)))
        {
            if (TryPlayFile(file, volume))
            {
                return;
            }
        }

        (rare || completed ? System.Media.SystemSounds.Exclamation : System.Media.SystemSounds.Asterisk).Play();
    }

    private static bool TryPlayFile(string file, double volume)
    {
        try
        {
            // SoundPlayer seviye ayarı bilmez: tam seviyede .wav onunla, aksi halde medya oynatıcısıyla çalınır.
            if (file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && volume >= 1)
            {
                new System.Media.SoundPlayer(file).Play();
                return true;
            }

            _player?.Close();
            _player = new System.Windows.Media.MediaPlayer();
            _player.Volume = volume;
            _player.Open(new Uri(file));
            _player.Play();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or TimeoutException
            or UriFormatException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Kısayol tuşu: son açılan beş başarım bir kartta gösterilir.</summary>
    public static void ShowRecent()
    {
        var recent = AchievementHistory.Recent(5);
        Waiting.Enqueue(() => new AchievementToast(recent));
        if (!_showing)
        {
            Next();
        }
    }

    /// <summary>Ayarlar'daki "Bildirimi dene" düğmesi: örnek bir (nadir) başarım bildirimi.</summary>
    public static void ShowSample() =>
        Show(Loc.T("Örnek başarım"), Loc.T("Bildirimler böyle görünecek."), null, 4.2, "Lancir");

    private void Animate()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var left = _pos.EndsWith("Left", StringComparison.Ordinal);
        var fromX = _look.SideSlide ? (left ? -48 : 48) : 0;
        var fromY = _look.SideSlide ? 0 : 24;
        var slide = new TranslateTransform(fromX, fromY);
        ((FrameworkElement)Content).RenderTransform = slide;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });

        // Oyun kendini öne aldıkça bildirim yeniden en üste konur.
        var keep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        keep.Tick += (_, _) => KeepOnTop();
        keep.Start();

        var seconds = Math.Clamp(Options.AchievementToastSeconds, 2, 30);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_progress ? Math.Min(seconds, 4) : seconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            keep.Stop();
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
            fade.Completed += (_, _) =>
            {
                Close();
                Next();
            };
            BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }
}

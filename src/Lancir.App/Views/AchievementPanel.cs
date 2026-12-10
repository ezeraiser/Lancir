using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lancir.App.Services;
using Lancir.Core.Data;
using Lancir.Core.Services;
using Lancir.Core.Steam;
using Microsoft.Extensions.DependencyInjection;

namespace Lancir.App.Views;

/// <summary>
/// Oyun içi başarım listesi (Ctrl+Shift+H): öndeki oyunun başarımlarını odak çalmadan, oyunun üstünde gösterir. Üstte açılan/toplam
/// ve ilerleme çubuğu, filtre (Tümü / Açılan / Kilitli / Devam eden), sıralama (Tarih / Nadirlik / Durum); kaydırma ve düğmeler fareyle.
/// Gizli başarımlar açılana kadar gizli kalır, tıklayınca gösterilir. Oyunun başarımı değişince liste kendini yeniler.
/// </summary>
public sealed class AchievementPanel : Window
{
    private enum Filter { All, Unlocked, Locked, InProgress }

    private enum Sort { Date, Rarity, Status }

    private static AchievementPanel? _open;
    private static bool _opening;

    private readonly string _game;
    private readonly int? _steamAppId;
    private readonly string? _folder;
    private readonly string? _exe;
    private IReadOnlyList<SteamAchievement> _items = [];
    private readonly HashSet<string> _revealed = new(StringComparer.OrdinalIgnoreCase);
    private string _search = "";
    private string _appKey = "";
    private HashSet<string> _pinned = new(StringComparer.OrdinalIgnoreCase);
    private bool _compact;
    private double _zoom = 1;
    private double _targetOpacity = 1;
    private Filter _filter = Filter.All;
    private Sort _sort = Sort.Date;
    private readonly StackPanel _rows = new();
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 8) };
    private readonly TextBlock _stats = new();
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, Height = 6, Margin = new Thickness(0, 8, 0, 0), BorderThickness = new Thickness(0) };
    private readonly TextBox _searchBox = new();
    private readonly TextBlock _searchHint = new();
    private readonly Color _back, _fore;

    private static readonly Color Gold = Color.FromRgb(0xF2, 0xB4, 0x5A);

    private static AppSettings Options =>
        (App.Services?.GetService(typeof(SettingsService)) as SettingsService)?.Load() ?? new AppSettings();

    private static string Upper(string text) => text.ToUpper(AppLanguage.Culture);

    /// <summary>Kısayol: açıksa kapatır; kapalıysa öndeki oyunu bulup paneli açar (oyun yoksa son açılanlar kartı).</summary>
    public static void Toggle()
    {
        if (_open is not null)
        {
            _open.Close();
            return;
        }

        if (_opening)
        {
            return;
        }

        _opening = true;
        _ = OpenAsync();
    }

    private static async Task OpenAsync()
    {
        try
        {
            var foreground = ForegroundExe();
            var found = await Task.Run(() => ResolveGame(foreground));
            if (found is null)
            {
                AchievementToast.ShowRecent();
                return;
            }

            var panel = new AchievementPanel(found.DisplayName, found.SteamAppId, found.FolderPath, found.ExecutablePath);
            _open = panel;
            await panel.ReloadAsync();
            panel.Show();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            AchievementToast.ShowRecent();
        }
        finally
        {
            _opening = false;
        }
    }

    private sealed record FoundGame(string DisplayName, int? SteamAppId, string FolderPath, string? ExecutablePath);

    /// <summary>Öndeki pencerenin exe'sine uyan kütüphane oyunu; yoksa geçmişte en son başarım açılan oyun.</summary>
    private static FoundGame? ResolveGame(string? foregroundExe)
    {
        if (App.Services is null)
        {
            return null;
        }

        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();
        var games = Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.Games).ToList();

        static FoundGame Map(Lancir.Core.Models.LibraryGame g) => new(g.DisplayName, g.SteamAppId, g.FolderPath, g.ExecutablePath);

        if (!string.IsNullOrWhiteSpace(foregroundExe))
        {
            var byExe = games.FirstOrDefault(g => string.Equals(g.ExecutablePath, foregroundExe, StringComparison.OrdinalIgnoreCase))
                ?? games.FirstOrDefault(g => !string.IsNullOrWhiteSpace(g.FolderPath)
                    && foregroundExe.StartsWith(g.FolderPath.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
            if (byExe is not null)
            {
                return Map(byExe);
            }
        }

        var last = AchievementHistory.Recent(1).FirstOrDefault();
        if (last is null)
        {
            return null;
        }

        var byHistory = games.FirstOrDefault(g => last.AppId != 0 && g.SteamAppId == last.AppId)
            ?? games.FirstOrDefault(g => string.Equals(g.DisplayName, last.Game, StringComparison.OrdinalIgnoreCase));
        return byHistory is null ? null : Map(byHistory);
    }

    private AchievementPanel(string game, int? steamAppId, string folder, string? exe)
    {
        _game = game;
        _steamAppId = steamAppId;
        _folder = folder;
        _exe = exe;
        var o = Options;
        (_back, _fore) = AchievementToast.Palette();
        _compact = o.AchievementPanelDensity == "Compact";
        _zoom = Math.Clamp(o.AchievementPanelZoom, 80, 125) / 100.0;
        _targetOpacity = Math.Clamp(o.AchievementPanelOpacity, 20, 100) / 100.0;
        _pinned = new HashSet<string>(o.AchievementPinned ?? [], StringComparer.OrdinalIgnoreCase);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = Math.Clamp(o.AchievementToastWidth + 100, 380, 560) * _zoom;
        Focusable = false;
        if (!string.IsNullOrWhiteSpace(o.AchievementToastFont))
        {
            FontFamily = new FontFamily(o.AchievementToastFont);
        }

        Opacity = 0;
        SourceInitialized += (_, _) => MakeOverlay();
        Loaded += (_, _) => Place();
        Deactivated += (_, _) => SetActivatable(false);
        Closed += (_, _) =>
        {
            _open = null;
            AchievementWatcher.Changed -= OnWatcherChanged;
        };
        AchievementWatcher.Changed += OnWatcherChanged;
        BuildShell();
    }

    private void OnWatcherChanged(int appId)
    {
        if (appId == -1 || appId == _steamAppId)
        {
            Dispatcher.BeginInvoke(async () => await ReloadAsync());
        }
    }

    private static SolidColorBrush Tint(Color c, byte alpha) => new(Color.FromArgb(alpha, c.R, c.G, c.B));

    private void BuildShell()
    {
        var closeButton = new Button
        {
            Content = "✕",
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Tint(_fore, 0xCC),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = Loc.T("Kapat"),
        };
        closeButton.Click += (_, _) => Close();

        var title = new TextBlock
        {
            Text = _game,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(_fore),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _stats.FontSize = 12;
        _stats.Foreground = Tint(_fore, 0xCC);
        _stats.Margin = new Thickness(0, 2, 0, 0);
        _bar.Foreground = new SolidColorBrush(AchievementToast.Tier(null).Color);
        _bar.Background = Tint(_fore, 0x33);

        var head = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            {
                DragMove();
            }
        };
        DockPanel.SetDock(closeButton, Dock.Right);
        head.Children.Add(closeButton);
        head.Children.Add(new StackPanel { Children = { title, _stats } });

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 230, 260, 620) / _zoom,
            Content = _rows,
        };

        var body = new StackPanel { Margin = new Thickness(16, 14, 14, 14) };
        body.Children.Add(head);
        body.Children.Add(_bar);
        body.Children.Add(_chips);
        body.Children.Add(BuildSearch());
        body.Children.Add(scroll);

        Content = new Border
        {
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(10),
            Background = new SolidColorBrush(_back),
            BorderBrush = Tint(Colors.Gray, 0x44),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Opacity = 0.5 },
            Child = body,
            LayoutTransform = new ScaleTransform(_zoom, _zoom),
        };
        RebuildChips();
    }

    /// <summary>Arama kutusu: tıklayınca pencere geçici olarak odak alır (yazabilmek için), odak gidince yine almaz.</summary>
    private UIElement BuildSearch()
    {
        _searchBox.Padding = new Thickness(8, 5, 8, 5);
        _searchBox.FontSize = 12.5;
        _searchBox.Foreground = new SolidColorBrush(_fore);
        _searchBox.CaretBrush = new SolidColorBrush(_fore);
        _searchBox.Background = Tint(_fore, 0x14);
        _searchBox.BorderBrush = Tint(_fore, 0x40);
        _searchBox.BorderThickness = new Thickness(1);
        _searchBox.TextChanged += (_, _) =>
        {
            _search = _searchBox.Text.Trim();
            _searchHint.Visibility = _searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RebuildRows();
        };
        _searchBox.PreviewMouseLeftButtonDown += (_, _) =>
        {
            SetActivatable(true);
            Activate();
            _searchBox.Focus();
        };
        _searchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _searchBox.Clear();
                e.Handled = true;
            }
        };

        _searchHint.Text = Loc.T("Ara…");
        _searchHint.FontSize = 12.5;
        _searchHint.Foreground = Tint(_fore, 0x80);
        _searchHint.Margin = new Thickness(11, 0, 0, 0);
        _searchHint.VerticalAlignment = VerticalAlignment.Center;
        _searchHint.IsHitTestVisible = false;

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.Children.Add(_searchBox);
        grid.Children.Add(_searchHint);
        return grid;
    }

    private async Task ReloadAsync()
    {
        try
        {
            if (App.Services is null)
            {
                return;
            }

            using var scope = App.Services.CreateScope();
            var library = scope.ServiceProvider.GetRequiredService<LibraryService>();
            var view = await library.GetAchievementsAsync(_steamAppId, _game, false, default, _folder, _exe);
            _items = view.Items;
            _appKey = view.AppId != 0 ? view.AppId.ToString() : _game;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Net.Http.HttpRequestException)
        {
            _items = [];
        }

        var done = _items.Count(a => a.Achieved);
        var percent = _items.Count == 0 ? 0 : done * 100.0 / _items.Count;
        _stats.Text = _items.Count == 0
            ? Loc.T("Bu oyunun başarım listesi yok.")
            : $"{done}/{_items.Count} {Loc.T("açıldı")} · %{percent.ToString("0.#", AppLanguage.Culture)}";
        _bar.Value = _items.Count == 0 ? 0 : done / (double)_items.Count;
        RebuildRows();
    }

    private void RebuildChips()
    {
        _chips.Children.Clear();
        void Chip(string text, bool active, Action click)
        {
            var b = new Button
            {
                Content = text,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11.5,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                BorderBrush = Tint(_fore, active ? (byte)0xAA : (byte)0x33),
                Foreground = new SolidColorBrush(_fore),
                Background = active ? Tint(_fore, 0x28) : Brushes.Transparent,
            };
            b.Click += (_, _) => click();
            _chips.Children.Add(b);
        }

        Chip(Loc.T("Tümü"), _filter == Filter.All, () => SetFilter(Filter.All));
        Chip(Loc.T("Açılan"), _filter == Filter.Unlocked, () => SetFilter(Filter.Unlocked));
        Chip(Loc.T("Kilitli"), _filter == Filter.Locked, () => SetFilter(Filter.Locked));
        Chip(Loc.T("Devam eden"), _filter == Filter.InProgress, () => SetFilter(Filter.InProgress));

        var sortName = _sort switch { Sort.Date => Loc.T("Tarih"), Sort.Rarity => Loc.T("Nadirlik"), _ => Loc.T("Durum") };
        var sort = new Button
        {
            Content = $"{Loc.T("Sırala")}: {sortName}",
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 11.5,
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            BorderBrush = Tint(_fore, 0x66),
            Foreground = new SolidColorBrush(_fore),
            Background = Brushes.Transparent,
        };
        sort.Click += (_, _) =>
        {
            _sort = _sort switch { Sort.Date => Sort.Rarity, Sort.Rarity => Sort.Status, _ => Sort.Date };
            RebuildChips();
            RebuildRows();
        };
        _chips.Children.Add(sort);
    }

    private void SetFilter(Filter filter)
    {
        _filter = filter;
        RebuildChips();
        RebuildRows();
    }

    private static bool InProgress(SteamAchievement a) =>
        !a.Achieved && a.MaxProgress is > 0 && a.Progress is > 0;

    private void RebuildRows()
    {
        _rows.Children.Clear();
        IEnumerable<SteamAchievement> list = _filter switch
        {
            Filter.Unlocked => _items.Where(a => a.Achieved),
            Filter.Locked => _items.Where(a => !a.Achieved),
            Filter.InProgress => _items.Where(InProgress),
            _ => _items,
        };
        if (_search.Length > 0)
        {
            // Gizli (henüz açılmamış ve gösterilmemiş) başarımlar adından/açıklamasından aranamaz: ipucu sızdırmasın.
            var compare = AppLanguage.Culture.CompareInfo;
            const System.Globalization.CompareOptions options =
                System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
            list = list.Where(a => !(a.Hidden && !a.Achieved && !_revealed.Contains(a.ApiName))
                && (compare.IndexOf(a.Name, _search, options) >= 0 || compare.IndexOf(a.Description ?? "", _search, options) >= 0));
        }

        list = _sort switch
        {
            Sort.Rarity => list.OrderBy(a => a.GlobalPercent ?? 101),
            Sort.Status => list.OrderByDescending(a => a.Achieved).ThenByDescending(InProgress).ThenBy(a => a.Name, StringComparer.Create(AppLanguage.Culture, true)),
            _ => list.OrderByDescending(a => a.Achieved).ThenByDescending(a => a.UnlockedUtc ?? DateTime.MinValue),
        };
        list = list.OrderByDescending(IsPinned); // sabitlenenler başa (kararlı sıralama: kendi aralarında seçili sıra korunur)

        foreach (var a in list)
        {
            _rows.Children.Add(Row(a));
        }

        if (_rows.Children.Count == 0 && _items.Count > 0)
        {
            _rows.Children.Add(new TextBlock { Text = "—", Foreground = Tint(_fore, 0x99), Margin = new Thickness(0, 8, 0, 0) });
        }
    }

    private bool IsPinned(SteamAchievement a) => _pinned.Contains($"{_appKey}:{a.ApiName}");

    private void TogglePin(SteamAchievement a)
    {
        var key = $"{_appKey}:{a.ApiName}";
        if (!_pinned.Remove(key))
        {
            _pinned.Add(key);
        }

        if (App.Services?.GetService(typeof(SettingsService)) is SettingsService settings)
        {
            var s = settings.Load();
            s.AchievementPinned = _pinned.ToList();
            settings.Save(s);
        }

        RebuildRows();
    }

    private UIElement Row(SteamAchievement a)
    {
        var masked = a.Hidden && !a.Achieved && !_revealed.Contains(a.ApiName);
        var (tint, tierName) = AchievementToast.Tier(a.GlobalPercent);

        var icon = new Border
        {
            Width = _compact ? 32 : 44,
            Height = _compact ? 32 : 44,
            CornerRadius = new CornerRadius(_compact ? 16 : 22),
            Background = Tint(_fore, 0x22),
            BorderBrush = a.Achieved ? new SolidColorBrush(tint) : Tint(_fore, 0x33),
            BorderThickness = new Thickness(a.Achieved ? 2 : 1),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = _compact ? VerticalAlignment.Center : VerticalAlignment.Top,
        };
        var url = masked ? null : a.Achieved ? a.IconUrl : a.IconGrayUrl ?? a.IconUrl;
        if (!string.IsNullOrWhiteSpace(url))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(url);
                bmp.DecodePixelWidth = 88;
                bmp.EndInit();
                icon.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            }
            catch (Exception ex) when (ex is UriFormatException or NotSupportedException)
            {
            }
        }

        var texts = new StackPanel();
        texts.Children.Add(new TextBlock
        {
            Text = masked ? Loc.T("Gizli başarım") : a.Name,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(_fore),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!_compact || masked)
        {
            texts.Children.Add(new TextBlock
            {
                Text = masked ? Loc.T("Açılmamış gizli başarım. Göstermek için tıkla.") : a.Description,
                FontSize = 11.5,
                Foreground = Tint(_fore, 0xBB),
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 48,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0),
            });
        }

        if (!a.Achieved && a.MaxProgress is > 0 && a.Progress is { } cur)
        {
            var fraction = Math.Clamp(cur / a.MaxProgress.Value, 0, 1);
            texts.Children.Add(new ProgressBar
            {
                Minimum = 0,
                Maximum = 1,
                Value = fraction,
                Height = 5,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = new SolidColorBrush(AchievementToast.Tier(null).Color),
                Background = Tint(_fore, 0x33),
                BorderThickness = new Thickness(0),
            });
            texts.Children.Add(new TextBlock
            {
                Text = $"{cur.ToString("0.#", AppLanguage.Culture)}/{a.MaxProgress.Value.ToString("0.#", AppLanguage.Culture)}",
                FontSize = 11,
                Foreground = Tint(_fore, 0x99),
                Margin = new Thickness(0, 2, 0, 0),
            });
        }

        var meta = new List<string>();
        if (a.Achieved && a.UnlockedUtc is { } at)
        {
            meta.Add(at.ToLocalTime().ToString("g", AppLanguage.Culture));
        }

        if (!masked && a.GlobalPercent is { } gp)
        {
            meta.Add("★ %" + gp.ToString("0.#", AppLanguage.Culture) + (tierName is null ? "" : " · " + tierName));
        }

        if (meta.Count > 0)
        {
            texts.Children.Add(new TextBlock
            {
                Text = string.Join("   ", meta),
                FontSize = 11,
                Foreground = !masked && tierName is not null ? new SolidColorBrush(tint) : Tint(_fore, 0x99),
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        var row = new DockPanel { Margin = new Thickness(0, 4, 8, 4), Opacity = a.Achieved ? 1 : 0.72 };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var pinned = IsPinned(a);
        var pin = new Button
        {
            Content = pinned ? "★" : "☆",
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = pinned ? new SolidColorBrush(Gold) : Tint(_fore, 0x80),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = pinned ? Loc.T("Sabitlemeyi kaldır") : Loc.T("Sabitle"),
        };
        pin.Click += (_, e) =>
        {
            e.Handled = true;
            TogglePin(a);
        };
        DockPanel.SetDock(pin, Dock.Right);
        row.Children.Add(pin);
        row.Children.Add(texts);

        var holder = new Border
        {
            Child = row,
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = masked ? Cursors.Hand : Cursors.Arrow,
        };
        if (masked)
        {
            holder.MouseLeftButtonUp += (_, _) =>
            {
                _revealed.Add(a.ApiName);
                RebuildRows();
            };
        }

        return holder;
    }

    // ---- oyunun üstünde, odak almayan katman ----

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

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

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

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040, SWP_NOZORDER = 0x0004;

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Öndeki pencerenin (oyunun) exe yolu; erişilemezse null.</summary>
    private static string? ForegroundExe()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            if (pid == 0 || pid == Environment.ProcessId)
            {
                return null;
            }

            using var process = Process.GetProcessById((int)pid);
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Arama kutusuna yazabilmek için pencere odak alabilir; kutudan çıkınca tekrar almaz (oyun klavyeyi geri alır).</summary>
    private void SetActivatable(bool on)
    {
        if (Handle == IntPtr.Zero)
        {
            return;
        }

        var style = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        style = on ? style & ~(long)WS_EX_NOACTIVATE : style | WS_EX_NOACTIVATE;
        SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(style));
    }

    private void MakeOverlay()
    {
        // Tıklamalar panele gelir (kaydırma, filtre); pencere odağı almaz, oyun klavye girdisini korur.
        var style = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        style |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(style));
        SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    /// <summary>Oyunun monitöründe, sağ kenarda dikey ortada; önce o monitöre taşınır ki WPF o ekranın DPI'ına uysun.</summary>
    private void Place()
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(GetForegroundWindow(), 1), ref info))
        {
            Left = SystemParameters.WorkArea.Right - ActualWidth - 16;
            Top = SystemParameters.WorkArea.Top + 24;
            Fade();
            return;
        }

        var work = info.Work;
        SetWindowPos(Handle, IntPtr.Zero, work.Left, work.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            GetWindowRect(Handle, out var r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            var gap = (int)Math.Round(16 * VisualTreeHelper.GetDpi(this).DpiScaleX);
            var x = work.Right - w - gap;
            var y = work.Top + Math.Max(gap, (work.Bottom - work.Top - h) / 2);
            SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            Fade();
        });
    }

    private void Fade()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, _targetOpacity, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });

        // Oyun kendini öne aldıkça panel yeniden en üste konur.
        var keep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        keep.Tick += (_, _) => SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        keep.Start();
        Closed += (_, _) => keep.Stop();
    }
}

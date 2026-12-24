using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lancir.App.Controls;
using Lancir.App.ViewModels;
using Lancir.App.Services;

namespace Lancir.App.Views;

public partial class GamePanelView : UserControl
{
    private const int MaxPlayingClips = 3;

    private readonly System.Windows.Threading.DispatcherTimer _clipTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly System.Windows.Threading.DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private Point _gripStart;

    public GamePanelView()
    {
        InitializeComponent();
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            Panel?.ReplayClips();
            UpdateClips();
        };
        _clipTimer.Tick += (_, _) =>
        {
            _clipTimer.Stop();
            UpdateClips();
        };
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } window)
            {
                window.Activated += (_, _) => ScheduleClipUpdate();
                window.Deactivated += (_, _) => ScheduleClipUpdate();
                window.StateChanged += (_, _) => ScheduleClipUpdate();
            }
        };
        Unloaded += (_, _) =>
        {
            Panel?.PlayClips([]);
            Panel?.SetHeroPlaying(false);
        };
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is GamePanelViewModel panel)
            {
                panel.AboutBlocks.CollectionChanged += (_, _) => ScheduleClipUpdate();
                panel.SpreadTurned += AnimateSpread;
                panel.SpreadTurning += CaptureSpread;
                panel.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName is nameof(GamePanelViewModel.HeroClip) or nameof(GamePanelViewModel.IsHeroPaused)
                        or nameof(GamePanelViewModel.IsAnimatedHeaderEnabled))
                    {
                        ScheduleClipUpdate();
                    }

                    if (args.PropertyName == nameof(GamePanelViewModel.SettingsSubTab))
                    {
                        AnimateSubPage(panel.SettingsSubTab);
                    }

                    if (args.PropertyName == nameof(GamePanelViewModel.IsViewerOpen) && panel.IsViewerOpen)
                    {
                        Dispatcher.BeginInvoke(() => Viewer.Focus(), System.Windows.Threading.DispatcherPriority.Input);
                    }

                    if (args.PropertyName == nameof(GamePanelViewModel.IsVideoOpen) && panel.IsVideoOpen)
                    {
                        Dispatcher.BeginInvoke(() => VideoViewer.Focus(), System.Windows.Threading.DispatcherPriority.Input);
                    }
                };
            }
        };
    }

    private GamePanelViewModel? Panel => DataContext as GamePanelViewModel;

    // ---- the video viewer's seek bar: the user dragging it moves the video; otherwise the clock moves the bar ----

    private void OnVideoControlsMouseDown(object sender, MouseButtonEventArgs e)
    {
        // The slider moves its thumb in its own mouse-down handling, which runs before any handler placed on the slider itself:
        // so "the user is on the bar" is noted one level up, before the bar reacts.
        if (Panel is { } panel && e.OriginalSource is DependencyObject source && IsInside(source, VideoSeekBar))
        {
            panel.VideoScrubbing = true;
        }
    }

    private static bool IsInside(DependencyObject? element, DependencyObject container)
    {
        for (; element is not null; element = element is Visual or System.Windows.Media.Media3D.Visual3D
                 ? System.Windows.Media.VisualTreeHelper.GetParent(element)
                 : LogicalTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, container))
            {
                return true;
            }
        }

        return false;
    }

    private void OnVideoSeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Panel is { VideoScrubbing: true } panel)
        {
            panel.PreviewVideoSeek(e.NewValue);
        }
    }

    private void OnVideoMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (Panel is { VideoScrubbing: true } panel)
        {
            panel.VideoScrubbing = false;
            panel.SeekVideo(VideoSeekBar.Value); // the video jumps when the bar is let go
        }
    }

    /// <summary>
    /// Whatever control takes focus by itself (e.g. a text box far down the cards when the window
    /// activates) must not make the panel scroll away from the top; the user scrolls manually.
    /// </summary>
    private void OnCardsRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e) => e.Handled = true;

    // ---- description pictures and clips: opened from their right-click menu ----

    private void OnOpenClipMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AboutClip clip })
        {
            Panel?.OpenClipCommand.Execute(clip);
        }
    }

    private void OnInstallAvifClick(object sender, RoutedEventArgs e) => Panel?.InstallAvifExtensionCommand.Execute(null);

    private void OnOpenImageMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AboutImage image })
        {
            Panel?.OpenFileCommand.Execute(image.DisplayUrl);
        }
    }

    // ---- clips: only the ones on screen play ----

    // The pointer resting on the description for a moment plays its clips again for another round.
    private void OnAboutMouseEnter(object sender, MouseEventArgs e)
    {
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private void OnAboutMouseLeave(object sender, MouseEventArgs e) => _hoverTimer.Stop();

    private void OnCardsScrollChanged(object sender, ScrollChangedEventArgs e) => ScheduleClipUpdate();

    private void OnCardsHostSizeChanged(object sender, SizeChangedEventArgs e) => ScheduleClipUpdate();

    private void ScheduleClipUpdate()
    {
        _clipTimer.Stop();
        _clipTimer.Start();
    }

    /// <summary>
    /// Starts the clips whose tiles are mostly inside the cards viewport (at most a few at a time) and stops
    /// the others, so scrolling away or switching to another window also stops the decoding.
    /// </summary>
    private void UpdateClips()
    {
        if (Panel is null)
        {
            return;
        }

        var window = Window.GetWindow(this);
        var visible = new List<AboutClip>();
        var inFront = window is { IsActive: true, WindowState: not WindowState.Minimized } && IsVisible;
        Panel.SetHeroPlaying(inFront);
        if (inFront)
        {
            var viewport = new Rect(0, 0, CardsScroll.ViewportWidth, CardsScroll.ViewportHeight);
            foreach (var tile in FindChildren<FrameworkElement>(CardsHost))
            {
                if (tile.Name != "ClipRoot" || tile.DataContext is not AboutClip clip || tile.ActualHeight <= 0)
                {
                    continue;
                }

                var bounds = tile.TransformToAncestor(CardsScroll).TransformBounds(new Rect(tile.RenderSize));
                var shown = Rect.Intersect(bounds, viewport);
                if (!shown.IsEmpty && shown.Height >= bounds.Height * 0.4)
                {
                    visible.Add(clip);
                }
            }
        }

        Panel.PlayClips(visible.Take(MaxPlayingClips).ToList());
    }

    // ---- Hakkında dergi yayılımı: ↑ ↓ / tekerlek yayılım çevirir, sonuncudan sonra panel kaymaya devam eder ----

    private FrameworkElement? _spreadHost;

    private void OnSpreadLoaded(object sender, RoutedEventArgs e)
    {
        _spreadHost = sender as FrameworkElement;
        if (_autoTurn is null)
        {
            _autoTurn = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(AutoTurnSeconds) };
            _autoTurn.Tick += OnAutoTurn;
            _autoTurn.Start();
        }
    }

    private const double AutoTurnSeconds = 9;
    private System.Windows.Threading.DispatcherTimer? _autoTurn;

    /// <summary>Hakkında yayılımı belli aralıklarla kendiliğinden sonraki sayfaya geçer; fare üzerindeyken
    /// veya kart görünmüyorken bekler, sonuncudan başa döner. Elle geçiş sayacı sıfırlar.</summary>
    private void OnAutoTurn(object? sender, EventArgs e)
    {
        if (DataContext is not GamePanelViewModel panel || _spreadHost is null || !_spreadHost.IsVisible
            || _spreadHost.IsMouseOver || !panel.HasManySpreads || panel.CurrentSpread is null
            || !IsLoaded || !Window.GetWindow(this)!.IsActive)
        {
            return;
        }

        if (!panel.TurnSpread(1))
        {
            panel.GoToSpreadCommand.Execute(panel.Spreads[0]);
        }
    }

    private void RestartAutoTurn()
    {
        if (_autoTurn is not null)
        {
            _autoTurn.Stop();
            _autoTurn.Start();
        }
    }

    /// <summary>Oyun ayarları alt sekmesi değişince yeni sayfa hafifçe kayarak belirir.</summary>
    private void AnimateSubPage(string? tab)
    {
        if (FindName("SubPage_" + tab) is not FrameworkElement page)
        {
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var (move, _) = FreshTransform(page);
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
    }

    private void OnSpreadSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _spreadHost = sender as FrameworkElement;
        Panel?.SetSpreadWidth(e.NewSize.Width);
    }

    private DateTime _lastWheelTurn;

    private void OnSpreadWheel(object sender, MouseWheelEventArgs e)
    {
        if (Panel is null)
        {
            return;
        }

        // hızlı tekerlek dönüşü birden çok yayılım atlamasın
        if ((DateTime.UtcNow - _lastWheelTurn).TotalMilliseconds < 350)
        {
            e.Handled = Panel.HasManySpreads;
            return;
        }

        if (Panel.TurnSpread(e.Delta < 0 ? 1 : -1))
        {
            _lastWheelTurn = DateTime.UtcNow;
            e.Handled = true;
        }
    }

    private void OnSpreadKeyDown(object sender, KeyEventArgs e)
    {
        var step = e.Key switch
        {
            Key.Down or Key.PageDown or Key.Right => 1,
            Key.Up or Key.PageUp or Key.Left => -1,
            _ => 0,
        };
        if (step != 0 && Panel?.TurnSpread(step) == true)
        {
            e.Handled = true;
        }
    }

    private void OnSpreadMouseDown(object sender, MouseButtonEventArgs e) => (sender as IInputElement)?.Focus();

    private void OnSpreadArrowClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out var step))
        {
            Panel?.TurnSpread(step);
            _spreadHost?.Focus();
        }
    }

    /// <summary>Çevirmeden hemen önce eski yayılımın görüntüsü alınır; yeni içerik gelirken o çekilip kaybolur.</summary>
    private void CaptureSpread(int direction)
    {
        if (direction == 0 || _spreadHost is null || FindChild<Grid>(_spreadHost, "SpreadContent") is not { ActualWidth: > 0, ActualHeight: > 0 } content
            || FindChild<Image>(_spreadHost, "SpreadGhost") is not { } ghost)
        {
            return;
        }

        // hızlı art arda çevirmede yarım kalmış geçiş sabitlenir: görüntü saydam/kaymış sayfalarla alınmasın
        foreach (var name in new[] { "PageLeft", "PageRight" })
        {
            if (FindChild<ItemsControl>(_spreadHost, name) is { } page)
            {
                page.BeginAnimation(OpacityProperty, null);
                page.Opacity = 1;
                page.RenderTransform = Transform.Identity;
            }
        }

        try
        {
            var dpi = VisualTreeHelper.GetDpi(content);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(content);
            bitmap.Freeze();
            ghost.Source = bitmap;
            ghost.Width = content.ActualWidth;
            ghost.Height = content.ActualHeight;
            ghost.Visibility = Visibility.Visible;
        }
        catch (Exception)
        {
            ghost.Visibility = Visibility.Collapsed; // görüntü alınamazsa geçiş yalnızca yeni içerikle yapılır
        }
    }

    /// <summary>
    /// Dergi sayfası çevirir gibi: eski yayılım hafifçe küçülüp bulanıklaşarak çekilir; yeni yayılımın sayfaları
    /// yön tarafından, sol sayfa önde sağ sayfa kısa bir gecikmeyle, yaylı bir yumuşamayla yerine oturur.
    /// </summary>
    private void AnimateSpread(int direction)
    {
        RestartAutoTurn();
        ScheduleClipUpdate();
        if (direction == 0 || _spreadHost is null)
        {
            return;
        }

        try
        {
            var outEase = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn };
            // hedefi aşmayan yumuşama: sayfa kenarı kartın sınırında kesilmez
            var inEase = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };

            if (FindChild<Image>(_spreadHost, "SpreadGhost") is { Visibility: Visibility.Visible } ghost)
            {
                var gone = TimeSpan.FromMilliseconds(300);
                var (ghostMove, ghostScale) = FreshTransform(ghost);
                ghostMove.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(0, -direction * 70, gone) { EasingFunction = outEase });
                ghostScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(1, 0.94, gone) { EasingFunction = outEase });
                ghostScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(1, 0.94, gone) { EasingFunction = outEase });
                var blur = new System.Windows.Media.Effects.BlurEffect { Radius = 0 };
                ghost.Effect = blur;
                blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(0, 10, gone));
                var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, gone) { EasingFunction = outEase };
                fade.Completed += (_, _) =>
                {
                    ghost.Visibility = Visibility.Collapsed;
                    ghost.Source = null;
                    ghost.Effect = null;
                };
                ghost.BeginAnimation(OpacityProperty, fade);
            }

            var delay = 90;
            foreach (var name in new[] { "PageLeft", "PageRight" })
            {
                if (FindChild<ItemsControl>(_spreadHost, name) is not { } page)
                {
                    continue;
                }

                var (move, scale) = FreshTransform(page);
                var begin = TimeSpan.FromMilliseconds(delay);
                var duration = TimeSpan.FromMilliseconds(520);
                // dönüşümün temel değeri son hâl; gecikme süresince sayfa saydam (opaklığın temel değeri 0) olduğundan görünmez
                page.Opacity = 0;
                move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(direction * 60, 0, duration) { BeginTime = begin, EasingFunction = inEase });
                scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(0.985, 1, duration) { BeginTime = begin, EasingFunction = inEase });
                scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(0.985, 1, duration) { BeginTime = begin, EasingFunction = inEase });
                var appear = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360)) { BeginTime = begin };
                page.BeginAnimation(OpacityProperty, appear);
                delay += 80; // sağ sayfa sol sayfanın hemen ardından
            }
        }
        catch (Exception)
        {
            // animasyon başarısız olursa içerik yine de görünür kalsın; uygulama asla bu yüzden kapanmamalı
            foreach (var name in new[] { "PageLeft", "PageRight" })
            {
                if (FindChild<ItemsControl>(_spreadHost, name) is { } page)
                {
                    page.BeginAnimation(OpacityProperty, null);
                    page.Opacity = 1;
                }
            }
        }
    }

    /// <summary>Şablondaki dönüşümler dondurulmuş olabilir: her geçişte canlandırılabilir yenisi atanır.</summary>
    private static (System.Windows.Media.TranslateTransform Move, System.Windows.Media.ScaleTransform Scale) FreshTransform(UIElement element)
    {
        var move = new System.Windows.Media.TranslateTransform();
        var scale = new System.Windows.Media.ScaleTransform(1, 1);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new System.Windows.Media.TransformGroup { Children = { scale, move } };
        return (move, scale);
    }

    private static T? FindChild<T>(DependencyObject parent, string name) where T : FrameworkElement =>
        FindChildren<T>(parent).FirstOrDefault(child => child.Name == name);

    private static IEnumerable<T> FindChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindChildren<T>(child))
            {
                yield return nested;
            }
        }
    }

    // ---- header ----

    private void OnMatchClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    // ---- sekmeleri göster / gizle: her sekme için işaretlenebilir öğe; Genel gizlenemez ----

    private void OnTabsMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || Panel is not { } panel)
        {
            return;
        }

        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var tab in panel.Tabs)
        {
            var item = new MenuItem
            {
                Header = tab.Key == "optiscaler" ? $"{tab.Title}  ({Loc.T("yalnızca kurulu oyunda")})" : tab.Title,
                IsCheckable = true,
                IsChecked = tab.IsEnabled,
                IsEnabled = tab.CanHide,
                StaysOpenOnClick = true,
            };
            item.Click += (_, _) =>
            {
                tab.IsEnabled = item.IsChecked;
                panel.SaveTabVisibility();
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = Loc.T("Varsayılana dön") };
        reset.Click += (_, _) => panel.ResetTabVisibility();
        menu.Items.Add(reset);
        menu.IsOpen = true;
    }

    /// <summary>Kart menüsü: Genel sekmesindeki kartlar widget gibi eklenip çıkarılır (yalnızca bu oyunun düzeni değişir).</summary>
    private void OnCardsMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || Panel is not { } panel)
        {
            return;
        }

        panel.SelectedTab = "general";
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = Loc.T("Kartlar"), IsEnabled = false });
        foreach (var card in panel.Cards)
        {
            var item = new MenuItem { Header = card.Title, IsCheckable = true, IsChecked = !card.IsHidden, StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                if (card.IsHidden == item.IsChecked)
                {
                    panel.ToggleCardHidden(card);
                }
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var edit = new MenuItem { Header = panel.IsEditingLayout ? Loc.T("Düzenlemeyi bitir") : Loc.T("Kartları düzenle") };
        edit.Click += (_, _) => panel.IsEditingLayout = !panel.IsEditingLayout;
        menu.Items.Add(edit);
        var reset = new MenuItem { Header = Loc.T("Varsayılan düzene dön") };
        reset.Click += (_, _) => panel.ResetLayout();
        menu.Items.Add(reset);
        var all = new MenuItem { Header = Loc.T("Bu düzeni tüm oyunlara uygula") };
        all.Click += (_, _) => panel.ApplyLayoutToAllGames();
        menu.Items.Add(all);
        menu.IsOpen = true;
    }

    // ---- başlıktaki durum seçici: düğme menüsü açar, seçilen durum oyuna yazılır ----

    private void OnStatusClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.DataContext = Panel;
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void OnStatusOptionClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: StatusOption option } && Panel is { } panel)
        {
            panel.Status = option.Value;
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (Panel is not { Game: { } game } panel)
        {
            return;
        }

        var answer = MessageBox.Show(
            Loc.F("'{0}' kütüphaneden kaldırılsın mı? Oyunun dosyalarına dokunulmaz.", game.DisplayName),
            Loc.T("Kaldır"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer == MessageBoxResult.Yes)
        {
            panel.Library.RemoveGameCommand.Execute(game);
        }
    }

    // ---- card menu / resize ----

    private void OnCardSizeMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag, DataContext: DetailCardViewModel card } &&
            Enum.TryParse<CardSize>(tag, out var size))
        {
            Panel?.SetCardSize(card, size);
        }
    }

    private void OnResetLayoutMenuClick(object sender, RoutedEventArgs e) => Panel?.ResetLayout();

    private void OnApplyLayoutToAllMenuClick(object sender, RoutedEventArgs e) => Panel?.ApplyLayoutToAllGames();

    private void OnToggleCardHiddenClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetailCardViewModel card })
        {
            Panel?.ToggleCardHidden(card);
        }
    }

    // ---- the corner handle of a card: width snaps to columns, height to rows ----

    private double _resizeStartWidth;
    private double _resizeStartHeight;
    private double _resizeDx;
    private double _resizeDy;

    private void OnCardResizeStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
    {
        var card = FindAncestor<Border>(sender as DependencyObject, "CardBorder");
        _resizeStartWidth = card?.ActualWidth ?? 0;
        _resizeStartHeight = card?.ActualHeight ?? 0;
        _resizeDx = _resizeDy = 0;
    }

    private void OnCardResizeDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DetailCardViewModel card } || Panel is null ||
            FindChild<MasonryPanel>(CardsHost) is not { ColumnWidthPx: > 0 } masonry)
        {
            return;
        }

        _resizeDx += e.HorizontalChange;
        _resizeDy += e.VerticalChange;
        var gap = MasonryPanel.Spacing;
        var span = (int)Math.Round((_resizeStartWidth + _resizeDx + gap) / (masonry.ColumnWidthPx + gap));
        var rows = (int)Math.Round((_resizeStartHeight + _resizeDy + gap) / (MasonryPanel.RowUnit + gap));
        Panel.SetCardShape(card, span, rows);
        masonry.InvalidateMeasure();
    }

    private void OnCardResizeCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) => Panel?.SaveCardShape();

    private void OnResetCardHeightClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetailCardViewModel card })
        {
            Panel?.ResetCardHeight(card);
            FindChild<MasonryPanel>(CardsHost)?.InvalidateMeasure();
        }
    }

    private static T? FindAncestor<T>(DependencyObject? start, string name) where T : FrameworkElement
    {
        for (var element = start; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is T match && match.Name == name)
            {
                return match;
            }
        }

        return null;
    }

    private void OnSpanMinusClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetailCardViewModel card })
        {
            Panel?.ChangeCardSpan(card, -1);
        }
    }

    private void OnSpanPlusClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetailCardViewModel card })
        {
            Panel?.ChangeCardSpan(card, 1);
        }
    }

    private void OnResizeClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetailCardViewModel card })
        {
            Panel?.ToggleCardSize(card);
        }
    }

    // ---- drag and drop of cards ----

    private void OnGripMouseDown(object sender, MouseButtonEventArgs e) => _gripStart = e.GetPosition(null);

    private void OnGripMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed ||
            sender is not FrameworkElement { DataContext: DetailCardViewModel card } element)
        {
            return;
        }

        var delta = e.GetPosition(null) - _gripStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        DragDrop.DoDragDrop(element, new DataObject(typeof(DetailCardViewModel), card), DragDropEffects.Move);
    }

    private void OnCardDragOver(object sender, DragEventArgs e)
    {
        var dragged = e.Data.GetData(typeof(DetailCardViewModel)) as DetailCardViewModel;
        e.Effects = dragged is null ? DragDropEffects.None : DragDropEffects.Move;

        if (dragged is not null && sender is FrameworkElement { DataContext: DetailCardViewModel target })
        {
            target.IsDropTarget = !ReferenceEquals(dragged, target);
        }

        e.Handled = true;
    }

    private void OnCardDragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetailCardViewModel target })
        {
            target.IsDropTarget = false;
        }
    }

    private void OnCardDrop(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DetailCardViewModel target })
        {
            return;
        }

        target.IsDropTarget = false;

        if (e.Data.GetData(typeof(DetailCardViewModel)) is DetailCardViewModel dragged)
        {
            Panel?.MoveCard(dragged, target);
        }

        e.Handled = true;
    }

    private void OnHostDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(DetailCardViewModel)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>A card dropped on empty space: pin it to the column under the pointer.</summary>
    private void OnHostDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(DetailCardViewModel)) is not DetailCardViewModel dragged)
        {
            return;
        }

        var masonry = FindChild<MasonryPanel>(CardsHost);
        if (masonry is not null &&
            masonry.TryGetColumnAt(e.GetPosition(masonry), out var side, out var lastIndex))
        {
            Panel?.DropCardIntoColumn(dragged, side, lastIndex);
        }

        e.Handled = true;
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            if (FindChild<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lancir.App.Views;

/// <summary>
/// Lancir'ın içinde açılan iletişim kutularının tabanı: pencerenin üstünü karartır ve ortasında bir kart gösterir (görünümü
/// OverlayDialogStyle.xaml'de). Pencere içi bir katman değil, tam üstüne oturan çerçevesiz bir penceredir; çünkü web görünümü ve
/// video, aynı penceredeki WPF katmanlarının üstüne çizilir. Lancir küçültülmüş ya da gizliyse kart tek başına açılır.
/// </summary>
public class OverlayDialog : Window
{
    public static readonly DependencyProperty CardWidthProperty =
        DependencyProperty.Register(nameof(CardWidth), typeof(double), typeof(OverlayDialog), new PropertyMetadata(460.0));

    public static readonly DependencyProperty IsStandaloneProperty =
        DependencyProperty.Register(nameof(IsStandalone), typeof(bool), typeof(OverlayDialog), new PropertyMetadata(false));

    public static readonly DependencyProperty BackdropRadiusProperty =
        DependencyProperty.Register(nameof(BackdropRadius), typeof(CornerRadius), typeof(OverlayDialog), new PropertyMetadata(new CornerRadius(8)));

    private Window? _host;
    private double _scale = 1;

    protected OverlayDialog()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        SetResourceReference(StyleProperty, "OverlayDialogStyle");
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                DialogResult = false;
            }
        };
    }

    public double CardWidth
    {
        get => (double)GetValue(CardWidthProperty);
        set => SetValue(CardWidthProperty, value);
    }

    /// <summary>Üstüne oturacağı görünür bir pencere yok: karartma çizilmez, kart ekranın ortasında durur.</summary>
    public bool IsStandalone
    {
        get => (bool)GetValue(IsStandaloneProperty);
        private set => SetValue(IsStandaloneProperty, value);
    }

    public CornerRadius BackdropRadius
    {
        get => (CornerRadius)GetValue(BackdropRadiusProperty);
        private set => SetValue(BackdropRadiusProperty, value);
    }

    /// <summary>Kutuyu etkin Lancir penceresinin üstünde açar; onaylandıysa true.</summary>
    protected bool ShowOverLancir()
    {
        var main = Application.Current.MainWindow;
        _scale = (main as MainWindow)?.UiZoom ?? 1;
        _host = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w is not OverlayDialog && w.ShowInTaskbar) ?? main;

        if (_host is { IsVisible: true } host && host.WindowState != WindowState.Minimized)
        {
            Owner = host;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            host.LocationChanged += OnHostMoved;
            host.SizeChanged += OnHostMoved;
        }
        else
        {
            IsStandalone = true;
            ShowInTaskbar = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (_host is not null)
            {
                _host.IsVisibleChanged += OnHostShown; // Lancir geri getirilirse kutu arkasında kalmasın
                _host.StateChanged += OnHostMoved;
            }
        }

        return ShowDialog() == true;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("Card") is FrameworkElement card)
        {
            card.LayoutTransform = new ScaleTransform(_scale, _scale); // Lancir'ın arayüz boyutu
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        CoverHost();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(CoverHost, DispatcherPriority.Loaded); // WPF pencereyi yeni ölçeğe göre büyütür; yeniden oturt
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_host is null)
        {
            return;
        }

        _host.LocationChanged -= OnHostMoved;
        _host.SizeChanged -= OnHostMoved;
        _host.StateChanged -= OnHostMoved;
        _host.IsVisibleChanged -= OnHostShown;
    }

    private void OnHostMoved(object? sender, EventArgs e)
    {
        if (IsStandalone)
        {
            Activate();
        }
        else
        {
            CoverHost();
        }
    }

    private void OnHostShown(object sender, DependencyPropertyChangedEventArgs e) => Dispatcher.BeginInvoke(() => Activate());

    /// <summary>Kutuyu sahibinin görünen sınırlarına oturtur (ekran pikseliyle; büyütülmüş pencerede de doğru).</summary>
    private void CoverHost()
    {
        if (IsStandalone || Owner is not { } owner || new WindowInteropHelper(this).Handle is var self && self == IntPtr.Zero)
        {
            return;
        }

        var handle = new WindowInteropHelper(owner).Handle;
        if (DwmGetWindowAttribute(handle, ExtendedFrameBounds, out var r, Marshal.SizeOf<NativeRect>()) != 0 && !GetWindowRect(handle, out r))
        {
            return;
        }

        BackdropRadius = new CornerRadius(owner.WindowState == WindowState.Maximized ? 0 : 8);
        SetWindowPos(self, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, NoZOrder | NoActivate);
    }

    private const int ExtendedFrameBounds = 9;
    private const uint NoZOrder = 0x4;
    private const uint NoActivate = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeRect value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;

namespace Lancir.App.Controls;

// Ayarlar ekranının yapı taşları; görünümleri SettingsStyles.xaml'de. Düzen: sayfa başlığı > grup başlığı > satır
// (solda ad ve kısa açıklama, sağda kontrol). Yeni bir ayar eklerken yalnızca bir SettingRow yazmak yeterlidir; arama da onu bulur.

/// <summary>Ayarlar'ın sol listesine iliştirilen özellikler.</summary>
public static class SettingsNav
{
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.RegisterAttached("Icon", typeof(SymbolRegular), typeof(SettingsNav), new PropertyMetadata(SymbolRegular.Empty));

    /// <summary>Yer dar: liste yalnızca simgelerden oluşur.</summary>
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.RegisterAttached("IsCompact", typeof(bool), typeof(SettingsNav),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>Listenin üstünde başlık ve arama kutusu için bırakılan boşluk.</summary>
    public static readonly DependencyProperty TopSpaceProperty =
        DependencyProperty.RegisterAttached("TopSpace", typeof(double), typeof(SettingsNav), new PropertyMetadata(0.0));

    /// <summary>Aramaya bir şey yazıldı: sayfanın yerinde sonuçlar durur.</summary>
    public static readonly DependencyProperty IsSearchingProperty =
        DependencyProperty.RegisterAttached("IsSearching", typeof(bool), typeof(SettingsNav), new PropertyMetadata(false));

    public static SymbolRegular GetIcon(DependencyObject o) => (SymbolRegular)o.GetValue(IconProperty);
    public static void SetIcon(DependencyObject o, SymbolRegular value) => o.SetValue(IconProperty, value);
    public static bool GetIsCompact(DependencyObject o) => (bool)o.GetValue(IsCompactProperty);
    public static void SetIsCompact(DependencyObject o, bool value) => o.SetValue(IsCompactProperty, value);
    public static double GetTopSpace(DependencyObject o) => (double)o.GetValue(TopSpaceProperty);
    public static void SetTopSpace(DependencyObject o, double value) => o.SetValue(TopSpaceProperty, value);
    public static bool GetIsSearching(DependencyObject o) => (bool)o.GetValue(IsSearchingProperty);
    public static void SetIsSearching(DependencyObject o, bool value) => o.SetValue(IsSearchingProperty, value);
}

/// <summary>Bir ayarlar sayfası: büyük başlık, tek cümlelik açıklama ve altında tek sütun içerik.</summary>
public sealed class SettingsPage : ContentControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingsPage), new PropertyMetadata(""));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingsPage), new PropertyMetadata(""));

    /// <summary>İçerik kendi kaydırmasını yapar ve kalan bütün yeri kaplar (tarama listesi, günlük).</summary>
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(bool), typeof(SettingsPage), new PropertyMetadata(false));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public bool Fill
    {
        get => (bool)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }
}

/// <summary>Başlıklı bir ayar grubu; satırlar tek kartta, aralarında ince çizgiyle durur.</summary>
public sealed class SettingsGroup : ItemsControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingsGroup), new PropertyMetadata(""));

    /// <summary>Açılır bir satırın içindeki alt satırlar: ayrı kart çizilmez.</summary>
    public static readonly DependencyProperty NestedProperty =
        DependencyProperty.Register(nameof(Nested), typeof(bool), typeof(SettingsGroup), new PropertyMetadata(false));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool Nested
    {
        get => (bool)GetValue(NestedProperty);
        set => SetValue(NestedProperty, value);
    }

    protected override bool IsItemItsOwnContainerOverride(object item) => item is UIElement;

    protected override void OnItemsChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(e);
        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i] is SettingRow row)
            {
                row.HasDivider = i > 0;
            }
        }
    }
}

/// <summary>
/// Tek bir ayar: solda adı ve kısa açıklaması, sağda kontrolü. Yer darsa ya da <see cref="Stacked"/> ise kontrol alta geçer;
/// <see cref="Expandable"/> ise içerik ancak satır açılınca görünür. Sağında aç/kapa anahtarı olan satırın her yerine tıklanabilir.
/// </summary>
[TemplatePart(Name = "Header", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "Highlight", Type = typeof(UIElement))]
public sealed class SettingRow : ContentControl
{
    private const double NarrowWidth = 460;

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, _) => ((SettingRow)d).UpdateLayoutMode()));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata(""));

    public static readonly DependencyProperty StackedProperty =
        DependencyProperty.Register(nameof(Stacked), typeof(bool), typeof(SettingRow), new PropertyMetadata(false, (d, _) => ((SettingRow)d).UpdateLayoutMode()));

    public static readonly DependencyProperty ExpandableProperty =
        DependencyProperty.Register(nameof(Expandable), typeof(bool), typeof(SettingRow), new PropertyMetadata(false, (d, _) => ((SettingRow)d).UpdateLayoutMode()));

    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(SettingRow),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty HasDividerProperty =
        DependencyProperty.Register(nameof(HasDivider), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey IsContentBelowKey =
        DependencyProperty.RegisterReadOnly(nameof(IsContentBelow), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));

    public static readonly DependencyProperty IsContentBelowProperty = IsContentBelowKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsClickableKey =
        DependencyProperty.RegisterReadOnly(nameof(IsClickable), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));

    public static readonly DependencyProperty IsClickableProperty = IsClickableKey.DependencyProperty;

    private FrameworkElement? _header;
    private UIElement? _highlight;

    public SettingRow() => SizeChanged += (_, e) =>
    {
        if (e.WidthChanged)
        {
            UpdateLayoutMode();
        }
    };

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public bool Stacked
    {
        get => (bool)GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    public bool Expandable
    {
        get => (bool)GetValue(ExpandableProperty);
        set => SetValue(ExpandableProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public bool HasDivider
    {
        get => (bool)GetValue(HasDividerProperty);
        set => SetValue(HasDividerProperty, value);
    }

    public bool IsContentBelow => (bool)GetValue(IsContentBelowProperty);

    /// <summary>Satırın kendisi de tıklanabilir (aç/kapa anahtarı ya da açılır satır).</summary>
    public bool IsClickable => (bool)GetValue(IsClickableProperty);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_header is not null)
        {
            _header.MouseLeftButtonUp -= OnHeaderClick;
        }

        _header = GetTemplateChild("Header") as FrameworkElement;
        _highlight = GetTemplateChild("Highlight") as UIElement;
        if (_header is not null)
        {
            _header.MouseLeftButtonUp += OnHeaderClick;
        }
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        UpdateLayoutMode();

        // ad yalnızca satırda yazar; ekran okuyucu kontrolün üstündeyken de söylesin
        var control = newContent as Control ?? (newContent as Panel)?.Children.OfType<Control>().FirstOrDefault(c => c is Slider or ComboBox);
        if (control is not null and (not ButtonBase or ToggleButton) && string.IsNullOrEmpty(AutomationProperties.GetName(control)))
        {
            control.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(Title)) { Source = this });
        }
    }

    // satırın kendi karşılığı olmazsa listenin öğesi, içindeki tek düğmenin yerine geçer ve ekran okuyucular düğmeyi göremez
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SettingRow row) : FrameworkElementAutomationPeer(row)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(SettingRow);

        protected override string GetNameCore() => row.Title;
    }

    /// <summary>Aramadan gelindi: satırı görünür yap ve kısa süre vurgula.</summary>
    public void Reveal()
    {
        for (DependencyObject? parent = LogicalTreeHelper.GetParent(this); parent is not null; parent = LogicalTreeHelper.GetParent(parent))
        {
            if (parent is SettingRow { Expandable: true } outer)
            {
                outer.IsExpanded = true;
            }
        }

        if (Expandable)
        {
            IsExpanded = true;
        }

        UpdateLayout();
        BringIntoView();
        _highlight?.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))),
                new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1200))),
                new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2000))),
            },
        });
    }

    private void UpdateLayoutMode()
    {
        var isSwitch = Content is ToggleButton;
        SetValue(IsContentBelowKey, Expandable || Stacked || string.IsNullOrEmpty(Title) || (!isSwitch && ActualWidth is > 0 and < NarrowWidth));
        SetValue(IsClickableKey, Expandable || isSwitch);
    }

    private void OnHeaderClick(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        if (Expandable)
        {
            IsExpanded = !IsExpanded;
            e.Handled = true;
        }
        else if (Content is ToggleButton { IsEnabled: true } toggle)
        {
            toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, toggle.IsChecked != true);
            e.Handled = true;
        }
    }
}

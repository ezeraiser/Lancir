using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Lancir.App.Controls;
using Lancir.App.Services;

namespace Lancir.App.Views;

/// <summary>Ayarlar aramasındaki bir sonuç: ayarın adı ve bulunduğu yer ("Sistem › Bellek ve depolama › Bellek").</summary>
public sealed record SettingsSearchResult(string Title, string Path, string Description, int Section, SettingRow Row);

// Ayarlarda arama ve dar yerde sol listenin simgelere inmesi. Dizin sayfadaki SettingRow'lardan çıkarılır, ayrıca tutulmaz.
public partial class SettingsView
{
    private const double CompactBelow = 700;

    private List<SettingsSearchResult>? _index;

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        var compact = ActualWidth < CompactBelow;
        SettingsNav.SetIsCompact(Sections, compact);
        // Collapsed olmaz: yerleşim sırasında yeniden görünür yapılınca WPF yeni boyutu bildirmiyor, liste başlığın altına kayıyordu
        NavTop.Visibility = compact ? Visibility.Hidden : Visibility.Visible;
        if (compact)
        {
            SearchBox.Clear(); // arama kutusu görünmüyor
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && SearchBox.IsVisible)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var words = Fold(SearchBox.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var searching = words.Length > 0;
        SettingsNav.SetIsSearching(Sections, searching);
        ResultsPanel.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        if (!searching)
        {
            Results.ItemsSource = null;
            return;
        }

        _index ??= BuildIndex();
        var found = _index.Where(r => words.All(Fold($"{r.Title} {r.Description} {r.Path}").Contains))
            .OrderByDescending(r => words.All(Fold(r.Title).Contains)).ToList();
        Results.ItemsSource = found;
        ResultsNote.Text = found.Count == 0 ? Loc.T("Eşleşen ayar yok. Başka bir kelime dene.") : Loc.F("{0} ayar bulundu.", found.Count);
        ResultsPanel.ScrollToTop();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Results.Items.Count > 0)
        {
            Open((SettingsSearchResult)Results.Items[0]!);
            e.Handled = true;
        }
    }

    private void OnResultClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SettingsSearchResult result })
        {
            Open(result);
        }
    }

    private void Open(SettingsSearchResult result)
    {
        SearchBox.Clear();
        Sections.SelectedIndex = result.Section;
        Dispatcher.BeginInvoke(result.Row.Reveal, DispatcherPriority.Loaded); // sayfa yerleşince
    }

    private List<SettingsSearchResult> BuildIndex()
    {
        var index = new List<SettingsSearchResult>();
        var area = "";
        for (var i = 0; i < Sections.Items.Count; i++)
        {
            var tab = (TabItem)Sections.Items[i]!;
            if (tab.Content is null)
            {
                area = tab.Header as string ?? ""; // grup başlığı
                continue;
            }

            Collect(tab, $"{area} › {tab.Header}", i, index);
        }

        return index;
    }

    private static void Collect(DependencyObject parent, string path, int section, List<SettingsSearchResult> index)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            var below = path;
            if (child is SettingsGroup { Title.Length: > 0 } group)
            {
                below = $"{path} › {group.Title}";
            }
            else if (child is SettingRow { Title.Length: > 0 } row)
            {
                index.Add(new SettingsSearchResult(row.Title, path, row.Description ?? "", section, row));
                below = $"{path} › {row.Title}";
            }

            Collect(child, below, section, index);
        }
    }

    /// <summary>Büyük/küçük harf ve aksan ayrımı olmadan arama için: "Görünüm", "gorunum" ve "GÖRÜNÜM" aynı olur.</summary>
    private static string Fold(string text)
    {
        var plain = text.Replace('ı', 'i').Replace('İ', 'i').ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return string.Concat(plain.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
    }
}

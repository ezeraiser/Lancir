using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.App.Services;

namespace Lancir.App.ViewModels;

/// <summary>Açıklamadan otomatik seçilen vurgu: tırnaklı bir övgü ("…" — kaynak) ya da kalın yazılmış kısa bir cümle.</summary>
public sealed record AboutQuote(string Text, string? Source, string Origin);

/// <summary>Dergi yayılımında fragman karesi.</summary>
public sealed record AboutTrailer(string? ThumbnailUrl);

/// <summary>Son yayılım(lar)daki ekran görüntüleri ızgarası.</summary>
public sealed record AboutScreens(IReadOnlyList<string> Urls)
{
    /// <summary>Üç ve daha az görsel tek sütunda geniş durur; fazlası iki sütun.</summary>
    public int Columns => Urls.Count <= 3 ? 1 : 2;

    public int Rows => (Urls.Count + Columns - 1) / Columns;
}

/// <summary>Hakkında kartının iki sayfalık bir yayılımı (dar panelde tek sayfa).</summary>
public sealed partial class AboutSpread : ObservableObject
{
    public AboutSpread(int index, IReadOnlyList<object> left, IReadOnlyList<object> right)
    {
        Index = index;
        Left = left;
        Right = right;
    }

    public int Index { get; }

    public IReadOnlyList<object> Left { get; }

    public IReadOnlyList<object> Right { get; }

    public bool HasRight => Right.Count > 0;

    [ObservableProperty]
    private bool _isCurrent;
}

public sealed partial class GamePanelViewModel
{
    /// <summary>Yayılımın sabit yüksekliği: kart aşağı uzamaz, içerik sayfalara bölünür.</summary>
    public const double SpreadHeight = 560;

    private const double PagePadding = 22;
    private const double BlockGap = 12;
    private const double PageContentHeight = SpreadHeight - 2 * PagePadding;

    /// <summary>Görsel ve klipler bir sayfadan uzun olamaz.</summary>
    public double PageMediaMaxHeight => PageContentHeight - 10;

    /// <summary>Ekran görüntüleri sayfasındaki ızgaranın yüksekliği.</summary>
    public static double ScreensGridHeight => PageContentHeight - 4;

    private static readonly FontFamily SerifFamily = new("Georgia");
    private static readonly FontFamily SansFamily = new("Segoe UI");

    public ObservableCollection<AboutSpread> Spreads { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpreadLabel))]
    [NotifyPropertyChangedFor(nameof(HasManySpreads))]
    private AboutSpread? _currentSpread;

    public string SpreadLabel => CurrentSpread is null ? "" : Loc.F("Yayılım {0} / {1}", CurrentSpread.Index + 1, Spreads.Count);

    public bool HasManySpreads => Spreads.Count > 1;

    /// <summary>İki sayfa yan yana mı (dar panelde tek sayfa).</summary>
    [ObservableProperty]
    private bool _isTwoPage = true;

    /// <summary>Yayılım değişti: +1 ileri, -1 geri (görünüm kayma animasyonu için).</summary>
    public event Action<int>? SpreadTurned;

    /// <summary>Yayılım değişmek üzere (görünüm eski yayılımın anlık görüntüsünü alır).</summary>
    public event Action<int>? SpreadTurning;

    private double _pageWidth;

    /// <summary>Görünüm kartın genişliğini bildirir; sayfa genişliği değişince içerik yeniden bölünür.</summary>
    public void SetSpreadWidth(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var two = width >= 620;
        // sol 22 px, sağ 34 px (sağ sayfada noktalar için yer)
        var page = (two ? (width - 1) / 2 : width) - 56;
        if (two == IsTwoPage && Math.Abs(page - _pageWidth) < 8)
        {
            return;
        }

        IsTwoPage = two;
        _pageWidth = page;
        Paginate();
    }

    /// <summary>Kartın içinde ↓ / tekerlek: sonraki yayılım; sonuncudaysa false (panel kaymaya devam eder).</summary>
    public bool TurnSpread(int step)
    {
        if (CurrentSpread is null)
        {
            return false;
        }

        var target = CurrentSpread.Index + step;
        if (target < 0 || target >= Spreads.Count)
        {
            return false;
        }

        ShowSpread(Spreads[target], step);
        return true;
    }

    [RelayCommand]
    private void GoToSpread(AboutSpread? spread)
    {
        if (spread is not null && spread != CurrentSpread)
        {
            ShowSpread(spread, CurrentSpread is null || spread.Index > CurrentSpread.Index ? 1 : -1);
        }
    }

    private void ShowSpread(AboutSpread spread, int direction)
    {
        SpreadTurning?.Invoke(direction);
        if (CurrentSpread is not null)
        {
            CurrentSpread.IsCurrent = false;
        }

        spread.IsCurrent = true;
        CurrentSpread = spread;
        SpreadTurned?.Invoke(direction);
    }

    // ---- sayfalama ----

    /// <summary>Açıklama, fragman, otomatik alıntı ve ekran görüntülerini sayfalara, sayfaları yayılımlara böler.</summary>
    private void Paginate()
    {
        var keepIndex = CurrentSpread?.Index ?? 0;
        Spreads.Clear();
        CurrentSpread = null;
        if (_pageWidth <= 0)
        {
            return;
        }

        var pages = new List<List<object>>();
        var page = new List<object>();
        var used = 0.0;

        void Flush()
        {
            if (page.Count > 0)
            {
                pages.Add(page);
                page = [];
                used = 0;
            }
        }

        foreach (var item in BuildFlow())
        {
            if (item is AboutScreens screens)
            {
                Flush();
                foreach (var chunk in screens.Urls.Chunk(6))
                {
                    pages.Add([new AboutScreens(chunk)]);
                }

                continue;
            }

            var pending = item;
            while (pending is not null)
            {
                var height = Estimate(pending);
                var room = PageContentHeight - used;
                if (height <= room)
                {
                    page.Add(pending);
                    used += height + BlockGap;
                    pending = null;
                }
                else if (pending is AboutText text && text.Kind is AboutBlockKind.Paragraph or AboutBlockKind.Bullet && room > 70
                         && SplitToFit(text, room) is { } split)
                {
                    page.Add(split.First);
                    Flush();
                    pending = split.Remainder;
                }
                else if (page.Count == 0)
                {
                    page.Add(pending); // tek başına sayfadan uzun: kırpılmadan sığdırılır (görseller MaxHeight ile)
                    Flush();
                    pending = null;
                }
                else
                {
                    Flush();
                }
            }
        }

        Flush();

        // iki sayfalı düzende son ekran görüntüsü sayfası tek kalırsa (sağ sayfa boş), görseller iki sayfaya bölünür
        if (IsTwoPage && pages.Count % 2 == 1 && pages[^1] is [AboutScreens { Urls.Count: > 1 } last])
        {
            var half = (last.Urls.Count + 1) / 2;
            pages[^1] = [new AboutScreens(last.Urls.Take(half).ToList())];
            pages.Add([new AboutScreens(last.Urls.Skip(half).ToList())]);
        }

        OnPropertyChanged(nameof(HeroImage));
        OnPropertyChanged(nameof(ShowHeroClip));

        var per = IsTwoPage ? 2 : 1;
        for (var i = 0; i < pages.Count; i += per)
        {
            Spreads.Add(new AboutSpread(i / per, pages[i], per == 2 && i + 1 < pages.Count ? pages[i + 1] : []));
        }

        OnPropertyChanged(nameof(HasManySpreads));
        if (Spreads.Count > 0)
        {
            var spread = Spreads[Math.Clamp(keepIndex, 0, Spreads.Count - 1)];
            spread.IsCurrent = true;
            CurrentSpread = spread;
            SpreadTurned?.Invoke(0);
        }
    }

    /// <summary>
    /// Akış: uyarı, giriş paragrafı (büyük), otomatik alıntı, fragman, açıklamanın geri kalanı, ekran görüntüleri.
    /// </summary>
    private List<object> BuildFlow()
    {
        var flow = new List<object>();
        var blocks = AboutBlocks.ToList();
        flow.AddRange(blocks.OfType<AboutNotice>());
        var rest = blocks.Where(b => b is not AboutNotice).ToList();

        var quote = FindQuote(rest, out var quoteBlock);
        if (quoteBlock is not null)
        {
            rest.Remove(quoteBlock); // ayrı satırdaki vurgu alıntı kutusuna taşınır
        }

        var leadIndex = rest.FindIndex(b => b is AboutText { Kind: AboutBlockKind.Paragraph });
        if (leadIndex >= 0)
        {
            // giriş paragrafından önceki başlıklar/görseller önce gelir
            flow.AddRange(rest.Take(leadIndex));
            var lead = (AboutText)rest[leadIndex];
            flow.Add(lead with { Kind = AboutBlockKind.Lead });
            rest = rest.Skip(leadIndex + 1).ToList();
        }

        if (quote is not null)
        {
            flow.Add(quote);
        }

        if (!string.IsNullOrWhiteSpace(TrailerUrl))
        {
            flow.Add(new AboutTrailer(TrailerThumbnailUrl));
        }

        flow.AddRange(rest);
        if (Screenshots.Count > 0)
        {
            flow.Add(new AboutScreens(Screenshots.ToList()));
        }

        return flow;
    }

    // “Övgü cümlesi” — Kaynak   ya da   "Övgü" - Kaynak
    private static readonly Regex PraiseRegex = new(
        "[\"“”„«]([^\"“”„«»\\n]{12,160})[\"“”»]\\s*[-–—―]\\s*([^\\n.;]{2,40})",
        RegexOptions.Compiled);

    /// <summary>Açıklamadaki vurguyu bulur: önce tırnaklı övgü + kaynak, sonra kalın yazılmış kısa satır.</summary>
    private static AboutQuote? FindQuote(List<object> blocks, out object? movedBlock)
    {
        movedBlock = null;
        foreach (var block in blocks.OfType<AboutText>())
        {
            var match = PraiseRegex.Match(block.Text);
            if (match.Success)
            {
                var whole = match.Value.Length >= block.Text.Trim().Length - 2;
                if (whole)
                {
                    movedBlock = block;
                }

                return new AboutQuote(match.Groups[1].Value.Trim(), match.Groups[2].Value.Trim(), Loc.T("Açıklamadaki tırnaklı övgüden otomatik seçildi"));
            }
        }

        var emphasis = blocks.OfType<AboutText>().FirstOrDefault(b => b.Kind == AboutBlockKind.Emphasis && b.Text.Length is >= 12 and <= 160);
        if (emphasis is not null)
        {
            movedBlock = emphasis;
            return new AboutQuote(emphasis.Text, null, Loc.T("Açıklamada kalın yazılmış cümleden otomatik seçildi"));
        }

        return null;
    }

    // ---- yükseklik tahmini (görünümdeki yazı tipleriyle ölçülür) ----

    private double Estimate(object block) => block switch
    {
        AboutText { Kind: AboutBlockKind.Lead } t => Measure(t.Text, SerifFamily, 19, 27, _pageWidth) + 14,
        AboutText { Kind: AboutBlockKind.Heading } t => Measure(t.Text.ToUpperInvariant(), SansFamily, 12, 17, _pageWidth, FontWeights.Bold) + 4,
        AboutText { Kind: AboutBlockKind.Bullet } t => Measure(t.Text, SansFamily, 13.5, 21, _pageWidth - 12),
        AboutText { Kind: AboutBlockKind.Emphasis } t => Measure(t.Text, SansFamily, 13.5, 21, _pageWidth, FontWeights.SemiBold),
        AboutText t => Measure(t.Text, SansFamily, 13.5, 21, _pageWidth),
        AboutQuote q => Measure("“" + q.Text + "”", SerifFamily, 17, 24, _pageWidth - 17, FontWeights.Normal, FontStyles.Italic) + (q.Source is null ? 18 : 36),
        AboutTrailer => Math.Min(_pageWidth * 9 / 16, PageMediaMaxHeight),
        AboutClip c => Math.Min(_pageWidth * c.ThumbHeight / Math.Max(1, c.ThumbWidth), PageMediaMaxHeight),
        AboutImage i => Math.Min(_pageWidth * i.AspectRatio, PageMediaMaxHeight),
        AboutNotice n => Measure(n.Text, SansFamily, 12, 16, _pageWidth - 110) + 24,
        _ => 40,
    };

    private static double Measure(string text, FontFamily family, double size, double lineHeight, double width,
        FontWeight? weight = null, FontStyle? style = null)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(family, style ?? FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, Brushes.White, 1.0)
        {
            MaxTextWidth = Math.Max(40, width),
            LineHeight = lineHeight,
        };
        return formatted.Height;
    }

    /// <summary>Sayfaya sığmayan paragrafı kelime sınırından ikiye böler: ilk parça kalan yere sığar.</summary>
    private (AboutText First, AboutText Remainder)? SplitToFit(AboutText text, double room)
    {
        var words = text.Text.Split(' ');
        int lo = 1, hi = words.Length - 1, best = 0;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (Estimate(text with { Text = string.Join(' ', words.Take(mid)) }) <= room)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (best < 4)
        {
            return null;
        }

        var restText = string.Join(' ', words.Skip(best));
        var restKind = text.Kind == AboutBlockKind.Bullet ? AboutBlockKind.Paragraph : text.Kind;
        return (text with { Text = string.Join(' ', words.Take(best)) }, new AboutText(restKind, restText));
    }

    // ---- hareketli başlık ----

    /// <summary>Başlığın arkasında döngüyle oynayan klip (açıklamadaki ilk indirilmiş klip).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowHeroClip))]
    private AboutClip? _heroClip;

    /// <summary>Kullanıcı başlıktaki düğmeyle duraklattı (yalnızca bu oturum).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowHeroClip))]
    private bool _isHeroPaused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowHeroClip))]
    private bool _isAnimatedHeaderEnabled = true;

    public bool ShowHeroClip => HeroImage is not null && IsAnimatedHeaderEnabled;

    /// <summary>Başlığın arkasındaki sabit görsel: ilk ekran görüntüsü (klip oynatılmaz).</summary>
    public string? HeroImage => Screenshots.FirstOrDefault();

    [RelayCommand]
    private void ToggleHeroPause() => IsHeroPaused = !IsHeroPaused;

    private void SetHeroClip(AboutClip? source)
    {
        HeroClip?.Dispose();
        HeroClip = null; // başlık artık sabit görsel kullanıyor; klip oynatılmıyor
    }

    /// <summary>Görünüm çağırır: pencere önde ve panel görünürken, ayar açık ve duraklatılmamışsa başlık klibi oynar.</summary>
    public void SetHeroPlaying(bool canPlay) =>
        HeroClip?.SetPlaying(canPlay && IsAnimatedHeaderEnabled && !IsHeroPaused);

    private void LoadHeaderSetting() => IsAnimatedHeaderEnabled = _settingsService.Load().AnimatedPanelHeader;
}

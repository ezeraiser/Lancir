using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.App.Services;
using Lancir.Core.Services;
using Lancir.Core.Steam;

namespace Lancir.App.ViewModels;

/// <summary>One row of the achievements card.</summary>
public sealed record AchievementItem(
    string Name,
    string Description,
    string? IconUrl,
    bool IsAchieved,
    string DateText,
    string RarityText,
    bool IsRare,
    string Tooltip,
    string ApiName = "",
    bool IsManual = false,
    string? ProgressText = null,
    double ProgressPercent = 0)
{
    /// <summary>İlerleme çubuğu yalnızca kilitli ve ilerleme bilgisi olan başarımda gösterilir.</summary>
    public bool HasProgress => !IsAchieved && ProgressText is not null;

    /// <summary>Elle işaret yalnızca kilitli olana konur ya da elle konmuş olandan kaldırılır.</summary>
    public bool CanToggle => !IsAchieved || IsManual;
}

/// <summary>The "Başarımlar" card: Steam achievements of the selected game (cached locally, refreshed on demand).</summary>
public sealed partial class GamePanelViewModel
{
    /// <summary>How many rows the card shows until "show all" is clicked.</summary>
    private const int CollapsedAchievementCount = 8;

    /// <summary>A global unlock rate below this (percent) marks an achievement as rare.</summary>
    private const double RareThreshold = 10;

    private IReadOnlyList<SteamAchievement> _achievements = [];

    /// <summary>The rows currently shown (filtered, and cut to a few unless expanded).</summary>
    public ObservableCollection<AchievementItem> VisibleAchievements { get; } = [];

    [ObservableProperty]
    private string _achievementsSummary = "";

    /// <summary>Share of unlocked achievements, 0-100 (drives the progress bar).</summary>
    [ObservableProperty]
    private double _achievementsPercent;

    /// <summary>Explains why there is nothing to show (no key, private profile, no achievements...); null when the list is shown.</summary>
    [ObservableProperty]
    private string? _achievementsMessage;

    [ObservableProperty]
    private string? _achievementsUpdatedText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshAchievements))]
    private bool _isAchievementsBusy;

    [ObservableProperty]
    private bool _hasAchievements;

    [ObservableProperty]
    private bool _showOnlyLockedAchievements;

    [ObservableProperty]
    private bool _showAllAchievements;

    /// <summary>The "show all (N)" / "show less" toggle is only needed when the list is longer than the collapsed size.</summary>
    [ObservableProperty]
    private bool _canExpandAchievements;

    [ObservableProperty]
    private string _expandAchievementsText = "";

    public bool CanRefreshAchievements => !IsAchievementsBusy;

    partial void OnShowOnlyLockedAchievementsChanged(bool value) => RebuildVisibleAchievements();

    partial void OnShowAllAchievementsChanged(bool value) => RebuildVisibleAchievements();

    [RelayCommand]
    private Task RefreshAchievementsAsync() => LoadAchievementsAsync(refresh: true);

    [RelayCommand]
    private void ToggleAllAchievements() => ShowAllAchievements = !ShowAllAchievements;

    /// <summary>Loads the card's data: the local cache first (no network), Steam when there is none or <paramref name="refresh"/>.</summary>
    private async Task LoadAchievementsAsync(bool refresh)
    {
        var game = _game;
        if (game is null)
        {
            ApplyAchievements(AchievementsView.Empty(AchievementsStatus.NoSteamId));
            return;
        }

        IsAchievementsBusy = true;
        try
        {
            var view = await Library.Service.GetAchievementsAsync(
                game.SteamAppId, game.DisplayName, refresh, folderPath: game.FolderPath, executablePath: game.ExecutablePath);
            if (_game?.Id != game.Id)
            {
                return; // the user switched games meanwhile
            }

            ApplyAchievements(view);
        }
        catch (Exception ex)
        {
            if (_game?.Id == game.Id)
            {
                _achievements = [];
                AchievementsMessage = Loc.F("Başarımlar alınamadı: {0}", ex.Message);
                RebuildVisibleAchievements();
            }
        }
        finally
        {
            IsAchievementsBusy = false;
        }
    }

    private int _achievementsAppId;

    private bool _loadingToastStyle;

    /// <summary>Seçenekler: ilk öğe "genel ayarı kullan", sonrakiler stiller (sırası <see cref="Views.AchievementToast.StyleIds"/>).</summary>
    public IReadOnlyList<string> ToastStyleChoices { get; } =
        new[] { Loc.T("Genel ayar") }.Concat(Views.AchievementToast.StyleIds.Select(Views.AchievementToast.StyleName)).ToList();

    [ObservableProperty]
    private int _toastStyleChoiceIndex;

    /// <summary>Stil seçici yalnızca başarım kimliği bilinen oyunda gösterilir.</summary>
    [ObservableProperty]
    private bool _canPickToastStyle;

    partial void OnToastStyleChoiceIndexChanged(int value)
    {
        if (_loadingToastStyle || _achievementsAppId == 0)
        {
            return;
        }

        var settings = _settingsService.Load();
        settings.AchievementToastStyleByGame ??= [];
        if (value <= 0)
        {
            settings.AchievementToastStyleByGame.Remove(_achievementsAppId);
        }
        else
        {
            settings.AchievementToastStyleByGame[_achievementsAppId] = Views.AchievementToast.StyleIds[value - 1];
        }

        _settingsService.Save(settings);
    }

    public IReadOnlyList<string> GameToastPositionChoices { get; } =
        new[] { Loc.T("Genel ayar") }.Concat(new[] { "Sağ alt", "Sol alt", "Sağ üst", "Sol üst", "Üst orta", "Alt orta", "Ekran ortası" }.Select(Loc.T)).ToList();

    private static readonly int[] GameToastScales = [75, 100, 125, 150];

    public IReadOnlyList<string> GameToastScaleChoices { get; } =
        new[] { Loc.T("Genel ayar") }.Concat(GameToastScales.Select(x => $"%{x}")).ToList();

    public IReadOnlyList<string> GameToastSoundChoices { get; } = [Loc.T("Genel ayar"), Loc.T("Kapalı")];

    [ObservableProperty]
    private int _gameToastPositionIndex;

    [ObservableProperty]
    private int _gameToastScaleIndex;

    [ObservableProperty]
    private int _gameToastSoundIndex;

    [ObservableProperty]
    private bool _gameToastMuteProgress;

    partial void OnGameToastPositionIndexChanged(int value) => SaveGameToast();

    partial void OnGameToastScaleIndexChanged(int value) => SaveGameToast();

    partial void OnGameToastSoundIndexChanged(int value) => SaveGameToast();

    partial void OnGameToastMuteProgressChanged(bool value) => SaveGameToast();

    private void SaveGameToast()
    {
        if (_loadingToastStyle || _achievementsAppId == 0)
        {
            return;
        }

        var options = new GameToastOptions
        {
            Position = GameToastPositionIndex > 0 ? ToastSettings.Positions[GameToastPositionIndex - 1] : null,
            Scale = GameToastScaleIndex > 0 ? GameToastScales[GameToastScaleIndex - 1] : null,
            Sound = GameToastSoundIndex == 1 ? false : null,
            MuteProgress = GameToastMuteProgress,
        };
        var settings = _settingsService.Load();
        settings.AchievementToastByGame ??= [];
        if (options.IsDefault)
        {
            settings.AchievementToastByGame.Remove(_achievementsAppId);
        }
        else
        {
            settings.AchievementToastByGame[_achievementsAppId] = options;
        }

        _settingsService.Save(settings);
    }

    private void LoadToastStyleChoice()
    {
        _loadingToastStyle = true;
        GameToastOptions? game = null;
        _settingsService.Load().AchievementToastByGame?.TryGetValue(_achievementsAppId, out game);
        GameToastPositionIndex = game?.Position is { } pos ? Math.Max(0, Array.IndexOf(ToastSettings.Positions, pos) + 1) : 0;
        GameToastScaleIndex = game?.Scale is { } sc ? Math.Max(0, Array.IndexOf(GameToastScales, sc) + 1) : 0;
        GameToastSoundIndex = game?.Sound == false ? 1 : 0;
        GameToastMuteProgress = game?.MuteProgress ?? false;
        CanPickToastStyle = _achievementsAppId != 0;
        var map = _settingsService.Load().AchievementToastStyleByGame;
        var index = _achievementsAppId != 0 && map is not null && map.TryGetValue(_achievementsAppId, out var id)
            ? Array.IndexOf(Views.AchievementToast.StyleIds, id) + 1
            : 0;
        ToastStyleChoiceIndex = Math.Max(0, index);
        _loadingToastStyle = false;
    }

    /// <summary>Başarıma tıklayınca elle "açıldı" işareti konur ya da kaldırılır (Steam'de ya da yerel dosyada açık olana dokunulmaz).</summary>
    [RelayCommand]
    private async Task ToggleManualAchievementAsync(AchievementItem? item)
    {
        if (item is null || !item.CanToggle || _achievementsAppId == 0 || _game is null)
        {
            return;
        }

        var appId = _achievementsAppId;
        var source = _achievements.FirstOrDefault(a => a.ApiName == item.ApiName);
        var added = ManualAchievements.Toggle(appId, item.ApiName);
        if (added)
        {
            AchievementHistory.Add(new AchievementHistoryEntry(
                DateTime.UtcNow, appId, _game.DisplayName, item.ApiName, item.Name, source?.IconUrl, "manual"));
        }
        else
        {
            AchievementHistory.Remove(appId, item.ApiName, "manual");
        }

        await LoadAchievementsAsync(refresh: false);
    }

    // ---- başarım şeması onarımı (Goldberg/GSE steam_settings\achievements.json) ----

    private SchemaPlan? _schemaPlan;

    /// <summary>Onar düğmesi: steam_settings var ve şema yok ya da eksik.</summary>
    [ObservableProperty]
    private bool _canRepairSchema;

    /// <summary>Düğmenin üstündeki açıklama (ne eksik, ne yapılacak).</summary>
    [ObservableProperty]
    private string _schemaRepairText = "";

    private void UpdateSchemaPlan(IReadOnlyList<SteamAchievement> items)
    {
        _schemaPlan = null;
        CanRepairSchema = false;
        SchemaRepairText = "";
        if (_game is null || items.Count == 0 || !_settingsService.Load().ReadLocalAchievements)
        {
            return;
        }

        var plan = AchievementSchemaRepair.Inspect(_game.FolderPath, _game.ExecutablePath, items);
        _schemaPlan = plan;
        switch (plan.Status)
        {
            case SchemaStatus.Missing:
                CanRepairSchema = true;
                SchemaRepairText = Loc.T("Bu oyunda Goldberg/GSE katmanı var ama başarım şeması (steam_settings\\achievements.json) yok: oyun başarım açılsa da kaydetmez. Şemayı Steam'in listesinden oluşturabilirsin.");
                break;
            case SchemaStatus.Partial:
                CanRepairSchema = true;
                SchemaRepairText = Loc.F("Başarım şeması eksik: {0} başarım dosyada yok. Eksikler eklenebilir (mevcut girdilere dokunulmaz, dosya yedeklenir).", plan.Missing);
                break;
        }
    }

    [RelayCommand]
    private void RepairSchema()
    {
        if (_schemaPlan is not { } plan || _game is null || _achievements.Count == 0)
        {
            return;
        }

        var question = Loc.F(
            "Şu dosya {0} başarımla {1}:\n\n{2}\n\nBu, oyun klasörüne yazar (Lancir normalde yazmaz). Simgeler indirilmez. Var olan dosya yedeklenir. Devam edilsin mi?",
            plan.Missing, plan.Status == SchemaStatus.Missing ? Loc.T("oluşturulacak") : Loc.T("tamamlanacak"), plan.SchemaPath ?? "");
        if (System.Windows.MessageBox.Show(question, Loc.T("Başarım şemasını onar"),
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var result = AchievementSchemaRepair.Apply(plan, _achievements);
            var log = App.Services?.GetService(typeof(DebugLogService)) as DebugLogService;
            if (result is null)
            {
                SchemaRepairText = Loc.T("Şema yazılamadı.");
                return;
            }

            log?.Log($"Başarım şeması yazıldı: {result.Path} (+{result.Added})" + (result.BackupPath is null ? "" : $", yedek: {result.BackupPath}"));
            UpdateSchemaPlan(_achievements);
            SchemaRepairText = Loc.F("Şema yazıldı: {0} başarım eklendi. Oyunu yeniden başlat; bundan sonra açılan başarımlar kaydedilir.", result.Added);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            SchemaRepairText = Loc.F("Şema yazılamadı: {0}", ex.Message);
        }
    }

    private void ApplyAchievements(AchievementsView view)
    {
        _achievementsAppId = view.AppId;
        LoadToastStyleChoice();
        _achievements = view.Items;
        HasAchievements = view.Items.Count > 0;
        UpdateSchemaPlan(view.Items);

        var unlocked = view.Items.Count(a => a.Achieved);
        AchievementsSummary = view.Items.Count > 0
            ? Loc.F("{0} / {1} açıldı", unlocked, view.Items.Count)
            : "";
        AchievementsPercent = view.Items.Count > 0 ? 100.0 * unlocked / view.Items.Count : 0;

        // Shown above the list when Steam could not be asked but an older copy exists.
        var staleNote = view.FromCache && view.Status is not (AchievementsStatus.Ok or AchievementsStatus.NoAchievements)
            ? AchievementsMessageFor(view.Status)
            : null;
        AchievementsMessage = view.Status is AchievementsStatus.Ok ? staleNote : AchievementsMessageFor(view.Status);
        AchievementsUpdatedText = view.FetchedUtc is { } fetched
            ? Loc.F("Güncelleme: {0}", TimeText.Relative(fetched))
            : null;

        RebuildVisibleAchievements();
    }

    private void RebuildVisibleAchievements()
    {
        IEnumerable<SteamAchievement> source = _achievements;
        if (ShowOnlyLockedAchievements)
        {
            source = source.Where(a => !a.Achieved);
        }

        var all = source.ToList();
        CanExpandAchievements = all.Count > CollapsedAchievementCount;
        ExpandAchievementsText = ShowAllAchievements
            ? Loc.T("Daha az göster")
            : Loc.F("Tümünü göster ({0})", all.Count);

        VisibleAchievements.Clear();
        foreach (var achievement in ShowAllAchievements ? all : all.Take(CollapsedAchievementCount))
        {
            VisibleAchievements.Add(ToItem(achievement));
        }
    }

    private static AchievementItem ToItem(SteamAchievement a)
    {
        // Steam gives no text for a hidden achievement until it is unlocked.
        var hiddenLocked = a.Hidden && !a.Achieved && string.IsNullOrWhiteSpace(a.Description);
        var description = hiddenLocked ? Loc.T("Gizli başarım") : a.Description;
        var rarity = a.GlobalPercent is { } p ? Loc.F("%{0}", p.ToString("0.#", AppLanguage.Culture)) : "";
        var date = a.UnlockedUtc is { } unlocked ? TimeText.Date(unlocked) : "";
        var tooltip = a.GlobalPercent is { } percent
            ? Loc.F("Oyuncuların %{0}'i bu başarımı açtı", percent.ToString("0.#", AppLanguage.Culture))
            : a.Name;

        string? progressText = null;
        double progressPercent = 0;
        if (a.Progress is { } cur)
        {
            progressText = a.MaxProgress is { } max
                ? $"{cur.ToString("0.#", AppLanguage.Culture)} / {max.ToString("0.#", AppLanguage.Culture)}"
                : cur.ToString("0.#", AppLanguage.Culture);
            progressPercent = a.MaxProgress is { } m && m > 0 ? Math.Clamp(100 * cur / m, 0, 100) : 0;
        }

        if (a.IsManual)
        {
            date = Loc.F("{0} · elle", date);
            tooltip = Loc.T("Elle işaretlendi. Kaldırmak için tıklayın.");
        }
        else if (!a.Achieved)
        {
            tooltip += Environment.NewLine + Loc.T("Açıldı olarak işaretlemek için tıklayın.");
        }

        return new AchievementItem(
            a.Name,
            description,
            a.Achieved ? a.IconUrl : a.IconGrayUrl ?? a.IconUrl,
            a.Achieved,
            date,
            rarity,
            a.GlobalPercent is < RareThreshold,
            tooltip,
            a.ApiName,
            a.IsManual,
            progressText,
            progressPercent);
    }

    private static string? AchievementsMessageFor(AchievementsStatus status) => status switch
    {
        AchievementsStatus.NotConfigured => Loc.T("Başarımlar için Ayarlar'dan Steam profilinizi ve API anahtarınızı girin."),
        AchievementsStatus.NoSteamId => Loc.T("Bu oyun Steam ile eşleşmemiş. Düzenle penceresinden Steam kimliğini girin veya \"Steam'den\" ile eşleştirin."),
        AchievementsStatus.NoAchievements => Loc.T("Bu oyunda Steam başarımı yok."),
        AchievementsStatus.Private => SteamMessages.For(SteamFetchStatus.Private),
        AchievementsStatus.InvalidKey => SteamMessages.For(SteamFetchStatus.InvalidKey),
        AchievementsStatus.ProfileNotFound => SteamMessages.For(SteamFetchStatus.ProfileNotFound),
        AchievementsStatus.Failed => SteamMessages.For(SteamFetchStatus.Failed),
        _ => null,
    };
}

using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.App.Services;
using Lancir.Core.Models;
using Lancir.Core.OptiScaler;
using Lancir.Core.Services;

namespace Lancir.App.ViewModels;

/// <summary>
/// OptiScaler sayfası: ortak OptiScaler klasörünü bulur ve oradaki Yönetici'nin sayfasını Lancir'ın içinde açar
/// (görünüm: <c>Views/OptiScalerView</c>). Klasör bulunamazsa kullanıcıdan istenir. İki örneği vardır: sol menüdeki sayfa
/// (bütün oyunlar) ve oyun panelindeki sekme (yalnızca seçili oyun).
/// </summary>
public sealed partial class OptiScalerViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly Func<IReadOnlyList<LibraryGame>> _library;

    public OptiScalerViewModel(SettingsService settingsService, Func<IReadOnlyList<LibraryGame>> library)
    {
        _settingsService = settingsService;
        _library = library;
    }

    public SettingsService Settings => _settingsService;

    /// <summary>Sayfa açılamıyorsa nedeni; açıkken null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(IsPageShown))]
    private string? _problem;

    public bool HasProblem => Problem is not null;

    /// <summary>Panelde başka oyuna geçildi ama önceki oyunun değişiklikleri kaydedilmedi: kullanıcıya sorulan metin, yoksa null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingChanges), nameof(IsPageShown))]
    private string? _pendingChanges;

    public bool HasPendingChanges => PendingChanges is not null;

    // tarayıcı alanı WPF öğelerinin üstünde çizilir; ileti gösterilirken gizlenmesi gerekir
    public bool IsPageShown => !HasProblem && !HasPendingChanges;

    /// <summary>Sayfadaki kaydedilmemiş değişiklik sayısı.</summary>
    [ObservableProperty]
    private int _unsavedChanges;

    /// <summary>Gösterilecek oyun; null ise oyun listesi.</summary>
    public OptiScalerStatus? RequestedGame { get; set; }

    /// <summary>Sayfada şu anda açık olan oyunun exe klasörü.</summary>
    public string? ShownFolder { get; set; }

    /// <summary>Kaydedilmemiş değişikliklerin oyununa dönülmek istendi; değer exe klasörüdür.</summary>
    public event Action<string>? GameRequested;

    /// <summary>Sayfa zaten açıkken başka bir oyun istendi ya da klasör değişti.</summary>
    public event Action? OpenRequested;

    public void Open(OptiScalerStatus? game)
    {
        RequestedGame = game;
        OpenRequested?.Invoke();
    }

    [RelayCommand]
    private void ReturnToChanges()
    {
        if (ShownFolder is { } folder)
        {
            GameRequested?.Invoke(folder);
        }
    }

    [RelayCommand]
    private void DiscardChanges()
    {
        UnsavedChanges = 0;
        OpenRequested?.Invoke();
    }

    public static string? ExeFolderOf(LibraryGame? game)
    {
        try
        {
            return string.IsNullOrWhiteSpace(game?.ExecutablePath) ? null : Path.GetDirectoryName(game.ExecutablePath);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Exe klasörü → oyunun Lancir'daki adı (sayfadaki listede klasör adı yerine bu görünür).</summary>
    public IReadOnlyDictionary<string, string> GameNames()
    {
        var names = new Dictionary<string, string>();
        foreach (var game in _library())
        {
            if (ExeFolderOf(game) is { Length: > 0 } folder)
            {
                names.TryAdd(OptiScalerGame.IdOf(folder), game.DisplayName);
            }
        }

        return names;
    }

    /// <summary>Açılan oyunun kendi ortak klasörü, yoksa kullanıcının seçtiği, yoksa oyunların kullandığı; hiçbiri yoksa null.</summary>
    public Task<string?> FindFolderAsync()
    {
        string?[] known = [RequestedGame?.SharedFolder, _settingsService.Load().OptiScalerFolder];
        var folders = _library().Select(ExeFolderOf).OfType<string>().Where(f => f.Length > 0).ToList();
        return Task.Run(() => known.FirstOrDefault(f => f is not null && HasManager(f)) ?? OptiScalerStatus.FindSharedFolder(folders));
    }

    [RelayCommand]
    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Ortak OptiScaler klasörünü seç") };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (!HasManager(dialog.FolderName))
        {
            Problem = Loc.F("Bu klasörde \"{0}\" yok: {1}", ManagerPage.ExeName, dialog.FolderName);
            return;
        }

        var settings = _settingsService.Load();
        settings.OptiScalerFolder = dialog.FolderName;
        _settingsService.Save(settings);
        OpenRequested?.Invoke();
    }

    private static bool HasManager(string folder) => File.Exists(Path.Combine(folder, ManagerPage.ExeName));
}

using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.App.Services;
using Lancir.Core.Scanning;
using Lancir.Core.Services;
using Microsoft.Win32;

namespace Lancir.App.ViewModels;

/// <summary>
/// "Oyun ayarları" sekmesi: eski Düzenle penceresinin alanları (ad, açıklama, türler, exe, Steam) ve başlatma ayarları.
/// Her değişiklik kısa bir gecikmeyle kendiliğinden kaydedilir.
/// </summary>
public sealed partial class GamePanelViewModel
{
    /// <summary>Oyun ayarları içindeki alt sekme: "info" (Bilgiler) veya "launch" (Başlatma).</summary>
    [ObservableProperty]
    private string _settingsSubTab = "info";

    [RelayCommand]
    private void SelectSettingsSubTab(string? key) => SettingsSubTab = key ?? "info";

    /// <summary>Oyun ayarlarını açar (kütüphanedeki "Detaylar / Düzenle" menüsü buraya gelir).</summary>
    public void OpenGameSettings(string subTab = "info")
    {
        foreach (var tab in Tabs.Where(t => t.Key == "settings" && !t.IsEnabled))
        {
            tab.IsEnabled = true;
            SaveTabVisibility();
        }

        SettingsSubTab = subTab;
        SelectedTab = "settings";
    }

    public string EditName
    {
        get => _game?.Game.DisplayName ?? "";
        set
        {
            // boş ad kaydedilmez; alan boşken eski ad kalır
            if (_game is null || string.IsNullOrWhiteSpace(value) || _game.Game.DisplayName == value.Trim())
            {
                return;
            }

            _game.Game.DisplayName = value.Trim();
            _game.DisplayName = _game.Game.DisplayName;
            QueueSave();
        }
    }

    public string? EditDescription
    {
        get => _game?.Game.Description;
        set
        {
            if (_game is null)
            {
                return;
            }

            var cleaned = string.IsNullOrWhiteSpace(value) ? null : value;
            if (_game.Game.Description == cleaned)
            {
                return;
            }

            _game.Game.Description = cleaned;
            _game.Game.DescriptionRich = null; // elle yazılan açıklama zengin metnin yerini alır
            OnPropertyChanged();
            RebuildAbout();
            QueueSave();
        }
    }

    public string? EditGenres
    {
        get => _game?.Game.Genres;
        set
        {
            if (_game is null)
            {
                return;
            }

            var cleaned = string.IsNullOrWhiteSpace(value) ? null : value;
            if (_game.Game.Genres == cleaned)
            {
                return;
            }

            _game.Game.Genres = cleaned;
            OnPropertyChanged();
            RebuildGenres();
            QueueSave();
        }
    }

    public string? EditExecutablePath
    {
        get => _game?.Game.ExecutablePath;
        set
        {
            if (_game is null)
            {
                return;
            }

            var cleaned = string.IsNullOrWhiteSpace(value) ? null : value.Trim().Trim('"');
            if (_game.Game.ExecutablePath == cleaned)
            {
                return;
            }

            _game.Game.ExecutablePath = cleaned;
            if (string.IsNullOrWhiteSpace(_game.Game.FolderPath) && cleaned is not null)
            {
                // exe'siz eklenen oyun (örn. Steam'den) exe seçilince klasörünü de alır
                _game.Game.FolderPath = Path.GetDirectoryName(cleaned) ?? "";
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(EditFolderPath));
            _game.ReloadFromGame(); // HasExecutable, CanLaunch, süre takibi uyarısı
            RebuildFacts();
            QueueSave();
        }
    }

    public string EditFolderPath => _game?.Game.FolderPath ?? "";

    /// <summary>"Exe'yi Steam'den bul" sonucunun açıklaması.</summary>
    [ObservableProperty]
    private string? _steamFindMessage;

    private string? InitialFolder => Directory.Exists(EditFolderPath) ? EditFolderPath : null;

    [RelayCommand]
    private void BrowseExecutable()
    {
        var dialog = new OpenFileDialog
        {
            Filter = Loc.T("Çalıştırılabilir dosyalar (*.exe)|*.exe|Tüm dosyalar (*.*)|*.*"),
            InitialDirectory = InitialFolder,
        };
        if (dialog.ShowDialog() == true)
        {
            EditExecutablePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void BrowseWorkingDirectory()
    {
        var dialog = new OpenFolderDialog { InitialDirectory = InitialFolder };
        if (dialog.ShowDialog() == true)
        {
            WorkingDirectory = dialog.FolderName;
        }
    }

    /// <summary>Gerçek oyun exe'sini seçtirir ve adını izlenecek işlemlere ekler.</summary>
    [RelayCommand]
    private void BrowseTrackedProcess()
    {
        var dialog = new OpenFileDialog
        {
            Filter = Loc.T("Çalıştırılabilir dosyalar (*.exe)|*.exe|Tüm dosyalar (*.*)|*.*"),
            InitialDirectory = InitialFolder,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var fileName = Path.GetFileName(dialog.FileName);
        var existing = PlaytimeTracker.ParseProcessNames(TrackedProcessName);
        var newName = PlaytimeTracker.ParseProcessNames(fileName)[0];
        if (!existing.Contains(newName, StringComparer.OrdinalIgnoreCase))
        {
            TrackedProcessName = string.IsNullOrWhiteSpace(TrackedProcessName)
                ? fileName
                : $"{TrackedProcessName.Trim().TrimEnd(',', ';')}, {fileName}";
        }
    }

    /// <summary>Steam kütüphanelerinde oyunun kurulu klasörünü bulup ana exe'sini seçer.</summary>
    [RelayCommand]
    private void FindSteamExe()
    {
        if (_game?.Game.SteamAppId is not { } appId)
        {
            SteamFindMessage = Loc.T("Önce Başlatma sekmesinde Steam Uygulama Kimliği girin.");
            return;
        }

        var folder = SteamLocator.FindInstallFolder(appId);
        if (folder is null)
        {
            SteamFindMessage = Loc.T("Bu oyun Steam'in kurulu oyunları arasında bulunamadı (kurulu değil ya da Steam bulunamadı).");
            return;
        }

        var candidates = ExecutableFinder.FindCandidates(folder, new HashSet<string>());
        if (candidates.Count == 0)
        {
            SteamFindMessage = Loc.F("Klasör bulundu ama içinde exe bulunamadı: {0}", folder);
            return;
        }

        EditExecutablePath = candidates[0];
        SteamFindMessage = candidates.Count == 1
            ? Loc.F("Bulundu: {0}", candidates[0])
            : Loc.F("{0} aday bulundu, ilki seçildi: {1}. Yanlışsa Gözat ile değiştirin.", candidates.Count, candidates[0]);
    }

    private void NotifyGameSettingsChanged()
    {
        SteamFindMessage = null;
        OnPropertyChanged(nameof(EditName));
        OnPropertyChanged(nameof(EditDescription));
        OnPropertyChanged(nameof(EditGenres));
        OnPropertyChanged(nameof(EditExecutablePath));
        OnPropertyChanged(nameof(EditFolderPath));
    }
}

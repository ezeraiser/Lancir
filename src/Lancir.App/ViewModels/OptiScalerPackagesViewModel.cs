using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.App.Services;
using Lancir.Core.Models;
using Lancir.Core.OptiScaler;
using Lancir.Core.Services;

namespace Lancir.App.ViewModels;

/// <summary>Kurulabilecek bir paket (ortak klasördeki "Paketler" ya da kullanıcının seçtiği klasör).</summary>
public sealed record OptiScalerPackageItem(string Folder, string Label);

/// <summary>Ayarlar'daki oyun listesinin bir satırı.</summary>
public sealed record OptiScalerGameRow(string Name, string Folder, string VersionText, OptiScalerPackageState? State)
{
    public string StateText => State switch
    {
        OptiScalerPackageState.Current => Loc.T("Güncel"),
        OptiScalerPackageState.UpdateAvailable => Loc.T("Güncelleme var"),
        OptiScalerPackageState.PackageIsOlder => Loc.T("Seçili paketten yeni"),
        _ => "",
    };

    public string ActionText => State == OptiScalerPackageState.PackageIsOlder ? Loc.T("Pakete dön") : Loc.T("Güncelle");

    public bool CanInstall => State is OptiScalerPackageState.UpdateAvailable or OptiScalerPackageState.PackageIsOlder;
}

/// <summary>
/// Ayarlar → OptiScaler: ortak klasör, GitHub'dan paket denetleme / indirme ve paketi oyunlara kurma. Oyun paneli de kurulumu
/// buradan yapar. Kurulumu paketin kendi kur.ps1'i ayrı pencerede yürütür; soruları kullanıcı orada yanıtlar.
/// </summary>
public sealed partial class OptiScalerPackagesViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly OptiScalerPackageService _service;
    private readonly DebugLogService _log;
    private readonly Func<IReadOnlyList<LibraryGame>> _library;
    private OptiScalerRelease? _latest;
    private int _searchedGames = -1;
    private bool _checkedOnce;
    private bool _loading;

    public OptiScalerPackagesViewModel(SettingsService settings, OptiScalerPackageService service, DebugLogService log,
        Func<IReadOnlyList<LibraryGame>> library)
    {
        _settings = settings;
        _service = service;
        _log = log;
        _library = library;
        HasToken = settings.GetOptiScalerGitHubToken() is not null;
    }

    /// <summary>OptiScaler sayfalarındaki kaydedilmemiş değişiklik sayısı: kurulum aynı ini'yi birleştirdiği için önce kaydedilmeleri gerekir.</summary>
    public Func<int> UnsavedChanges { get; set; } = () => 0;

    /// <summary>Klasör, seçili paket ya da oyunlardaki sürümler değişti.</summary>
    public event Action? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSharedFolder))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(ChoosePackageCommand), nameof(OpenSharedFolderCommand))]
    private string? _sharedFolder;

    public bool HasSharedFolder => SharedFolder is not null;

    public ObservableCollection<OptiScalerPackageItem> Packages { get; } = [];

    /// <summary>Kurulumda kullanılacak paket (ortak klasördeki paket.txt).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPackage), nameof(BestPackage))]
    private OptiScalerPackageItem? _selectedPackage;

    /// <summary>Seçili paketin yanında duran daha yeni paket (yoksa null).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BestPackage), nameof(NewerPackageText))]
    private OptiScalerPackageItem? _newerPackage;

    public string NewerPackageText => NewerPackage is { } p ? $"{p.Label} · {OptiScalerPackage.MadeAt(p.Folder):dd.MM.yyyy HH:mm}" : "";

    /// <summary>Oyun panelinin kuracağı paket: varsa yeni olan, yoksa seçili olan.</summary>
    public OptiScalerPackageItem? BestPackage => NewerPackage ?? SelectedPackage;

    public bool HasPackage => SelectedPackage is not null;

    public ObservableCollection<OptiScalerGameRow> Games { get; } = [];

    [ObservableProperty]
    private bool _hasGames;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(DownloadCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallRowCommand))]
    private bool _isInstalling;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private string _releaseNotes = "";

    // ---- erişim anahtarı ----

    /// <summary>Kayıtlı anahtar var mı (anahtarın kendisi ekranda gösterilmez).</summary>
    [ObservableProperty]
    private bool _hasToken;

    public void SaveToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        _settings.SetOptiScalerGitHubToken(token);
        HasToken = true;
        if (CheckCommand.CanExecute(null))
        {
            CheckCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void ClearToken()
    {
        _settings.SetOptiScalerGitHubToken(null);
        HasToken = false;
        Status = Loc.T("Erişim anahtarı silindi.");
    }

    // ---- durum ----

    /// <summary>Ayarlar'daki bölüm açıldı: diskteki durum okunur, anahtar varsa bir kez GitHub'a bakılır.</summary>
    public async Task OpenAsync()
    {
        await RefreshAsync();
        if (HasToken && !_checkedOnce && !IsBusy)
        {
            await CheckAsync();
        }
    }

    /// <summary>Oyun paneli için: klasör henüz bulunmadıysa ve kütüphane değiştiyse arar.</summary>
    public Task EnsureLoadedAsync() => SharedFolder is null && _searchedGames != _library().Count ? RefreshAsync() : Task.CompletedTask;

    /// <summary>Lancir açıkken yeni bir paket geldiyse ya da seçim başka yerden değiştiyse yeniden okur.</summary>
    public async Task RefreshIfPackagesChangedAsync()
    {
        if (SharedFolder is not { } shared)
        {
            return;
        }

        var (selected, newer) = await Task.Run(() => OptiScalerPackage.Recorded(shared) is { } s ? (s, OptiScalerPackage.Newer(s)) : (null, null));
        if (!string.Equals(selected, SelectedPackage?.Folder, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(newer, NewerPackage?.Folder, StringComparison.OrdinalIgnoreCase))
        {
            await RefreshAsync();
        }
    }

    public async Task RefreshAsync()
    {
        var library = _library().Select(g => (g.DisplayName, g.ExecutablePath)).ToList();
        _searchedGames = library.Count;
        var chosen = _settings.Load().OptiScalerFolder;
        try
        {
            var state = await Task.Run(() => Read(library, chosen));
            _loading = true;
            SharedFolder = state.Folder;
            Replace(Packages, state.Packages);
            SelectedPackage = state.Packages.FirstOrDefault(p => p.Folder == state.Selected);
            NewerPackage = state.Newer;
            Replace(Games, state.Games);
            HasGames = Games.Count > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = e.Message;
        }
        finally
        {
            _loading = false;
        }

        Changed?.Invoke();
    }

    private sealed record State(string? Folder, List<OptiScalerPackageItem> Packages, string? Selected, OptiScalerPackageItem? Newer, List<OptiScalerGameRow> Games);

    private static State Read(List<(string Name, string? Exe)> library, string? chosen)
    {
        var games = library.Select(g => (g.Name, Folder: OptiScalerGameFolder.Of(g.Exe))).Where(g => g.Folder is not null).ToList();
        var shared = chosen is not null && Directory.Exists(chosen) ? chosen : OptiScalerStatus.FindSharedFolder(games.Select(g => g.Folder!));
        if (shared is null)
        {
            return new State(null, [], null, null, []);
        }

        var selected = OptiScalerPackage.Recorded(shared);
        var packages = OptiScalerPackageService.Downloaded(shared).Concat(OptiScalerPackage.Known(shared));
        packages = (selected is null ? packages : packages.Append(selected)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        selected = packages.FirstOrDefault(p => p.Equals(selected, StringComparison.OrdinalIgnoreCase));

        // ortak klasörün listesi + Lancir'da olup o listede henüz görünmeyenler
        var names = games.DistinctBy(g => OptiScalerGame.IdOf(g.Folder!)).ToDictionary(g => OptiScalerGame.IdOf(g.Folder!), g => g.Name);
        var rows = OptiScalerGames.Read(shared).Select(g => g.Folder).Concat(games.Select(g => g.Folder!)).DistinctBy(OptiScalerGame.IdOf)
            .Select(OptiScalerStatus.Read).OfType<OptiScalerStatus>()
            .Where(s => s.SharedFolder is not null && OptiScalerGame.IdOf(s.SharedFolder) == OptiScalerGame.IdOf(shared))
            .Select(s => new OptiScalerGameRow(
                names.GetValueOrDefault(OptiScalerGame.IdOf(s.Folder)) ?? OptiScalerGames.NameOf(s.Folder), s.Folder,
                $"{s.Version} · {s.Installed:dd.MM.yyyy}", OptiScalerPackage.Compare(Path.Combine(s.Folder, s.DllName), selected)))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new State(shared, packages.Select(Item).ToList(), selected,
            selected is not null && OptiScalerPackage.Newer(selected) is { } newer ? Item(newer) : null, rows);
    }

    private static OptiScalerPackageItem Item(string folder) =>
        new(folder, OptiScalerPackage.DllInfo(Path.Combine(folder, "dxgi.dll")) is { } dll
            ? $"{Path.GetFileName(folder)} · {dll.Version}"
            : Path.GetFileName(folder));

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    // ---- klasör ve paket seçimi ----

    [RelayCommand]
    private async Task ChooseSharedFolderAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Ortak OptiScaler klasörünü seç") };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var folder = dialog.FolderName.TrimEnd('\\');
        if (folder.Length < 4 || Directory.EnumerateFiles(folder, "*.exe").Any(f => !Path.GetFileName(f).Equals(ManagerPage.ExeName, StringComparison.OrdinalIgnoreCase)))
        {
            Status = Loc.T("Ortak klasör bir oyun klasörü ya da sürücünün kökü olamaz; boş bir klasör ya da var olan ortak klasörü seç.");
            return;
        }

        var settings = _settings.Load();
        settings.OptiScalerFolder = folder;
        _settings.Save(settings);
        Status = "";
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(HasSharedFolder))]
    private void OpenSharedFolder()
    {
        if (SharedFolder is { } folder && Directory.Exists(folder))
        {
            using (Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder } }))
            {
            }
        }
    }

    /// <summary>İndirilmemiş, elle açılmış ya da kendi derlediğin bir paketi seçer.</summary>
    [RelayCommand(CanExecute = nameof(HasSharedFolder))]
    private async Task ChoosePackageAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("OptiScaler paketinin klasörünü seç (kur.ps1 ve dxgi.dll'in olduğu)") };
        if (dialog.ShowDialog() == true)
        {
            await UsePackageAsync(dialog.FolderName);
        }
    }

    /// <summary>"Bu pakete geç": yalnızca seçimi değiştirir, oyunlara bir şey kurmaz.</summary>
    [RelayCommand]
    private async Task UseNewerPackageAsync()
    {
        if (NewerPackage is { } newer)
        {
            await UsePackageAsync(newer.Folder);
        }
    }

    partial void OnSelectedPackageChanged(OptiScalerPackageItem? value)
    {
        if (!_loading && value is not null)
        {
            _ = UsePackageAsync(value.Folder);
        }
    }

    private async Task UsePackageAsync(string folder)
    {
        if (SharedFolder is not { } shared)
        {
            return;
        }

        try
        {
            if (OptiScalerPackage.Problem(folder) is { } problem)
            {
                Status = problem;
                return;
            }

            OptiScalerPackage.Record(shared, folder);
            IsUpdateAvailable = _latest is not null && OptiScalerPackageService.IsNewer(_latest, folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = e.Message;
            return;
        }

        await RefreshAsync();
    }

    // ---- GitHub ----

    private bool CanCheck() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        IsBusy = true;
        Progress = 0;
        Status = Loc.T("Güncellemeler denetleniyor…");
        try
        {
            _latest = await _service.GetLatestAsync(_settings.GetOptiScalerGitHubToken());
            _checkedOnce = true;
            IsUpdateAvailable = _latest is not null && OptiScalerPackageService.IsNewer(_latest, SelectedPackage?.Folder);
            ReleaseNotes = IsUpdateAvailable ? _latest!.Notes : "";
            Status = _latest is null ? Loc.T("Yayınlanmış bir paket bulunamadı.")
                : IsUpdateAvailable ? Loc.F("Yeni paket var: {0}", _latest.Tag)
                : Loc.F("Paket güncel. Son yayın: {0}", _latest.Tag);
            _log.Log($"OptiScaler paketi denetlendi: son yayın {_latest?.Tag ?? "yok"}, seçili {SelectedPackage?.Label ?? "yok"}");
        }
        catch (Exception e)
        {
            IsUpdateAvailable = false;
            ReleaseNotes = "";
            Status = e is OptiScalerException ? e.Message : Loc.F("Güncelleme denetlenemedi: {0}", e.Message);
            _log.Log($"OptiScaler paketi denetlenemedi: {e.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanDownload() => !IsBusy && IsUpdateAvailable && HasSharedFolder;

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task DownloadAsync()
    {
        if (_latest is not { } release || SharedFolder is not { } shared)
        {
            return;
        }

        IsBusy = true;
        Progress = 0;
        Status = Loc.T("Paket indiriliyor…");
        try
        {
            var folder = await _service.DownloadAsync(release, shared, _settings.GetOptiScalerGitHubToken(), new Progress<double>(p => Progress = p * 100));
            await UsePackageAsync(folder);
            ReleaseNotes = "";
            Status = Games.Any(g => g.CanInstall)
                ? Loc.F("{0} indirildi. Oyunlar henüz değişmedi; aşağıdan her birini güncelle.", release.Tag)
                : Loc.F("{0} indirildi.", release.Tag);
            _log.Log($"OptiScaler paketi indirildi: {folder}");
        }
        catch (Exception e)
        {
            Status = e is OptiScalerException ? e.Message : Loc.F("Paket indirilemedi: {0}", e.Message);
            _log.Log($"OptiScaler paketi indirilemedi: {e}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- oyuna kurma ----

    private bool CanInstallRow(OptiScalerGameRow? row) => !IsInstalling && row is { CanInstall: true };

    [RelayCommand(CanExecute = nameof(CanInstallRow))]
    private Task InstallRowAsync(OptiScalerGameRow row) => InstallAsync(row.Folder, row.Name, isNew: false, SelectedPackage);

    /// <summary>Paketi oyuna kurar; kullanıcı onaylamadan hiçbir şey başlamaz.</summary>
    public async Task InstallAsync(string gameFolder, string name, bool isNew, OptiScalerPackageItem? package)
    {
        if (IsInstalling || SharedFolder is not { } shared || package is null)
        {
            return;
        }

        if (UnsavedChanges() > 0)
        {
            Views.MessageDialogWindow.Tell("OptiScaler", Loc.T("OptiScaler ayarlarında kaydedilmemiş değişiklik var. Önce onları kaydet ya da sil."));
            return;
        }

        var title = Loc.F(isNew ? "{0} oyununa OptiScaler kurulsun mu?" : "{0} oyunundaki OptiScaler bu pakete geçirilsin mi?", name);
        var details = $"{gameFolder}\n{package.Label}\n\n"
            + Loc.T("Kurulum ayrı bir pencerede açılır ve değiştireceği dosyaları yedekler. Oyun başına ayarların korunur. Ortak klasör de güncellenir, bu onu kullanan bütün oyunları etkiler.")
            + (isNew ? "\n\n" + Loc.T("Çevrim içi ya da hile korumalı oyunlara kurma: hesabın yasaklanabilir.") : "");
        var row = Games.FirstOrDefault(g => OptiScalerGame.IdOf(g.Folder) == OptiScalerGame.IdOf(gameFolder));
        if (!Views.MessageDialogWindow.Confirm(title, details, isNew ? Loc.T("Kur") : package == SelectedPackage && row is not null ? row.ActionText : Loc.T("Güncelle"),
                isNew ? Views.DialogKind.Warning : Views.DialogKind.Question))
        {
            return;
        }

        IsInstalling = true;
        var previous = SelectedPackage;
        try
        {
            using var process = OptiScalerPackage.Install(package.Folder, gameFolder, shared);
            Status = Loc.F("{0}: kurulum ayrı pencerede sürüyor.", name);
            await process.WaitForExitAsync();
            Status = process.ExitCode == 0 ? Loc.F("{0}: kurulum bitti.", name) : Loc.F("{0}: kurulum tamamlanmadı (kod {1}).", name, process.ExitCode);
            _log.Log($"OptiScaler kurulumu: {gameFolder}, paket {package.Label}, kod {process.ExitCode}");
            await Task.Run(() => ListInstalledGame(shared, gameFolder));
            if (process.ExitCode == 0 && previous is not null && previous != package)
            {
                // kur.ps1 seçimi yeni pakete çevirdi; eskisi de geri dönmek için listede kalsın
                OptiScalerPackage.Record(shared, previous.Folder);
                OptiScalerPackage.Record(shared, package.Folder);
            }
        }
        catch (Exception e) when (e is OptiScalerException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status = e.Message;
            _log.Log($"OptiScaler kurulamadı: {e}");
        }
        finally
        {
            IsInstalling = false;
        }

        await RefreshAsync();
    }

    /// <summary>Kurulan oyun, ilk kez açılmasını beklemeden OptiScaler sayfasının listesinde görünsün.</summary>
    public static void ListInstalledGame(string sharedFolder, string gameFolder)
    {
        if (OptiScalerStatus.Read(gameFolder) is { SharedFolder: { } used } status && OptiScalerGame.IdOf(used) == OptiScalerGame.IdOf(sharedFolder))
        {
            OptiScalerGames.Add(sharedFolder, status);
        }
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.IO;
using Lancir.Core.OptiScaler;

namespace Lancir.App.ViewModels;

/// <summary>
/// Seçili oyundaki OptiScaler: kuruluysa sekmesi çıkar ve ayarları o sekmenin içinde açılır. Kurulu değilse ama elde bir paket
/// varsa aynı sekmede kurulum sunulur.
/// </summary>
public sealed partial class GamePanelViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOptiScaler), nameof(OptiScalerVersionText))]
    private OptiScalerStatus? _optiScaler;

    /// <summary>Sekmenin içindeki ayarlar (<c>OptiScalerView</c>); hep seçili oyunu izler.</summary>
    public OptiScalerViewModel OptiScalerSettings { get; }

    /// <summary>"Tam sayfada aç"a basıldı.</summary>
    public event Action<OptiScalerStatus>? OptiScalerPageRequested;

    public bool HasOptiScaler => OptiScaler is not null;

    public OptiScalerPackagesViewModel OptiScalerPackages { get; }

    /// <summary>OptiScaler'ın kurulabileceği klasör; kuruluysa, paket yoksa ya da oyunun klasörü bulunamadıysa null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstallOptiScaler))]
    private string? _optiScalerInstallFolder;

    public bool CanInstallOptiScaler => OptiScalerInstallFolder is not null;

    /// <summary>Seçili ya da yanında duran paket oyundakinden yeni.</summary>
    [ObservableProperty]
    private bool _hasOptiScalerUpdate;

    public string OptiScalerVersionText =>
        OptiScaler is { } o ? $"v{o.Version} · {o.DllName} · {o.Installed.ToString("d MMMM yyyy", Turkish)}" : "";

    /// <summary>Durumu diskten yeniden okur (oyun değişince ve OptiScaler sayfasından dönünce).</summary>
    public async Task RefreshOptiScalerAsync()
    {
        var game = _game;
        var folder = OptiScalerViewModel.ExeFolderOf(game?.Game);
        var (status, exists) = await Task.Run(() => (OptiScalerStatus.Read(folder), folder is not null && Directory.Exists(folder)));
        if (!ReferenceEquals(game, _game))
        {
            return;
        }

        OptiScaler = status;
        await OptiScalerPackages.EnsureLoadedAsync();
        await OptiScalerPackages.RefreshIfPackagesChangedAsync();
        var package = OptiScalerPackages.BestPackage?.Folder;
        var newer = status?.SharedFolder is not null && package is not null
            && await Task.Run(() => OptiScalerPackage.Compare(Path.Combine(status.Folder, status.DllName), package)) == OptiScalerPackageState.UpdateAvailable;
        if (ReferenceEquals(game, _game))
        {
            HasOptiScalerUpdate = newer;
            OptiScalerInstallFolder = status is null && exists && package is not null ? folder : null;
        }
    }

    partial void OnOptiScalerChanged(OptiScalerStatus? value)
    {
        OptiScalerSettings.Open(value);
        UpdateTabVisibility();
    }

    partial void OnOptiScalerInstallFolderChanged(string? value) => UpdateTabVisibility();

    /// <summary>En yeni paketi bu oyuna kurar ya da kurulu olanı ona günceller (önce onay istenir).</summary>
    [RelayCommand]
    private async Task InstallOptiScalerAsync()
    {
        if (_game is { } game && (OptiScaler?.Folder ?? OptiScalerInstallFolder) is { } folder)
        {
            await OptiScalerPackages.InstallAsync(folder, game.Game.DisplayName, isNew: OptiScaler is null, OptiScalerPackages.BestPackage);
        }
    }

    [RelayCommand]
    private void OpenOptiScalerPage()
    {
        if (OptiScaler is { } status)
        {
            OptiScalerPageRequested?.Invoke(status);
        }
    }
}

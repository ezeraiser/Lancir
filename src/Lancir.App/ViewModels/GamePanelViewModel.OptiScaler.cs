using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.Core.OptiScaler;

namespace Lancir.App.ViewModels;

/// <summary>Seçili oyundaki OptiScaler: kuruluysa sekmesi çıkar ve ayarları o sekmenin içinde açılır.</summary>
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

    public string OptiScalerVersionText =>
        OptiScaler is { } o ? $"v{o.Version} · {o.DllName} · {o.Installed.ToString("d MMMM yyyy", Turkish)}" : "";

    /// <summary>Durumu diskten yeniden okur (oyun değişince ve OptiScaler sayfasından dönünce).</summary>
    public async Task RefreshOptiScalerAsync()
    {
        var game = _game;
        var folder = OptiScalerViewModel.ExeFolderOf(game?.Game);
        var status = await Task.Run(() => OptiScalerStatus.Read(folder));
        if (ReferenceEquals(game, _game))
        {
            OptiScaler = status;
        }
    }

    partial void OnOptiScalerChanged(OptiScalerStatus? value)
    {
        OptiScalerSettings.Open(value);
        UpdateTabVisibility();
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

using CommunityToolkit.Mvvm.ComponentModel;

namespace Lancir.App.ViewModels;

/// <summary>Ayarlar > Başarımlar > Kaynaklar listesindeki bir satır: kaynak adı, durumu ve açma/kapama anahtarı.</summary>
public sealed partial class AchievementSourceRow : ObservableObject
{
    private readonly Action<AchievementSourceRow> _changed;

    public AchievementSourceRow(string name, string location, bool found, string status, bool enabled, Action<AchievementSourceRow> changed)
    {
        Name = name;
        Location = location;
        Found = found;
        Status = status;
        _isEnabled = enabled;
        _changed = changed;
    }

    public string Name { get; }

    public string Location { get; }

    /// <summary>Bu bilgisayarda kaynağın klasörü bulundu mu.</summary>
    public bool Found { get; }

    /// <summary>"3 oyun" ya da "bulunamadı".</summary>
    public string Status { get; }

    [ObservableProperty]
    private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value) => _changed(this);
}

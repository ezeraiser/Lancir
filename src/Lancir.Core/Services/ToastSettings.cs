namespace Lancir.Core.Services;

/// <summary>Bir oyuna özel bildirim ayarları; boş (null/false) alanlar genel ayarı kullanır.</summary>
public sealed class GameToastOptions
{
    /// <summary>Bildirim konumu (<see cref="ToastSettings.Positions"/>); null: genel ayar.</summary>
    public string? Position { get; set; }

    /// <summary>Bildirim ölçeği (yüzde, 50-200); null: genel ayar.</summary>
    public int? Scale { get; set; }

    /// <summary>false: bu oyunda bildirim sesi çalmaz; null: genel ayar.</summary>
    public bool? Sound { get; set; }

    /// <summary>true: bu oyunda ilerleme bildirimleri gösterilmez (açılma bildirimi her zaman gösterilir).</summary>
    public bool MuteProgress { get; set; }

    /// <summary>Hiçbir alan genel ayardan farklı değil.</summary>
    public bool IsDefault => Position is null && Scale is null && Sound is null && !MuteProgress;
}

/// <summary>Genel ayar ile oyuna özel ayarın birleşimi.</summary>
public sealed record EffectiveToast(string Position, int Scale, bool Sound, bool MuteProgress);

public static class ToastSettings
{
    /// <summary>Geçerli konumlar: köşeler, üst/alt orta ve ekranın ortası.</summary>
    public static readonly string[] Positions =
        ["BottomRight", "BottomLeft", "TopRight", "TopLeft", "TopCenter", "BottomCenter", "Center"];

    public static int ClampScale(int scale) => Math.Clamp(scale, 50, 200);

    /// <summary>Oyunun etkin bildirim ayarı: oyuna özel değer varsa o, yoksa genel ayar. <paramref name="appId"/> 0 ise yalnızca genel.</summary>
    public static EffectiveToast Effective(AppSettings settings, int appId)
    {
        var game = appId != 0 && settings.AchievementToastByGame is { } map && map.TryGetValue(appId, out var g) ? g : null;
        var position = game?.Position is { } p && Positions.Contains(p) ? p
            : Positions.Contains(settings.AchievementToastPosition) ? settings.AchievementToastPosition : "BottomRight";
        var scale = ClampScale(game?.Scale ?? settings.AchievementToastScale);
        var sound = settings.AchievementToastSound && (game?.Sound ?? true);
        return new(position, scale, sound, game?.MuteProgress ?? false);
    }
}

using Lancir.Core.Services;
using Xunit;

namespace Lancir.Tests.Services;

public class ToastSettingsTests
{
    [Fact]
    public void OyunKaydiYoksa_GenelAyarKullanilir()
    {
        var s = new AppSettings { AchievementToastPosition = "TopLeft", AchievementToastScale = 120, AchievementToastSound = true };

        var e = ToastSettings.Effective(s, 42);

        Assert.Equal(new EffectiveToast("TopLeft", 120, true, false), e);
    }

    [Fact]
    public void OyunaOzelDeger_GenelAyariEzer()
    {
        var s = new AppSettings
        {
            AchievementToastPosition = "BottomRight",
            AchievementToastScale = 100,
            AchievementToastByGame = { [42] = new GameToastOptions { Position = "Center", Scale = 150, Sound = false, MuteProgress = true } },
        };

        Assert.Equal(new EffectiveToast("Center", 150, false, true), ToastSettings.Effective(s, 42));
        Assert.Equal(new EffectiveToast("BottomRight", 100, true, false), ToastSettings.Effective(s, 43));
        Assert.Equal(new EffectiveToast("BottomRight", 100, true, false), ToastSettings.Effective(s, 0));
    }

    [Fact]
    public void GenelSesKapaliysa_OyunSesiAcamaz()
    {
        var s = new AppSettings
        {
            AchievementToastSound = false,
            AchievementToastByGame = { [42] = new GameToastOptions { Sound = null } },
        };

        Assert.False(ToastSettings.Effective(s, 42).Sound);
    }

    [Fact]
    public void GecersizDegerler_DuzeltilirVeOlcekSinirlanir()
    {
        var s = new AppSettings
        {
            AchievementToastPosition = "Orta?",
            AchievementToastScale = 999,
            AchievementToastByGame = { [1] = new GameToastOptions { Position = "Yok", Scale = 1 } },
        };

        Assert.Equal(new EffectiveToast("BottomRight", 200, true, false), ToastSettings.Effective(s, 0));
        Assert.Equal(new EffectiveToast("BottomRight", 50, true, false), ToastSettings.Effective(s, 1));
    }

    [Fact]
    public void VarsayilanSecenek_IsDefault()
    {
        Assert.True(new GameToastOptions().IsDefault);
        Assert.False(new GameToastOptions { MuteProgress = true }.IsDefault);
        Assert.False(new GameToastOptions { Scale = 100 }.IsDefault);
    }
}

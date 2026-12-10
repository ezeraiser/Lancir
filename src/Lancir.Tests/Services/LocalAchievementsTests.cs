using Lancir.Core.Steam;
using Xunit;

namespace Lancir.Tests.Services;

public class LocalAchievementsTests
{
    [Fact]
    public void ParseJson_GoldbergBicimi_AcilanlariVeZamaniOkur()
    {
        var states = LocalAchievements.ParseJson("""
            {"ACH_A": {"earned": true, "earned_time": 1700000000}, "ACH_B": {"earned": false, "earned_time": 0}}
            """);

        Assert.True(states["ACH_A"].Achieved);
        Assert.Equal(new DateTime(2023, 11, 14, 22, 13, 20, DateTimeKind.Utc), states["ACH_A"].UnlockedUtc);
        Assert.False(states["ACH_B"].Achieved);
    }

    [Fact]
    public void ParseJson_ListeBicimi()
    {
        var states = LocalAchievements.ParseJson("""[{"name": "X", "achieved": 1, "unlock_time": "1700000000"}]""");
        Assert.True(states["X"].Achieved);
        Assert.NotNull(states["X"].UnlockedUtc);
    }

    [Fact]
    public void ParseFile_BolumBasligiylaBaslayanIni_JsonSanilmaz()
    {
        // RUNE: dosya '[' ile başlar; JSON dizisi sanılırsa hiçbir başarım okunmazdı.
        var states = LocalAchievements.ParseFile(
            "[ACH_A]\r\nAchieved=1\r\nCurProgress=1\r\nMaxProgress=1\r\nUnlockTime=1700000000\r\n\r\n[ACH_B]\r\nAchieved=0\r\nCurProgress=3\r\nMaxProgress=30\r\nUnlockTime=0\r\n");

        Assert.True(states["ACH_A"].Achieved);
        Assert.False(states["ACH_B"].Achieved);
        Assert.Equal(30, states["ACH_B"].MaxProgress);
    }

    [Fact]
    public void ParseIni_BolumBasinaBasarim()
    {
        var states = LocalAchievements.ParseIni("""
            [SteamAchievements]
            Count=2
            [ACH_A]
            Achieved=1
            UnlockTime=1700000000
            [ACH_B]
            Achieved=0
            """);

        Assert.True(states["ACH_A"].Achieved);
        Assert.NotNull(states["ACH_A"].UnlockedUtc);
        Assert.False(states["ACH_B"].Achieved);
        Assert.False(states.ContainsKey("SteamAchievements"));
    }

    [Fact]
    public void ParseIni_DuzBolumVeZamanlar()
    {
        var states = LocalAchievements.ParseIni("""
            [Achievements]
            ACH_A=1
            ACH_B=0
            [AchievementsUnlockTimes]
            ACH_A=1700000000
            """);

        Assert.True(states["ACH_A"].Achieved);
        Assert.NotNull(states["ACH_A"].UnlockedUtc);
        Assert.False(states["ACH_B"].Achieved);
    }

    [Fact]
    public void AppIdFromIni_AnahtarlariTanirSpacewarYokSayar()
    {
        Assert.Equal(1234, LocalAchievements.AppIdFromIni("[Settings]\nAppId=1234\n"));
        Assert.Equal(55, LocalAchievements.AppIdFromIni("RealAppId = \"55\""));
        Assert.Null(LocalAchievements.AppIdFromIni("AppId=480"));
    }

    [Fact]
    public void DetectAppId_SteamAppIdTxtOkur()
    {
        var dir = Directory.CreateTempSubdirectory("lancir-ach").FullName;
        try
        {
            var bin = Directory.CreateDirectory(Path.Combine(dir, "bin")).FullName;
            File.WriteAllText(Path.Combine(bin, "steam_appid.txt"), "987654\n");
            Assert.Equal(987654, LocalAchievements.DetectAppId(dir, Path.Combine(bin, "game.exe")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Apply_YereldeAcilaniIsaretlerVeOneAlir()
    {
        var items = new List<SteamAchievement>
        {
            new("A", "A", "", null, null, false, false, null, 50),
            new("B", "B", "", null, null, false, false, null, 10),
        };
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var result = LocalAchievements.Apply(items, new Dictionary<string, LocalUnlock> { ["b"] = new(true, t) });

        Assert.Equal("B", result[0].ApiName);
        Assert.True(result[0].Achieved);
        Assert.Equal(t, result[0].UnlockedUtc);
        Assert.False(result[1].Achieved);
    }

    [Fact]
    public void ParsePublicAchievements_SimgeAdresiniKurar()
    {
        var json = """
            {"response":{"achievements":[{"internal_name":"ACH_A","localized_name":"İlk","localized_desc":"Açıklama","icon":"abc.jpg","icon_gray":"def.jpg","hidden":true,"player_percent_unlocked":"12.5"}]}}
            """;
        var items = SteamAchievementsClient.ParsePublicAchievements(json, 42, new Dictionary<string, double>());

        var a = Assert.Single(items);
        Assert.Equal("İlk", a.Name);
        Assert.True(a.Hidden);
        Assert.False(a.Achieved);
        Assert.Equal(12.5, a.GlobalPercent);
        Assert.EndsWith("/apps/42/abc.jpg", a.IconUrl);
    }

    [Fact]
    public void ParseJson_YalnizcaAcilanlarListesiVeSarmalayici()
    {
        var states = LocalAchievements.ParseJson("""{"achievements": [3, "7"]}""");
        Assert.True(states["3"].Achieved);
        Assert.True(states["7"].Achieved);
    }

    [Fact]
    public void ParseJson_KimlikliListeVeBayrakSozlugu()
    {
        var list = LocalAchievements.ParseJson("""[{"id": 12, "unlocked": true, "unlockTime": 1700000000}, {"id": 13, "unlocked": false}]""");
        Assert.True(list["12"].Achieved);
        Assert.NotNull(list["12"].UnlockedUtc);
        Assert.False(list["13"].Achieved);

        var map = LocalAchievements.ParseJson("""{"1": true, "2": false, "3": 1700000000}""");
        Assert.True(map["1"].Achieved);
        Assert.False(map["2"].Achieved);
        Assert.True(map["3"].Achieved);
        Assert.NotNull(map["3"].UnlockedUtc);
    }

    [Fact]
    public void ParseUplaySchema_KimliktenAda()
    {
        var a = LocalAchievements.ParseUplaySchema("""[{"id": 1, "name": "Shinobi"}, {"achievement_id": "2", "title": "Samurai"}]""");
        Assert.Equal("Shinobi", a["1"]);
        Assert.Equal("Samurai", a["2"]);

        var b = LocalAchievements.ParseUplaySchema("""{"achievements": {"5": {"displayName": {"english": "Ronin"}}}}""");
        Assert.Equal("Ronin", b["5"]);
    }

    [Fact]
    public void ApplyByName_NoktalamaVeHarfFarkiniYokSayar()
    {
        var items = new List<SteamAchievement>
        {
            new("ACH_1", "Way of the Shinobi!", "", null, null, false, false, null, 20),
            new("ACH_2", "Other", "", null, null, false, false, null, 50),
        };
        var byName = new Dictionary<string, LocalUnlock>
        {
            [LocalAchievements.NormalizeName("way of the shinobi")] = new(true, null),
        };

        var result = LocalAchievements.ApplyByName(items, byName);
        Assert.True(result.Single(a => a.ApiName == "ACH_1").Achieved);
        Assert.False(result.Single(a => a.ApiName == "ACH_2").Achieved);
    }

    [Fact]
    public void Uplay_GercekBicim_SemaIleAdaGoreEslesir()
    {
        var dir = Directory.CreateTempSubdirectory("lancir-uplay").FullName;
        try
        {
            var save = Directory.CreateDirectory(Path.Combine(dir, "saves")).FullName;
            File.WriteAllText(Path.Combine(dir, "upc_r2.ini"), "[Settings]\nGameId = 4242\nAchSaveType = 1\nAchSavePath = saves\n");
            File.WriteAllText(Path.Combine(dir, "achievements_schema.json"),
                """{"AFOP_Ach_1": {"earned": 0, "description": "x", "displayName": "Our Reclamation"}}""");
            File.WriteAllText(Path.Combine(save, "achievements.json"), """{"AFOP_Ach_1": {"earned": 1, "earned_time": 1788514483}}""");
            var exe = Path.Combine(dir, "game.exe");

            Assert.Equal(4242, LocalAchievements.DetectUplayId(dir, exe));
            var byName = LocalAchievements.ReadUplayStatesByName(4242, dir, exe);
            var items = new List<SteamAchievement> { new("ACH_7", "Our Reclamation", "", null, null, false, false, null, 30) };
            Assert.True(LocalAchievements.ApplyByName(items, byName)[0].Achieved);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ApplyByName_SemaYoksaSondakiNumarayla()
    {
        var items = new List<SteamAchievement>
        {
            new("NEW_ACHIEVEMENT_1_12", "A", "", null, null, false, false, null, 30),
            new("NEW_ACHIEVEMENT_1_13", "B", "", null, null, false, false, null, 30),
        };
        var byName = new Dictionary<string, LocalUnlock> { [LocalAchievements.NormalizeName("FenyxRising_Ach_12")] = new(true, null) };
        var result = LocalAchievements.ApplyByName(items, byName);
        Assert.True(result.Single(a => a.ApiName.EndsWith("_12")).Achieved);
        Assert.False(result.Single(a => a.ApiName.EndsWith("_13")).Achieved);
    }

    [Fact]
    public void Ilerleme_JsonVeIniOkunurKilitliyeIslenir()
    {
        var json = LocalAchievements.ParseJson("""{"A": {"earned": false, "progress": 12, "max_progress": 50}}""");
        Assert.Equal(12, json["A"].Progress);
        Assert.Equal(50, json["A"].MaxProgress);

        var ini = LocalAchievements.ParseIni("[B]\nAchieved=0\nCurProgress=3\nMaxProgress=10\n");
        Assert.Equal(3, ini["B"].Progress);
        Assert.Equal(10, ini["B"].MaxProgress);

        var items = new List<SteamAchievement> { new("A", "A", "", null, null, false, false, null, 40) };
        var result = LocalAchievements.Apply(items, json);
        Assert.False(result[0].Achieved);
        Assert.Equal(12, result[0].Progress);
        Assert.Equal(50, result[0].MaxProgress);
    }

    [Fact]
    public void ElleIsaretleme_AcarKaldirirVeIsaretler()
    {
        var dir = Directory.CreateTempSubdirectory("lancir-manual").FullName;
        try
        {
            Assert.True(ManualAchievements.Toggle(10, "ACH_X", dir));
            var states = ManualAchievements.AsStates(10, dir);
            Assert.True(states["ach_x"].Achieved);

            var items = new List<SteamAchievement>
            {
                new("ACH_X", "X", "", null, null, false, false, null, 40),
                new("ACH_Y", "Y", "", null, null, false, true, DateTime.UtcNow, 40),
            };
            var applied = LocalAchievements.Apply(items, states, markManual: true);
            Assert.True(applied.Single(a => a.ApiName == "ACH_X").IsManual);
            Assert.False(applied.Single(a => a.ApiName == "ACH_Y").IsManual);

            Assert.False(ManualAchievements.Toggle(10, "ACH_X", dir));
            Assert.Empty(ManualAchievements.Load(10, dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Gecmis_EkleSilEnYeniOnce()
    {
        var file = Path.Combine(Path.GetTempPath(), "lancir-hist-" + Guid.NewGuid() + ".jsonl");
        try
        {
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            AchievementHistory.Add(new(t, 1, "G", "A", "Eski", null, "local"), file);
            AchievementHistory.Add(new(t.AddDays(1), 1, "G", "B", "Yeni", null, "manual"), file);
            Assert.Equal("Yeni", AchievementHistory.Recent(5, file)[0].Name);

            AchievementHistory.Remove(1, "B", "manual", file);
            var left = Assert.Single(AchievementHistory.Recent(5, file));
            Assert.Equal("Eski", left.Name);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void GizliAciklamalar_AcikListedenDoldurulur()
    {
        var items = new List<SteamAchievement>
        {
            new("ACH01", "Son", "", null, null, true, false, null, 10),
            new("ACH02", "Diğer", "Var", null, null, false, false, null, 10),
        };
        var open = new List<SteamAchievement> { new("ach01", "Son", "Gerçek metin", null, null, true, false, null, 10) };

        var result = SteamAchievementsClient.FillHiddenDescriptions(items, open);
        Assert.Equal("Gerçek metin", result[0].Description);
        Assert.Equal("Var", result[1].Description);
    }
}

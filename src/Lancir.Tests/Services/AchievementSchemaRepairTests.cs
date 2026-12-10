using Lancir.Core.Steam;
using Xunit;

namespace Lancir.Tests.Services;

public class AchievementSchemaRepairTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lancir-schema-" + Guid.NewGuid().ToString("N"));

    public AchievementSchemaRepairTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static SteamAchievement Ach(string api, string name, bool hidden = false) =>
        new(api, name, "Açıklama: " + name, null, null, hidden, false, null, null);

    private string File_ => Path.Combine(_dir, "achievements.json");

    [Fact]
    public void SteamSettingsYoksa_Onarilmaz()
    {
        var plan = AchievementSchemaRepair.InspectDir(null, [Ach("A", "Bir")]);
        Assert.Equal(SchemaStatus.NoSettingsDir, plan.Status);
        Assert.Null(AchievementSchemaRepair.Apply(plan, [Ach("A", "Bir")]));
    }

    [Fact]
    public void SemaYoksa_Olusturulur_TurkceKarakterKorunur()
    {
        var items = new[] { Ach("ACH_1", "Kaçarın Yok", hidden: true), Ach("ACH_2", "Öteyetkin") };
        var plan = AchievementSchemaRepair.InspectDir(_dir, items);
        Assert.Equal(SchemaStatus.Missing, plan.Status);

        var result = AchievementSchemaRepair.Apply(plan, items);

        Assert.NotNull(result);
        Assert.Equal(2, result!.Added);
        Assert.Null(result.BackupPath);
        var text = File.ReadAllText(File_);
        Assert.Contains("Kaçarın Yok", text); // ç gibi kaçışlarla değil okunur biçimde
        Assert.Contains("\"hidden\": \"1\"", text);
        Assert.Contains("\"hidden\": \"0\"", text);
        Assert.Equal(SchemaStatus.Complete, AchievementSchemaRepair.InspectDir(_dir, items).Status);
    }

    [Fact]
    public void EksikVarsa_YedeklenirVeYalnizcaEksikEklenir()
    {
        File.WriteAllText(File_, """[{"name":"ACH_1","displayName":"Özel ad","description":"d","hidden":"0","icon":"x.png","icongray":""}]""");
        var items = new[] { Ach("ACH_1", "Steam adı"), Ach("ACH_2", "İki") };

        var plan = AchievementSchemaRepair.InspectDir(_dir, items);
        Assert.Equal(SchemaStatus.Partial, plan.Status);
        Assert.Equal(1, plan.Missing);

        var result = AchievementSchemaRepair.Apply(plan, items);

        Assert.Equal(1, result!.Added);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        var text = File.ReadAllText(File_);
        Assert.Contains("Özel ad", text);   // mevcut girdi değişmez
        Assert.DoesNotContain("Steam adı", text);
        Assert.Contains("ACH_2", text);
    }

    [Fact]
    public void BozukDosya_DokunulmazVeOnarilmaz()
    {
        File.WriteAllText(File_, "{ bu json değil");
        var plan = AchievementSchemaRepair.InspectDir(_dir, [Ach("A", "Bir")]);
        Assert.Equal(SchemaStatus.Unreadable, plan.Status);
        Assert.Null(AchievementSchemaRepair.Apply(plan, [Ach("A", "Bir")]));
        Assert.Equal("{ bu json değil", File.ReadAllText(File_));
    }
}

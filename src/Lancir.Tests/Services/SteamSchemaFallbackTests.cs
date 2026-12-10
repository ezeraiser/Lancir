using System.Text.Json;
using Lancir.Core.Steam;
using Xunit;

namespace Lancir.Tests.Services;

public class SteamSchemaFallbackTests
{
    /// <summary>Community sayfasının gömülü verisini taklit eder: queryData bir JSON metnidir.</summary>
    private static string Page(string queries)
    {
        var queryData = JsonSerializer.Serialize("{\"mutations\":[],\"queries\":" + queries + "}");
        return "<html><script type=\"application/json\" id=\"valve-ssr-data\" nonce=\"x\">{\"route\":\"/achievements/:appid\",\"renderContext\":{\"queryData\":"
            + queryData + "}}</script></html>";
    }

    private const string SchemaQuery = """
        {"queryKey":["achievements",42,"schema_v2"],"state":{"status":"success","data":{"groups":[{"achievements":[
          {"internal_key":1,"api_name":"ACH_A","name":"Kaçarın Yok","description":"Açıklama A","hidden":true,"icon_achieved":"aaa.jpg","icon_unachieved":"bbb.jpg"},
          {"internal_key":2,"api_name":"ACH_B","name":"İkinci","description":"B","hidden":false,"icon_achieved":"ccc.jpg","icon_unachieved":"ddd.jpg"}]}]}}}
        """;

    private const string PercentQuery = """
        {"queryKey":["achievements",42,"globalpercentages"],"state":{"status":"success","data":{"percentages":{"1":36.099998474121094,"2":4.5}}}}
        """;

    [Fact]
    public void Community_SemaVeOranlariBirlestirir()
    {
        var items = SteamSchemaFallback.ParseCommunityPage(Page($"[{SchemaQuery},{PercentQuery}]"), 42);

        Assert.Equal(2, items.Count);
        var a = items.Single(i => i.ApiName == "ACH_A");
        Assert.Equal("Kaçarın Yok", a.Name);
        Assert.True(a.Hidden);
        Assert.Equal(36.1, a.GlobalPercent);
        Assert.Equal("https://cdn.fastly.steamstatic.com/steamcommunity/public/images/apps/42/aaa.jpg", a.IconUrl);
        Assert.False(items.Single(i => i.ApiName == "ACH_B").Hidden);
        Assert.Equal("ACH_A", items[0].ApiName); // en yaygın başarım önce
    }

    [Fact]
    public void Community_SemaYoksaVeyaSayfaBozuksa_Bos()
    {
        Assert.Empty(SteamSchemaFallback.ParseCommunityPage("<html>yok</html>", 42));
        Assert.Empty(SteamSchemaFallback.ParseCommunityPage(Page($"[{PercentQuery}]"), 42));
        Assert.Empty(SteamSchemaFallback.ParseCommunityPage("<script id=\"valve-ssr-data\">{bozuk</script>", 42));
    }

    [Fact]
    public void SteamHunters_ApiAdiVeOraniOkur()
    {
        var items = SteamSchemaFallback.ParseSteamHunters(
            """[{"apiName":"ACH_A","name":"A","description":"d","steamPercentage":10.5},{"apiName":"ACH_B","name":"B","estimatedSteamPercentage":3.0},{"name":"adsız"}]""");

        Assert.Equal(2, items.Count);
        Assert.Equal(10.5, items.Single(i => i.ApiName == "ACH_A").GlobalPercent);
        Assert.Equal(3.0, items.Single(i => i.ApiName == "ACH_B").GlobalPercent);
        Assert.Empty(SteamSchemaFallback.ParseSteamHunters("{ değil dizi"));
    }

    [Fact]
    public void FillPercentages_YalnizcaOraniOlmayanlariTamamlar()
    {
        var items = new[]
        {
            new SteamAchievement("A", "A", "", null, null, false, false, null, null),
            new SteamAchievement("B", "B", "", null, null, false, false, null, 50),
        };
        var hunters = new[]
        {
            new SteamAchievement("a", "A", "", null, null, false, false, null, 7),
            new SteamAchievement("B", "B", "", null, null, false, false, null, 99),
        };

        var result = SteamSchemaFallback.FillPercentages(items, hunters);

        Assert.Equal(7, result[0].GlobalPercent);
        Assert.Equal(50, result[1].GlobalPercent);
    }
}

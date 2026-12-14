using Lancir.Core.Services;

namespace Lancir.Tests.Services;

public class UpdateServiceTests
{
    [Theory]
    [InlineData("v1.2.5.13", "1.2.5.13")]
    [InlineData("1.3", "1.3.0.0")]
    [InlineData("Lancir-2.0.1", "2.0.1.0")]
    public void TryParseVersion_EtiketiCozer(string tag, string expected)
    {
        Assert.True(UpdateService.TryParseVersion(tag, out var v));
        Assert.Equal(Version.Parse(expected), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    public void TryParseVersion_GecersizEtiket(string? tag) =>
        Assert.False(UpdateService.TryParseVersion(tag, out _));

    [Theory]
    [InlineData("1.2.5.13", "1.2.5.12", true)]
    [InlineData("1.2.5", "1.2.5.0", false)]
    [InlineData("1.2.4.99", "1.2.5.0", false)]
    public void IsNewer_Karsilastirir(string latest, string current, bool expected) =>
        Assert.Equal(expected, UpdateService.IsNewer(Version.Parse(latest), Version.Parse(current)));

    [Fact]
    public void Parse_WinX64ZipVarliginiSecer()
    {
        const string json = """
        {"tag_name":"v1.2.6.0","name":"Lancir 1.2.6","body":"notlar","html_url":"https://github.com/x/y/releases/tag/v1.2.6.0",
         "draft":false,"prerelease":false,
         "assets":[{"name":"kaynak.zip","browser_download_url":"https://a/kaynak.zip","size":1},
                   {"name":"Lancir-1.2.6.0-win-x64.zip","browser_download_url":"https://a/app.zip","size":42}]}
        """;
        var info = UpdateService.Parse(json);
        Assert.NotNull(info);
        Assert.Equal(new Version(1, 2, 6, 0), info.Version);
        Assert.Equal("https://a/app.zip", info.DownloadUrl);
        Assert.Equal(42, info.DownloadSize);
    }

    [Fact]
    public void Parse_OnSurumuYoksayar() =>
        Assert.Null(UpdateService.Parse("""{"tag_name":"v9.0","prerelease":true}"""));
}

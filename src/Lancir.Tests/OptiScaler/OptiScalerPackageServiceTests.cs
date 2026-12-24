using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Lancir.Core.OptiScaler;

namespace Lancir.Tests.OptiScaler;

public sealed class OptiScalerPackageServiceTests : IDisposable
{
    private const string AssetUrl = "https://api.github.com/repos/x/y/releases/assets/1";
    private readonly string _root = Directory.CreateTempSubdirectory("lancir_paket").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private sealed class FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string?> Tokens { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Tokens.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(answer(request));
        }
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create))
        {
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        return memory.ToArray();
    }

    private static byte[] GoodPackage() =>
        Zip(("P-2/kur.ps1", "param([string]$SharedDir)"), ("P-2/dxgi.dll", "MZ"), ("P-2/OptiScaler/OptiScaler.ini", "[A]"));

    private static OptiScalerRelease Release(byte[] zip, string? sha = null, string url = AssetUrl) =>
        new("P-2", "", DateTimeOffset.UtcNow, url, zip.Length, sha ?? Convert.ToHexStringLower(SHA256.HashData(zip)));

    private static (OptiScalerPackageService Service, FakeGitHub GitHub) Serving(byte[] body, HttpStatusCode code = HttpStatusCode.OK)
    {
        var gitHub = new FakeGitHub(_ => new HttpResponseMessage(code) { Content = new ByteArrayContent(body) });
        return (new OptiScalerPackageService(new HttpClient(gitHub)), gitHub);
    }

    [Fact]
    public async Task Reads_the_latest_release_with_the_key()
    {
        var (service, gitHub) = Serving(Encoding.UTF8.GetBytes($$"""
            {"tag_name":"OptiScaler-NR-1","body":"notlar","draft":false,"published_at":"2026-12-22T21:26:26Z",
             "assets":[{"name":"oku.txt","url":"a","size":1},{"name":"p.zip","url":"{{AssetUrl}}","size":42,"digest":"sha256:ABCD"}]}
            """));
        var release = await service.GetLatestAsync(" anahtar ");
        Assert.NotNull(release);
        Assert.Equal(("OptiScaler-NR-1", "notlar", AssetUrl, 42L, "abcd"), (release.Tag, release.Notes, release.AssetUrl, release.Size, release.Sha256));
        Assert.Equal("Bearer anahtar", Assert.Single(gitHub.Tokens));
    }

    [Theory]
    [InlineData("""{"tag_name":"x","assets":[{"name":"oku.txt","url":"a"}]}""")]
    [InlineData("""{"tag_name":"..","assets":[{"name":"p.zip","url":"a"}]}""")]
    [InlineData("""{"tag_name":"x","draft":true,"assets":[{"name":"p.zip","url":"a"}]}""")]
    public void A_release_without_a_usable_package_is_ignored(string json) => Assert.Null(OptiScalerPackageService.Parse(json));

    [Theory]
    [InlineData(HttpStatusCode.NotFound, null)]
    [InlineData(HttpStatusCode.NotFound, "anahtar")]
    [InlineData(HttpStatusCode.Unauthorized, "anahtar")]
    [InlineData(HttpStatusCode.Forbidden, "anahtar")]
    public async Task Refusals_become_readable_messages(HttpStatusCode code, string? token)
    {
        var (service, _) = Serving([], code);
        var e = await Assert.ThrowsAsync<OptiScalerException>(() => service.GetLatestAsync(token));
        Assert.DoesNotContain(((int)code).ToString(), e.Message);
    }

    [Fact]
    public async Task Downloads_verifies_and_unpacks()
    {
        var zip = GoodPackage();
        var (service, gitHub) = Serving(zip);
        var folder = await service.DownloadAsync(Release(zip), _root, "anahtar");
        Assert.Equal(Path.Combine(_root, "Paketler", "P-2"), folder);
        Assert.Null(OptiScalerPackage.Problem(folder));
        Assert.Equal([folder], Directory.GetFileSystemEntries(Path.Combine(_root, "Paketler"))); // ara dosya kalmaz
        Assert.Equal([folder], OptiScalerPackageService.Downloaded(_root));

        await service.DownloadAsync(Release(zip), _root, "anahtar");
        Assert.Single(gitHub.Tokens); // inmiş paket yeniden indirilmez
    }

    [Fact]
    public async Task A_wrong_or_broken_package_leaves_nothing_behind()
    {
        var good = GoodPackage();
        var missing = Zip(("P-2/oku.txt", ""));
        byte[] notZip = [1, 2, 3];
        foreach (var (body, release) in new[] { (good, Release(good, sha: "00")), (missing, Release(missing)), (notZip, Release(notZip)) })
        {
            await Assert.ThrowsAsync<OptiScalerException>(() => Serving(body).Service.DownloadAsync(release, _root, null));
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "Paketler")));
        }
    }

    [Fact]
    public async Task The_key_is_never_sent_outside_GitHub()
    {
        var zip = GoodPackage();
        var (service, gitHub) = Serving(zip);
        await Assert.ThrowsAsync<OptiScalerException>(() => service.DownloadAsync(Release(zip, url: "https://api.github.com.kotu.example/1"), _root, "anahtar"));
        Assert.Empty(gitHub.Tokens);
    }

    [Fact]
    public void An_update_is_a_later_release_with_another_name()
    {
        var release = new OptiScalerRelease("P-2", "", new DateTimeOffset(2026, 12, 22, 21, 0, 0, TimeSpan.Zero), AssetUrl, 1, null);
        string Package(string name, int day)
        {
            var dll = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, name)).FullName, "dxgi.dll");
            File.WriteAllText(dll, "MZ");
            File.SetLastWriteTimeUtc(dll, new DateTime(2026, 12, day, 0, 0, 0, DateTimeKind.Utc));
            return Path.GetDirectoryName(dll)!;
        }

        Assert.True(OptiScalerPackageService.IsNewer(release, null));
        Assert.True(OptiScalerPackageService.IsNewer(release, Package("P-1", 20)));
        Assert.False(OptiScalerPackageService.IsNewer(release, Package("p-2", 20)));
        Assert.False(OptiScalerPackageService.IsNewer(release, Package("kendi-derlemem", 24)));
    }

    [Fact]
    public void Compares_the_games_dll_with_the_package()
    {
        var game = Path.Combine(_root, "oyun.dll");
        var package = Directory.CreateDirectory(Path.Combine(_root, "paket")).FullName;
        var dll = Path.Combine(package, "dxgi.dll");
        Assert.Null(OptiScalerPackage.Compare(game, package));
        File.WriteAllText(game, "bir");
        File.WriteAllText(dll, "bir");
        Assert.Null(OptiScalerPackage.Compare(game, null));
        Assert.Equal(OptiScalerPackageState.Current, OptiScalerPackage.Compare(game, package));
        File.WriteAllText(dll, "iki");
        Assert.Equal(OptiScalerPackageState.UpdateAvailable, OptiScalerPackage.Compare(game, package));
        File.SetLastWriteTime(dll, DateTime.Now.AddDays(-1));
        Assert.Equal(OptiScalerPackageState.PackageIsOlder, OptiScalerPackage.Compare(game, package));
    }

    [Fact]
    public void Earlier_packages_outside_the_shared_folder_are_remembered()
    {
        string Package(string name)
        {
            var dir = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
            Directory.CreateDirectory(Path.Combine(dir, "OptiScaler"));
            foreach (var file in (string[])["kur.ps1", "dxgi.dll", @"OptiScaler\OptiScaler.ini"])
            {
                File.WriteAllText(Path.Combine(dir, file), "param($GameDir, $SharedDir) # " + name);
            }

            return dir;
        }

        var shared = Directory.CreateDirectory(Path.Combine(_root, "ortak")).FullName;
        var (first, second) = (Package("bir"), Package("iki"));
        File.WriteAllText(Path.Combine(shared, "paket.txt"), first); // kur.ps1 yazdı
        OptiScalerPackage.Record(shared, second);
        OptiScalerPackage.Record(shared, second);
        Assert.Equal(second, OptiScalerPackage.Recorded(shared));
        Assert.Equal([second, first], OptiScalerPackage.Known(shared));

        File.Delete(Path.Combine(first, "dxgi.dll"));
        Assert.Equal([second], OptiScalerPackage.Known(shared));
    }

    [Fact]
    public void Installed_game_is_listed_once()
    {
        File.WriteAllText(Path.Combine(_root, "games_seen.txt"), "S:\\G\\Bir\\dxgi.dll|S:\\G\\Bir\\OptiScaler\\OptiScaler.ini"); // satır sonu yok
        var game = new OptiScalerStatus(@"S:\G\Iki", "winmm.dll", "1", DateTime.Now, _root);
        OptiScalerGames.Add(_root, game);
        OptiScalerGames.Add(_root, game with { Folder = @"s:\g\iki" });
        Assert.Equal([@"S:\G\Bir\dxgi.dll", @"S:\G\Iki\winmm.dll"], OptiScalerGames.Read(_root).Select(g => g.Dll));
    }

    [Fact]
    public void Unreal_games_are_installed_beside_the_real_exe()
    {
        var game = Directory.CreateDirectory(Path.Combine(_root, "Oyun")).FullName;
        var launcher = Path.Combine(game, "Oyun.exe");
        var real = Directory.CreateDirectory(Path.Combine(game, @"Proje\Binaries\Win64")).FullName;
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(game, @"Engine\Binaries\Win64")).FullName, "X-Shipping.exe"), "");
        File.WriteAllText(Path.Combine(real, "Proje-Win64-Shipping.exe"), "");
        Assert.Equal(real, OptiScalerGameFolder.Of(launcher));
        Assert.Equal(real, OptiScalerGameFolder.Of(Path.Combine(real, "Proje-Win64-Shipping.exe")));

        var plain = Directory.CreateDirectory(Path.Combine(_root, "Duz")).FullName;
        Assert.Equal(plain, OptiScalerGameFolder.Of(Path.Combine(plain, "duz.exe")));
        Assert.Null(OptiScalerGameFolder.Of(" "));
    }
}

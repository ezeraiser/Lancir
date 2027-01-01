using System.Text;
using Lancir.Core.OptiScaler;

namespace Lancir.Tests.OptiScaler;

public sealed class OptiScalerReadingTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lancir_opti").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void Reads_both_game_lists()
    {
        var seen = OptiScalerGames.FromSeenList("\uFEFFS:\\G\\Bir\\dxgi.dll|S:\\G\\Bir\\OptiScaler\\OptiScaler.ini\r\nbozuk\r\nyol|x\r\n");
        Assert.Equal(@"S:\G\Bir", Assert.Single(seen).Folder);

        var json = OptiScalerGames.FromJson("""[ { "name": "A", "path": "S:\\G\\Iki\\Binaries\\Win64" }, { "value": [ "@{name=B; path=S:\\G\\bir; state=installed}" ] } ]""");
        Assert.Equal([@"S:\G\Iki\Binaries\Win64", @"S:\G\bir"], json.Select(g => g.Folder));
    }

    [Theory]
    [InlineData(@"S:\Games\The.Blood\Dawn\Binaries\Win64", "The.Blood")]
    [InlineData(@"S:\Games\CONTROL", "CONTROL")]
    public void Names_a_game_by_its_folder(string folder, string name) => Assert.Equal(name, OptiScalerGames.NameOf(folder));

    [Fact]
    public void Running_program_must_be_inside_the_folder()
    {
        Assert.Equal("oyun.exe", RunningPrograms.FirstIn([@"S:\G\Bir"], [@"S:\G\Biri\x.exe", @"s:\g\bir\alt\oyun.exe"]));
        Assert.Null(RunningPrograms.FirstIn([@"S:\G\B"], [@"S:\G\Bir\x.exe"]));
        Assert.Contains(Environment.ProcessPath!, RunningPrograms.Paths(), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Package_needs_a_script_that_knows_the_shared_folder()
    {
        var package = Directory.CreateDirectory(Path.Combine(_root, "paket", "OptiScaler")).Parent!.FullName;
        File.WriteAllText(Path.Combine(package, "dxgi.dll"), "MZ");
        File.WriteAllText(Path.Combine(package, @"OptiScaler\OptiScaler.ini"), "");
        Assert.NotNull(OptiScalerPackage.Problem(package));
        File.WriteAllText(Path.Combine(package, "kur.ps1"), "param([string]$SharedDir)");
        Assert.Null(OptiScalerPackage.Problem(package));
        Assert.Null(OptiScalerPackage.Recorded(_root));
        OptiScalerPackage.Record(_root, package);
        Assert.Equal(package, OptiScalerPackage.Recorded(_root));
    }

    [Fact]
    public void Another_mods_dll_is_not_taken_for_OptiScaler()
    {
        File.WriteAllText(Path.Combine(_root, "OptiScaler.ini"), "[DlssNr]");
        File.WriteAllText(Path.Combine(_root, "dxgi.dll"), "MZ");
        Assert.Null(OptiScalerStatus.Read(_root));
        Assert.Null(OptiScalerStatus.Read(null));
    }

    [Fact]
    public void Shared_folder_comes_from_a_games_ini()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_root, "ortak")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(_root, "oyun")).FullName;
        File.WriteAllText(Path.Combine(game, "OptiScaler.ini"), $"[Libraries]\nOptiDllPath = {shared}\n");
        Assert.Null(OptiScalerStatus.FindSharedFolder([game])); // Yönetici yok
        File.WriteAllText(Path.Combine(shared, ManagerPage.ExeName), "");
        Assert.Equal(shared, OptiScalerStatus.FindSharedFolder([Path.Combine(_root, "yok"), game]));
    }

    /// <summary>Bu test derlemesinin kendisi (gömülü ayarlar.html / basit.js / yonetici.js / yonetici.css ile) tek dosyalık bir pakete konur.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reads_the_page_out_of_a_single_file_exe(bool compressed)
    {
        var assembly = File.ReadAllBytes(typeof(OptiScalerReadingTests).Assembly.Location);
        var stored = assembly;
        if (compressed)
        {
            var packed = new MemoryStream();
            using (var deflate = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.Fastest))
            {
                deflate.Write(assembly);
            }

            stored = packed.ToArray();
        }

        var exe = new MemoryStream();
        using var writer = new BinaryWriter(exe, Encoding.UTF8);
        writer.Write(new byte[64]);
        writer.Write((long)(64 + 8 + 32 + stored.Length));
        writer.Write(Convert.FromHexString("8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE"));
        var at = exe.Position;
        writer.Write(stored);
        writer.Write(6u);
        writer.Write(0u);
        writer.Write(1);
        writer.Write("kimlik");
        writer.Write(new byte[40]);
        writer.Write(at);
        writer.Write((long)assembly.Length);
        writer.Write(compressed ? (long)stored.Length : 0L);
        writer.Write((byte)1);
        writer.Write("OptiScaler Yonetici.dll");
        var path = Path.Combine(_root, ManagerPage.ExeName);
        File.WriteAllBytes(path, exe.ToArray());

        var page = ManagerPage.Load(path);
        Assert.Contains("örnek sayfa", page.Html);
        Assert.Equal(["basit.js", "yonetici.js"], page.Scripts.Select(s => s.Key)); // yonetici.js ötekileri kullanır, sonda olmalı
        Assert.Contains("örnek ek betik", page.Scripts[0].Value);
        Assert.Contains("örnek betik", page.Scripts[1].Value);
        Assert.Contains("örnek stil", page.Style);
    }

    [Fact]
    public void A_file_that_is_not_the_manager_is_refused()
    {
        var path = Path.Combine(_root, ManagerPage.ExeName);
        File.WriteAllBytes(path, new byte[4096]);
        Assert.Throws<OptiScalerException>(() => ManagerPage.Load(path));
        Assert.Throws<OptiScalerException>(() => ManagerPage.Load(path + ".yok"));
    }
}

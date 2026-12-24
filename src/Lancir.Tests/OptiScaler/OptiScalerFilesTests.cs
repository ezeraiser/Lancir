using System.Text;
using System.Text.Json.Nodes;
using Lancir.Core.OptiScaler;

namespace Lancir.Tests.OptiScaler;

/// <summary>Yönetici sayfasının dosya kuralları: yalnız oyun/ortak klasör, yalnız .ini, önce yedek, oyun açıkken yazma yok.</summary>
public sealed class OptiScalerFilesTests : IDisposable
{
    private const string Ini = "OptiScaler/OptiScaler.ini";
    private readonly string _root = Directory.CreateTempSubdirectory("lancir_opti").FullName;
    private readonly HashSet<string> _running = [];
    private readonly OptiScalerFiles _files;
    private readonly OptiScalerGame _a;
    private readonly OptiScalerGame _b;

    public OptiScalerFilesTests()
    {
        Make(@"a\OptiScaler\OptiScaler.ini", "[X]\r\nK=1\r\n");
        Make(@"b\OptiScaler\OptiScaler.ini", "[X]\nK=ş\n", bom: true);
        Make(@"ortak\FrameGen\dlssg_sm86.ini", "[G]\nE=1\n");
        Make(@"a2\OptiScaler.ini", "gizli");
        Make(@"a\dxgi.dll", "MZ");
        _a = new OptiScalerGame(Path.Combine(_root, @"a\dxgi.dll"), "");
        _b = new OptiScalerGame(Path.Combine(_root, @"b\dxgi.dll"), "");
        _files = new OptiScalerFiles(Path.Combine(_root, "ortak"), () => [_a, _b],
            folders => folders.Any(f => _running.Contains(Path.GetFileName(f))) ? "oyun.exe" : null);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string At(string relative) => Path.Combine(_root, relative);

    private void Make(string relative, string text, bool bom = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(relative))!);
        File.WriteAllText(At(relative), text, new UTF8Encoding(bom));
    }

    [Fact]
    public void Reads_text_size_and_folder_list()
    {
        Assert.Equal("[X]\r\nK=1\r\n", _files.Text(_a.Id, Ini));
        Assert.Equal("\uFEFF[X]\nK=ş\n", _files.Text(_b.Id, Ini));
        Assert.Null(_files.Text(_a.Id, "yok.ini"));
        Assert.Equal(2, _files.Size(_a.Id, "dxgi.dll"));
        Assert.Equal(2, _files.List(_a.Id, "").Count);
        Assert.Empty(_files.List(_a.Id, "yok"));
    }

    [Theory]
    [InlineData("../a2/OptiScaler.ini")]
    [InlineData("..\\b\\dxgi.dll")]
    [InlineData("OptiScaler/../../a2/OptiScaler.ini")]
    [InlineData("C:\\Windows\\win.ini")]
    public void Never_leaves_the_folder(string path) => Assert.Throws<OptiScalerException>(() => _files.Text(_a.Id, path));

    [Fact]
    public void Only_listed_games_and_only_ini_files()
    {
        Assert.Throws<OptiScalerException>(() => _files.Text("listede-yok", Ini));
        Assert.Throws<OptiScalerException>(() => _files.Write([new(_a.Id, "dxgi.dll", "MZ", "x")]));
        Assert.Equal("MZ", File.ReadAllText(At(@"a\dxgi.dll")));
    }

    [Fact]
    public void Writes_all_or_nothing()
    {
        Assert.Throws<OptiScalerException>(() => _files.Write([new(_a.Id, Ini, "[X]\r\nK=1\r\n", "[X]\r\nK=2\r\n"), new(_b.Id, Ini, "eski", "yeni")]));
        Assert.Contains("K=1", File.ReadAllText(At(@"a\OptiScaler\OptiScaler.ini")));
        Assert.False(File.Exists(At(@"a\OptiScaler\OptiScaler.ini.kontrolbak")));
    }

    [Fact]
    public void Does_not_write_while_a_game_runs()
    {
        _running.Add("b");
        Assert.Throws<OptiScalerException>(() => _files.Write([new(_b.Id, Ini, "\uFEFF[X]\nK=ş\n", "x")]));
        Assert.Throws<OptiScalerException>(() => _files.Write([new("ortak", "FrameGen/dlssg_sm86.ini", "[G]\nE=1\n", "[G]\nE=0\n")]));
        _files.Write([new(_a.Id, Ini, "[X]\r\nK=1\r\n", "[X]\r\nK=2\r\n")]); // kapalı oyun yazılabilir
        Assert.Contains("K=2", File.ReadAllText(At(@"a\OptiScaler\OptiScaler.ini")));
    }

    [Fact]
    public void Keeps_line_ends_and_bom_and_undoes_the_save()
    {
        _files.Write([new(_a.Id, Ini, "[X]\r\nK=1\r\n", "[X]\r\nK=2\r\n"), new(_b.Id, Ini, "\uFEFF[X]\nK=ş\n", "\uFEFF[X]\nK=ğ\n")]);
        var a = At(@"a\OptiScaler\OptiScaler.ini");
        Assert.Equal(Encoding.UTF8.GetBytes("[X]\r\nK=2\r\n"), File.ReadAllBytes(a));
        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFF[X]\nK=ğ\n"), File.ReadAllBytes(At(@"b\OptiScaler\OptiScaler.ini")));
        Assert.False(File.Exists(a + ".yeni"));

        _files.Undo(_a.Id, Ini);
        Assert.Contains("K=1", File.ReadAllText(a));
        _files.Undo(_a.Id, Ini);
        Assert.Contains("K=2", File.ReadAllText(a));
    }

    [Fact]
    public void Does_not_rewrite_a_file_that_is_not_utf8()
    {
        var a = At(@"a\OptiScaler\OptiScaler.ini");
        File.WriteAllBytes(a, [0x5B, 0xFF, 0x5D]);
        Assert.Throws<OptiScalerException>(() => _files.Write([new(_a.Id, Ini, _files.Text(_a.Id, Ini)!, "x")]));
        Assert.Equal(3, File.ReadAllBytes(a).Length);
    }

    [Fact]
    public void Bridge_lists_games_with_the_name_from_the_library()
    {
        File.WriteAllText(At(@"ortak\games_seen.txt"), $"{_a.Dll}|{At(@"a\OptiScaler\OptiScaler.ini")}\r\n{_b.Dll}|\r\n");
        var bridge = new OptiScalerBridge(At("ortak"), () => new Dictionary<string, string> { [_a.Id] = "Oyun A" }, () => [At(@"b\oyun.exe")]);
        var games = bridge.Run("durum", [])!["oyunlar"]!.AsArray();

        Assert.Equal(["Oyun A", "b"], games.Select(g => (string)g!["ad"]!));
        Assert.Equal("OptiScaler/OptiScaler.ini", (string)games[0]!["ini"]!);
        Assert.Null(games[0]!["calisan"]);
        Assert.Equal("oyun.exe", (string)games[1]!["calisan"]!);
        Assert.Throws<OptiScalerException>(() => bridge.Run("bilinmeyen", new JsonObject()));
    }
}

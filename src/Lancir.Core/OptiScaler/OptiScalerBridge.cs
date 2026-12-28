using System.Diagnostics;
using System.Text.Json.Nodes;
using static Lancir.Core.OptiScaler.OptiScalerException;

namespace Lancir.Core.OptiScaler;

/// <summary>
/// Yönetici sayfasının istediği disk işlemleri (OptiScaler deposunda yonetici/Pencere.cs ile aynı konuşma):
/// {"no":1,"is":"metin","v":{...}} gelir, {"no":1,"sonuc":...} ya da {"no":1,"hata":"..."} döner.
/// Pencere açan işlemler (exe/paket seçme, kurulum) arayüz tarafındadır.
/// </summary>
/// <param name="sharedFolder">Ortak OptiScaler klasörü.</param>
/// <param name="gameNames">Exe klasörü (<see cref="OptiScalerGame.IdOf"/>) → oyunun Lancir'daki adı.</param>
/// <param name="runningPrograms">Çalışan programların yolları.</param>
public sealed class OptiScalerBridge(string sharedFolder, Func<IReadOnlyDictionary<string, string>> gameNames, Func<IReadOnlyList<string>> runningPrograms)
{
    private volatile IReadOnlyList<OptiScalerGame> _games = OptiScalerGames.Read(sharedFolder);
    private OptiScalerFiles? _files;

    public string SharedFolder { get; } = sharedFolder;

    private OptiScalerFiles Files => _files ??= new OptiScalerFiles(SharedFolder, () => _games, folders => RunningPrograms.FirstIn(folders, runningPrograms()));

    public string NameOf(string folder) =>
        gameNames().TryGetValue(OptiScalerGame.IdOf(folder), out var name) ? name : OptiScalerGames.NameOf(folder);

    public JsonNode? Run(string operation, JsonObject v)
    {
        switch (operation)
        {
            case "durum":
                return State();
            case "metin":
                return Files.Text(Arg(v, "kok"), Arg(v, "yol"));
            case "boyut":
                return Files.Size(Arg(v, "kok"), Arg(v, "yol"));
            case "liste":
                return new JsonArray([.. Files.List(Arg(v, "kok"), Arg(v, "yol")).Select(e => new JsonObject { ["name"] = e.Name, ["dir"] = e.IsFolder })]);
            case "sistem":
                return new JsonObject
                {
                    ["kartlar"] = new JsonArray([.. OptiScalerSystem.Cards()
                        .Select(c => new JsonObject { ["ad"] = c.Name, ["uretici"] = c.Vendor, ["aygit"] = c.Device })]),
                    ["api"] = OptiScalerSystem.Api(Files.Resolve(Arg(v, "kok"), "OptiScaler/OptiScaler.log")),
                };
            case "yaz":
                Files.Write([.. (v["dosyalar"] as JsonArray ?? []).Select(f => (JsonObject)f!)
                    .Select(f => new IniWrite(Arg(f, "kok"), Arg(f, "yol"), Arg(f, "eski"), Arg(f, "yeni")))]);
                return true;
            case "paketGec":
                // sayfa yalnızca gösterdiği paketi söyler; hâlâ en yenisi mi diye yeniden bakılır
                var newer = OptiScalerPackage.Recorded(SharedFolder) is { } chosen ? OptiScalerPackage.Newer(chosen) : null;
                if (newer is null || !newer.Equals(Arg(v, "klasor"), StringComparison.OrdinalIgnoreCase))
                {
                    throw new OptiScalerException(L("Paketler değişmiş. 'Yenile' ile listeyi yenile.", "The packages changed. Refresh the list."));
                }

                OptiScalerPackage.Record(SharedFolder, newer);
                return true;
            case "gerial":
                Files.Undo(Arg(v, "kok"), Arg(v, "yol"));
                return true;
            case "klasorAc":
                var dir = Files.Resolve(Arg(v, "kok"), "");
                if (!Directory.Exists(dir))
                {
                    throw new OptiScalerException(L("Klasör yok: ", "No such folder: ") + dir);
                }

                using (Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { dir } }))
                {
                }

                return true;
            default:
                throw new OptiScalerException(L("Lancir bu işlemi tanımıyor (OptiScaler Yönetici daha yeni olabilir): ",
                    "Lancir does not know this operation (OptiScaler Manager may be newer): ") + operation);
        }
    }

    public static string Arg(JsonObject v, string key) =>
        v[key]?.GetValue<string>() ?? throw new OptiScalerException(L("Eksik bilgi: ", "Missing: ") + key);

    private JsonObject State()
    {
        _games = OptiScalerGames.Read(SharedFolder);
        var running = runningPrograms();
        var package = OptiScalerPackage.Recorded(SharedFolder);
        var packageDll = package is null ? null : Path.Combine(package, "dxgi.dll");
        var list = new JsonArray();
        foreach (var game in _games)
        {
            var dll = OptiScalerPackage.DllInfo(game.Dll);
            var ini = new[] { game.Ini, Path.Combine(game.Folder, @"OptiScaler\OptiScaler.ini"), Path.Combine(game.Folder, "OptiScaler.ini") }
                .FirstOrDefault(p => p.StartsWith(game.Folder + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(p));
            var backup = ini + OptiScalerFiles.BackupExtension;
            list.Add(new JsonObject
            {
                ["kimlik"] = game.Id,
                ["ad"] = NameOf(game.Folder),
                ["klasor"] = game.Folder,
                ["dll"] = Path.GetFileName(game.Dll),
                ["klasorVar"] = Directory.Exists(game.Folder),
                ["ini"] = ini?[(game.Folder.Length + 1)..].Replace('\\', '/'),
                ["yedek"] = ini is not null && File.Exists(backup) ? Stamp(File.GetLastWriteTime(backup)) : null,
                ["surum"] = dll?.Version,
                ["tarih"] = dll is null ? null : Stamp(dll.Value.Date),
                ["guncel"] = packageDll is null || dll is null ? null : OptiScalerPackage.SameFile(game.Dll, packageDll),
                ["paketEski"] = packageDll is not null && dll is not null && File.GetLastWriteTime(packageDll) < dll.Value.Date.AddMinutes(-1),
                ["calisan"] = RunningPrograms.FirstIn([game.Folder], running),
            });
        }

        var info = packageDll is null ? null : OptiScalerPackage.DllInfo(packageDll);
        var newer = package is null ? null : OptiScalerPackage.Newer(package);
        return new JsonObject
        {
            ["ortak"] = SharedFolder,
            ["oyunlar"] = list,
            ["paket"] = package is null ? null : new JsonObject
            {
                ["klasor"] = package,
                ["ad"] = Path.GetFileName(package),
                ["surum"] = info?.Version,
                ["tarih"] = info is null ? null : Stamp(info.Value.Date),
            },
            ["yeniPaket"] = newer is null ? null : new JsonObject
            {
                ["klasor"] = newer,
                ["ad"] = Path.GetFileName(newer),
                ["tarih"] = Stamp(OptiScalerPackage.MadeAt(newer)),
            },
        };
    }

    private static string Stamp(DateTime time) => time.ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Lancir.App.Services;
using Lancir.App.ViewModels;
using Lancir.Core.OptiScaler;
using Lancir.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lancir.App.Views;

/// <summary>
/// OptiScaler Yönetici'nin sayfasını Lancir'ın içinde, Lancir'ın renkleriyle gösterir. Sayfa ortak klasördeki exe'den okunur
/// (<see cref="ManagerPage"/>), disk işlemlerini <see cref="OptiScalerBridge"/> yapar. Hiçbir şey internetten yüklenmez.
/// Tarayıcı bileşeni yalnızca sayfa açıkken yaşar; kaydedilmemiş değişiklik yoksa ayrıldıktan bir süre sonra kapatılır.
/// </summary>
public partial class OptiScalerView : UserControl
{
    private const string Address = "https://optiscaler.invalid/";
    private readonly DispatcherTimer _closeTimer = new() { Interval = TimeSpan.FromSeconds(45) };
    private WebView2? _web;
    private ManagerPage? _page;
    private OptiScalerBridge? _bridge;
    private bool _opening;
    private bool _openAgain;
    private bool _loaded;

    public OptiScalerView()
    {
        InitializeComponent();
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (!IsVisible && !_opening && Model is { UnsavedChanges: 0 })
            {
                CloseWeb();
            }
        };
        IsVisibleChanged += async (_, _) =>
        {
            _closeTimer.Stop();
            if (IsVisible)
            {
                await OpenAsync();
            }
            else
            {
                _closeTimer.Start();
            }
        };
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is OptiScalerViewModel model)
            {
                model.OpenRequested += async () =>
                {
                    if (IsVisible)
                    {
                        await OpenAsync();
                    }
                };
                model.Settings.SettingsChanged += () => Dispatcher.BeginInvoke(ApplyZoom);
            }
        };
    }

    /// <summary>Oyun panelindeki sekmede: oyun listesi ve başlık yoktur, sayfa hep seçili oyunu gösterir.</summary>
    public bool FollowsGame { get; set; }

    private OptiScalerViewModel? Model => DataContext as OptiScalerViewModel;

    private async Task OpenAsync()
    {
        if (Model is not { } model || (FollowsGame && model.RequestedGame is null))
        {
            return;
        }

        if (_opening)
        {
            _openAgain = true; // açılırken başka oyun istendi
            return;
        }

        _opening = true;
        try
        {
            if (_web is not null && model.UnsavedChanges > 0)
            {
                await ShowRequestedGameAsync(); // değişiklikler dururken tarayıcı kapatılmaz
                return;
            }

            var folder = await model.FindFolderAsync();
            if (folder is null)
            {
                CloseWeb();
                model.Problem = Loc.F("Ortak OptiScaler klasörü bulunamadı. İçinde \"{0}\" olan klasörü seç.", ManagerPage.ExeName);
                return;
            }

            if (_web is not null && _bridge?.SharedFolder == folder)
            {
                await ShowRequestedGameAsync();
                return;
            }

            CloseWeb();
            _page = await Task.Run(() => ManagerPage.Load(Path.Combine(folder, ManagerPage.ExeName)));
            _bridge = await Task.Run(() => new OptiScalerBridge(folder, model.GameNames, RunningPrograms.Paths));
            model.Problem = null;
            model.PendingChanges = null;
            await StartWebAsync();
        }
        catch (Exception e) when (e is OptiScalerException or IOException or UnauthorizedAccessException)
        {
            CloseWeb();
            model.Problem = e.Message;
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            CloseWeb();
            model.Problem = Loc.F("Sayfa açılamadı. Windows'un WebView2 bileşeni gerekli.\n{0}", e.Message);
        }
        finally
        {
            _opening = false;
        }

        if (_openAgain)
        {
            _openAgain = false;
            await OpenAsync();
        }
    }

    private async Task StartWebAsync()
    {
        var web = new WebView2 { DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(OptiScalerTheme.Background(FollowsGame)) };
        _web = web;
        Host.Children.Add(web);
        await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.AppDataFolder, "cache", "webview2")));

        var core = web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsZoomControlEnabled = false; // ölçek Lancir'ın arayüz boyutunu izler
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => e.Response = Respond(core.Environment, e.Request.Uri);
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Address, StringComparison.Ordinal);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += async (_, e) => await AnswerAsync(web, e.WebMessageAsJson);
        core.NavigationCompleted += async (_, _) =>
        {
            _loaded = true;
            await ShowRequestedGameAsync();
        };

        // sayfanın kendi dil seçicisi gizlidir; Lancir hangi dildeyse o
        await core.AddScriptToExecuteOnDocumentCreatedAsync($"localStorage.setItem('dil', '{(AppLanguage.IsTurkish ? "tr" : "en")}');");
        ApplyZoom();
        core.Navigate(Address);
    }

    private void CloseWeb()
    {
        if (_web is { } web)
        {
            _web = null;
            Host.Children.Remove(web);
            web.Dispose();
        }

        _loaded = false;
        _page = null;
        _bridge = null;
        if (Model is { } model)
        {
            model.UnsavedChanges = 0;
            model.ShownFolder = null;
        }
    }

    // pencerenin ölçek dönüşümü tarayıcı alanının yalnızca boyutunu değiştirir, içeriğini değil
    private void ApplyZoom()
    {
        if (_web?.CoreWebView2 is not null && Model is { } model)
        {
            _web.ZoomFactor = Math.Clamp(model.Settings.Load().UiZoom, 0.5, 2);
        }
    }

    /// <summary>İstenen oyunun ayarlarını açar. Kaydedilmemiş değişiklik varsa sayfa yerinden oynatılmaz, panelde kullanıcıya sorulur.</summary>
    private async Task ShowRequestedGameAsync()
    {
        if (!_loaded || _web?.CoreWebView2 is not { } core || Model is not { RequestedGame: { } game } model)
        {
            return;
        }

        if (!FollowsGame)
        {
            model.RequestedGame = null;
        }

        if (model.UnsavedChanges > 0)
        {
            model.PendingChanges = FollowsGame && model.ShownFolder is { } shown && shown != game.Folder
                ? Loc.F("{0} oyununun OptiScaler ayarlarında kaydedilmemiş {1} değişiklik var.", _bridge?.NameOf(shown) ?? "", model.UnsavedChanges)
                : null;
            return;
        }

        model.PendingChanges = null;
        model.ShownFolder = game.Folder;
        var id = JsonSerializer.Serialize(OptiScalerGame.IdOf(game.Folder));

        // sırayla çalışır: oyunlar arasında hızlı geçişte iki yükleme birbirine karışmasın, son istenen kalsın
        await core.ExecuteScriptAsync($$"""
            window.lancirQueue = (window.lancirQueue ?? Promise.resolve()).then(async () => {
              for (let i = 0; i < 100 && !(Y.durum && document.querySelector("#yon table")); i++) await new Promise(r => setTimeout(r, 50));
              const tab = Y.open?.length === 1 && Y.open[0].kimlik === {{id}} ? S.tab : 0;
              if (Y.open) await showList();
              const find = () => Y.durum?.oyunlar.find(g => g.kimlik === {{id}});
              if (!find()?.ini) await showList(); // sayfa açıkken kurulmuş olabilir
              const game = find();
              if (!game?.ini) return say(L("Bu oyun OptiScaler'ın listesinde henüz yok. Oyunu OptiScaler ile bir kez aç ya da OptiScaler sayfasındaki 'Oyun ekle…' ile ekle.", "OptiScaler does not list this game yet. Start the game with OptiScaler once, or add it with 'Add a game…' on the OptiScaler page."), true);
              await showGame(game);
              if (tab) { S.tab = tab; render(); }
            }).catch(e => say(e.message, true));
            """);
    }

    private CoreWebView2WebResourceResponse Respond(CoreWebView2Environment environment, string uri)
    {
        var name = uri.StartsWith(Address, StringComparison.Ordinal) ? uri[Address.Length..].Split('?', '#')[0] : "\0";
        var (body, type) = name switch
        {
            "" => (BuildHtml(_page), "text/html"),
            "yonetici.css" => (_page?.Style, "text/css"),
            "lancir.css" => (OptiScalerTheme.Css(FollowsGame), "text/css"),
            _ => (_page?.Scripts.FirstOrDefault(s => s.Key == name).Value, "text/javascript"),
        };
        return body is null
            ? environment.CreateWebResourceResponse(null, 404, "Not Found", "")
            : environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)), 200, "OK",
                $"Content-Type: {type}; charset=utf-8\nCache-Control: no-store");
    }

    private static string? BuildHtml(ManagerPage? page)
    {
        if (page is null)
        {
            return null;
        }

        var html = page.Html;
        var head = html.IndexOf("</head>", StringComparison.Ordinal);
        var body = html.LastIndexOf("</body>", StringComparison.Ordinal);
        return head < 0 || body < head
            ? null
            : html[..head] + "<link rel=\"stylesheet\" href=\"yonetici.css\"><link rel=\"stylesheet\" href=\"lancir.css\">" + html[head..body]
              + string.Concat(page.Scripts.Select(s => $"<script src=\"{s.Key}\"></script>")) + html[body..];
    }

    private async Task AnswerAsync(WebView2 web, string json)
    {
        if (_bridge is not { } bridge || JsonNode.Parse(json) is not JsonObject message || message["no"] is not { } number)
        {
            return;
        }

        var reply = new JsonObject { ["no"] = number.GetValue<int>() };
        try
        {
            var operation = OptiScalerBridge.Arg(message, "is");
            var v = message["v"] as JsonObject ?? [];
            reply["sonuc"] = operation is "exeSec" or "paketSec" or "degisen" or "kur" or "dil"
                ? RunWindowOperation(web, bridge, operation, v)
                : await Task.Run(() => bridge.Run(operation, v));
        }
        catch (Exception e)
        {
            reply["hata"] = e.Message;
        }

        Post(web, reply);
    }

    private void Post(WebView2 web, JsonObject message)
    {
        if (ReferenceEquals(web, _web))
        {
            web.CoreWebView2.PostWebMessageAsJson(message.ToJsonString());
        }
    }

    private JsonNode? RunWindowOperation(WebView2 web, OptiScalerBridge bridge, string operation, JsonObject v)
    {
        switch (operation)
        {
            case "dil":
                return true;
            case "degisen":
                Model!.UnsavedChanges = v["sayi"]?.GetValue<int>() ?? 0;
                return true;
            case "exeSec":
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = Loc.T("Oyunun .exe dosyasını seç (Unreal oyunlarında genelde Binaries\\Win64 içinde)"),
                    Filter = Loc.T("Oyun (*.exe)|*.exe"),
                };
                if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                {
                    return null;
                }

                var folder = Path.GetDirectoryName(dialog.FileName)!;
                if ((folder + "\\").StartsWith(bridge.SharedFolder + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    throw new OptiScalerException(Loc.T("Bu, ortak klasörün içinde; oyunun .exe dosyasını seç."));
                }

                return new JsonObject { ["klasor"] = folder, ["ad"] = bridge.NameOf(folder) };
            }

            case "paketSec":
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("OptiScaler paketinin klasörünü seç (kur.ps1 ve dxgi.dll'in olduğu)") };
                if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                {
                    return null;
                }

                if (OptiScalerPackage.Problem(dialog.FolderName) is { } problem)
                {
                    throw new OptiScalerException(problem);
                }

                OptiScalerPackage.Record(bridge.SharedFolder, dialog.FolderName);
                return true;
            }

            default: // "kur"
            {
                var package = OptiScalerPackage.Recorded(bridge.SharedFolder) ?? throw new OptiScalerException(Loc.T("Önce paketi seç."));
                var target = OptiScalerBridge.Arg(v, "klasor");
                var process = OptiScalerPackage.Install(package, target, bridge.SharedFolder);
                process.EnableRaisingEvents = true;
                process.Exited += (_, _) => Dispatcher.BeginInvoke(() => OnInstallFinished(web, process, bridge.SharedFolder, target));
                return true;
            }
        }
    }

    private void OnInstallFinished(WebView2 web, Process process, string sharedFolder, string gameFolder)
    {
        using (process)
        {
            try
            {
                OptiScalerPackagesViewModel.ListInstalledGame(sharedFolder, gameFolder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // liste yazılamadı: oyun ilk açılışında kendini ekler
            }

            Post(web, new JsonObject { ["olay"] = "kurulumBitti", ["kod"] = process.ExitCode });
        }
    }
}

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.App.Services;
using Lancir.Core.Services;

namespace Lancir.App.ViewModels;

/// <summary>
/// Ayarlar'daki "Güncelleme" bölümü: GitHub'daki son sürümü denetler, paketi indirir ve
/// uygulama kapandıktan sonra dosyaları değiştirip Lancir'i yeniden başlatan bir betik çalıştırır.
/// </summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly UpdateService _updates;
    private readonly SettingsService _settings;
    private readonly DebugLogService _log;
    private UpdateInfo? _latest;
    private bool _loading;

    public UpdateViewModel(UpdateService updates, SettingsService settings, DebugLogService log)
    {
        _updates = updates;
        _settings = settings;
        _log = log;
        _loading = true;
        CheckOnStart = settings.Load().CheckUpdatesOnStart;
        _loading = false;
        Status = Loc.T("Güncelleme henüz denetlenmedi.");
    }

    public string CurrentVersionText => UpdateService.CurrentVersion.ToString();

    [ObservableProperty]
    private bool _checkOnStart;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(InstallCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private string _releaseNotes = "";

    [ObservableProperty]
    private double _progress;

    partial void OnCheckOnStartChanged(bool value)
    {
        if (_loading)
            return;
        var s = _settings.Load();
        s.CheckUpdatesOnStart = value;
        _settings.Save(s);
    }

    /// <summary>Açılışta (ayar açıksa) sessizce denetler; yeni sürüm varsa kullanıcıya sorar.</summary>
    public async Task CheckOnStartupAsync()
    {
        if (!CheckOnStart)
            return;
        await Task.Delay(TimeSpan.FromSeconds(5)); // açılışı yavaşlatmasın
        await CheckAsync();
        if (IsUpdateAvailable && _latest is not null)
        {
            var install = Views.MessageDialogWindow.Confirm(Loc.T("Güncelleme"),
                Loc.F("Lancir'in yeni bir sürümü var: {0} (kullandığınız: {1}).\n\nŞimdi indirip kurmak ister misiniz?",
                    _latest.Version, CurrentVersionText),
                Loc.T("İndir ve kur"), Views.DialogKind.Info, Loc.T("Daha sonra"));
            if (install)
                await InstallAsync();
        }
    }

    private bool CanCheck() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        IsBusy = true;
        Status = Loc.T("Güncellemeler denetleniyor…");
        try
        {
            _latest = await _updates.GetLatestAsync();
            if (_latest is null)
            {
                IsUpdateAvailable = false;
                ReleaseNotes = "";
                Status = Loc.T("GitHub'da yayınlanmış bir sürüm bulunamadı.");
                return;
            }

            IsUpdateAvailable = UpdateService.IsNewer(_latest.Version, UpdateService.CurrentVersion);
            ReleaseNotes = IsUpdateAvailable ? _latest.Notes : "";
            Status = IsUpdateAvailable
                ? Loc.F("Yeni sürüm var: {0}", _latest.Version)
                : Loc.F("Lancir güncel ({0}).", CurrentVersionText);
            _log.Log($"Güncelleme denetimi: son sürüm {_latest.Version}, kullanılan {CurrentVersionText}");
        }
        catch (Exception ex)
        {
            IsUpdateAvailable = false;
            Status = Loc.F("Güncelleme denetlenemedi: {0}", ex.Message);
            _log.Log($"Güncelleme denetimi başarısız: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanInstall() => !IsBusy && IsUpdateAvailable;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (_latest is null)
            return;
        if (_latest.DownloadUrl is null)
        {
            OpenReleasePage();
            return;
        }

        IsBusy = true;
        Progress = 0;
        try
        {
            var work = Path.Combine(Path.GetTempPath(), "Lancir-Update", _latest.Version.ToString());
            if (Directory.Exists(work))
                Directory.Delete(work, recursive: true);
            var zip = Path.Combine(work, "paket.zip");
            var extracted = Path.Combine(work, "dosyalar");

            Status = Loc.T("Güncelleme indiriliyor…");
            await _updates.DownloadAsync(_latest, zip, new Progress<double>(p => Progress = p * 100));

            Status = Loc.T("Paket açılıyor…");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, extracted));

            // Zip, dosyaları tek bir klasörün içinde de taşıyabilir.
            var source = extracted;
            if (!File.Exists(Path.Combine(source, "Lancir.App.exe"))
                && Directory.GetDirectories(source) is [var only] && Directory.GetFiles(source).Length == 0)
                source = only;
            if (!File.Exists(Path.Combine(source, "Lancir.App.exe")))
                throw new InvalidOperationException(Loc.T("Pakette Lancir.App.exe bulunamadı."));

            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("ProcessPath yok.");
            var appDir = AppContext.BaseDirectory.TrimEnd('\\');
            var script = Path.Combine(work, "guncelle.cmd");
            await File.WriteAllTextAsync(script,
                $"""
                @echo off
                :bekle
                tasklist /FI "PID eq {Environment.ProcessId}" | find "{Environment.ProcessId}" >nul && (timeout /t 1 /nobreak >nul & goto bekle)
                robocopy "{source}" "{appDir}" /E /R:5 /W:1 /NFL /NDL /NJH /NJS >nul
                start "" "{exe}"
                """);

            _log.Log($"Güncelleme {_latest.Version} kuruluyor; uygulama yeniden başlatılacak.");
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });

            if (WindowBehavior.Current is { } behavior)
                behavior.Exit();
            else
                Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Status = Loc.F("Güncelleme kurulamadı: {0}", ex.Message);
            _log.Log($"Güncelleme kurulamadı: {ex}");
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        var url = _latest?.PageUrl ?? $"https://github.com/{UpdateService.Repository}/releases";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}

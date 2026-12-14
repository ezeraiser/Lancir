using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lancir.Core.Services;

/// <summary>GitHub'daki bir sürüm (release) bilgisi.</summary>
public sealed record UpdateInfo(Version Version, string Tag, string Name, string Notes, string PageUrl, string? DownloadUrl, long DownloadSize);

/// <summary>
/// Lancir'in GitHub deposundaki en son sürümü (releases/latest) denetler ve zip paketini indirir.
/// Sürüm etiketi "v1.2.5.13" ya da "1.2.5.13" biçiminde olmalı; paket "*win-x64*.zip" adlı varlıktır.
/// </summary>
public sealed class UpdateService
{
    public const string Repository = "ezeraiser/Lancir";
    private const string LatestUrl = $"https://api.github.com/repos/{Repository}/releases/latest";

    private readonly HttpClient _http;

    public UpdateService(HttpClient http)
    {
        _http = http;
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Lancir", "1.0"));
        if (_http.DefaultRequestHeaders.Accept.Count == 0)
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    /// <summary>Çalışan uygulamanın sürümü (giriş derlemesinin sürümü).</summary>
    public static Version CurrentVersion =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    /// <summary>En son sürümü getirir; sürüm yoksa (404) null döner.</summary>
    public async Task<UpdateInfo?> GetLatestAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(LatestUrl, ct).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return Parse(json);
    }

    /// <summary>GitHub release JSON'unu çözer; etiket bir sürüm değilse null döner.</summary>
    public static UpdateInfo? Parse(string json)
    {
        var release = JsonSerializer.Deserialize<ReleaseDto>(json);
        if (release is null || release.Draft || release.Prerelease || !TryParseVersion(release.TagName, out var version))
            return null;

        var asset = release.Assets?.FirstOrDefault(a =>
                        a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                        && a.Name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                    ?? release.Assets?.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

        return new UpdateInfo(version, release.TagName ?? "", release.Name ?? release.TagName ?? "", release.Body ?? "",
            release.HtmlUrl ?? $"https://github.com/{Repository}/releases", asset?.DownloadUrl, asset?.Size ?? 0);
    }

    /// <summary>"v1.2.3", "1.2.3.4", "Lancir-1.2.3" gibi etiketlerden sürümü çıkarır.</summary>
    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(tag))
            return false;
        var start = tag.IndexOfAny("0123456789".ToCharArray());
        if (start < 0)
            return false;
        var end = start;
        while (end < tag.Length && (char.IsDigit(tag[end]) || tag[end] == '.'))
            end++;
        if (!Version.TryParse(tag[start..end].TrimEnd('.'), out var parsed))
            return false;
        version = Normalize(parsed);
        return true;
    }

    /// <summary>Eksik bileşenleri 0 sayarak <paramref name="latest"/> daha yeniyse true döner.</summary>
    public static bool IsNewer(Version latest, Version current) => Normalize(latest) > Normalize(current);

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>Paketi <paramref name="targetFile"/> dosyasına indirir; ilerleme 0..1 arasında bildirilir.</summary>
    public async Task DownloadAsync(UpdateInfo info, string targetFile, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (info.DownloadUrl is null)
            throw new InvalidOperationException("Bu sürümde indirilebilir paket yok.");

        using var response = await _http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? info.DownloadSize;

        Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = File.Create(targetFile);
        var buffer = new byte[81920];
        long read = 0;
        int n;
        while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            read += n;
            if (total > 0)
                progress?.Report((double)read / total);
        }
    }

    private sealed class ReleaseDto
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("assets")] public List<AssetDto>? Assets { get; set; }
    }

    private sealed class AssetDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("browser_download_url")] public string? DownloadUrl { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
    }
}

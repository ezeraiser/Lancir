using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Lancir.Core.OptiScaler.OptiScalerException;

namespace Lancir.Core.OptiScaler;

/// <summary>GitHub'da yayınlanmış bir OptiScaler paketi.</summary>
/// <param name="AssetUrl">Zip'in API adresi: özel depoda yalnızca bu adres erişim anahtarını kabul eder.</param>
/// <param name="Sha256">GitHub'ın bildirdiği özet (küçük harf, onaltılık); eski yayınlarda null.</param>
public sealed record OptiScalerRelease(string Tag, string Notes, DateTimeOffset Published, string AssetUrl, long Size, string? Sha256)
{
    /// <summary>Paketin ortak klasördeki klasör adı.</summary>
    public string FolderName { get; } = string.Concat(Tag.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
}

/// <summary>
/// OptiScaler paketinin GitHub'daki son yayınını denetler ve ortak klasördeki <c>Paketler\&lt;yayın&gt;</c> klasörüne indirir.
/// Eski paketler silinmez; kurulumu paketin kendi kur.ps1'i yapar (<see cref="OptiScalerPackage.Install"/>).
/// Depo özel olduğundan erişim anahtarı gerekir; depo herkese açılırsa anahtarsız da çalışır.
/// </summary>
public sealed class OptiScalerPackageService(HttpClient http)
{
    public const string Repository = "ezeraiser/OptiScaler-F5-DLSSNR-Multipass";
    public const string PackagesFolder = "Paketler";
    private const string Api = "https://api.github.com/";

    /// <summary>Son yayın; yayında zip yoksa null.</summary>
    public async Task<OptiScalerRelease?> GetLatestAsync(string? token, CancellationToken ct = default)
    {
        using var response = await SendAsync($"{Api}repos/{Repository}/releases/latest", "application/vnd.github+json", token, ct).ConfigureAwait(false);
        return Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    public static OptiScalerRelease? Parse(string json)
    {
        var release = JsonSerializer.Deserialize<ReleaseDto>(json);
        var asset = release?.Assets?.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (release is not { TagName.Length: > 0, Draft: false } || asset is null)
        {
            return null;
        }

        const string sha = "sha256:";
        var digest = asset.Digest?.StartsWith(sha, StringComparison.OrdinalIgnoreCase) == true ? asset.Digest[sha.Length..].ToLowerInvariant() : null;
        var result = new OptiScalerRelease(release.TagName, release.Body ?? "", release.PublishedAt, asset.Url, asset.Size, digest);
        return result.FolderName.Length == 0 ? null : result;
    }

    /// <summary>
    /// Yayın, kayıtlı paketten yeni mi? Adı aynıysa odur; dll'i yayından sonra derlenmiş paket (kendi derlemen) daha yenidir.
    /// </summary>
    public static bool IsNewer(OptiScalerRelease release, string? currentPackage) =>
        currentPackage is null
        || (!Path.GetFileName(currentPackage.TrimEnd('\\')).Equals(release.FolderName, StringComparison.OrdinalIgnoreCase)
            && File.GetLastWriteTimeUtc(Path.Combine(currentPackage, "dxgi.dll")) < release.Published.UtcDateTime);

    /// <summary>Daha önce indirilmiş ve hâlâ kullanılabilir paketler, yeniden eskiye.</summary>
    public static List<string> Downloaded(string sharedFolder)
    {
        var root = Path.Combine(sharedFolder, PackagesFolder);
        return !Directory.Exists(root)
            ? []
            : Directory.GetDirectories(root).Where(d => !d.EndsWith(PartExtension, StringComparison.Ordinal) && OptiScalerPackage.Problem(d) is null)
                .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "dxgi.dll"))).ToList();
    }

    private const string PartExtension = ".indiriliyor";

    /// <summary>
    /// Paketi indirir, özetini doğrular, açar ve klasörünü döner. Yarım kalan indirme kullanılabilir bir paket gibi görünmez:
    /// klasör son adını ancak her şey tamamsa alır.
    /// </summary>
    public async Task<string> DownloadAsync(OptiScalerRelease release, string sharedFolder, string? token, IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var root = Directory.CreateDirectory(Path.Combine(sharedFolder, PackagesFolder)).FullName;
        var target = Path.Combine(root, release.FolderName);
        if (Directory.Exists(target))
        {
            if (OptiScalerPackage.Problem(target) is not { } problem)
            {
                return target;
            }

            throw new OptiScalerException(L("Bu adla bozuk bir paket klasörü var, silip yeniden dene: ", "A broken package folder has this name; delete it and try again: ") + problem);
        }

        var zip = target + ".zip" + PartExtension;
        var part = target + PartExtension;
        try
        {
            await DownloadFileAsync(release, zip, token, progress, ct).ConfigureAwait(false);
            DeleteFolder(part);
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, part), ct).ConfigureAwait(false);

            // zip'te paket tek bir klasörün içinde durur
            var source = !File.Exists(Path.Combine(part, "kur.ps1")) && Directory.GetDirectories(part) is [var only] ? only : part;
            if (OptiScalerPackage.Problem(source) is { } problem)
            {
                throw new OptiScalerException(problem);
            }

            Directory.Move(source, target);
            return target;
        }
        catch (InvalidDataException e)
        {
            throw new OptiScalerException(L("Paket açılamadı: ", "The package could not be opened: ") + e.Message);
        }
        finally
        {
            File.Delete(zip);
            DeleteFolder(part);
        }
    }

    private async Task DownloadFileAsync(OptiScalerRelease release, string file, string? token, IProgress<double>? progress, CancellationToken ct)
    {
        // depo adresi GitHub'ınki değilse anahtar oraya gönderilmez
        if (!release.AssetUrl.StartsWith(Api, StringComparison.Ordinal))
        {
            throw new OptiScalerException(L("Beklenmeyen indirme adresi: ", "Unexpected download address: ") + release.AssetUrl);
        }

        using var response = await SendAsync(release.AssetUrl, "application/octet-stream", token, ct).ConfigureAwait(false);
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long read = 0;
        await using (var target = File.Create(file))
        {
            var buffer = new byte[81920];
            int n;
            while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                hash.AppendData(buffer, 0, n);
                read += n;
                if (release.Size > 0)
                {
                    progress?.Report(Math.Min(1, (double)read / release.Size));
                }
            }
        }

        if (read != release.Size || (release.Sha256 is not null && Convert.ToHexStringLower(hash.GetHashAndReset()) != release.Sha256))
        {
            throw new OptiScalerException(L("İndirilen paket GitHub'dakiyle aynı değil; yeniden dene.", "The downloaded package does not match the one on GitHub; try again."));
        }
    }

    // Yönlendirmede (GitHub indirmeyi başka bir sunucuya aktarır) HttpClient, Authorization başlığını kendisi kaldırır.
    private async Task<HttpResponseMessage> SendAsync(string url, string accept, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Lancir", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        if (!string.IsNullOrWhiteSpace(token))
        {
            try
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            }
            catch (FormatException)
            {
                throw new OptiScalerException(InvalidToken);
            }
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new OptiScalerException(L("GitHub'a ulaşılamadı: ", "GitHub could not be reached: ") + e.Message);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw new OptiScalerException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => InvalidToken,
                HttpStatusCode.NotFound when string.IsNullOrWhiteSpace(token) =>
                    L("Paket deposu özel: denetlemek için erişim anahtarı gerekli.", "The package repository is private: checking it needs an access key."),
                HttpStatusCode.NotFound =>
                    L("Bu anahtar paket deposunu göremiyor ya da depoda yayın yok.", "This key cannot see the package repository, or it has no release."),
                HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests =>
                    L("GitHub isteği reddetti: istek sınırı dolmuş ya da anahtarın izni yetersiz olabilir.",
                        "GitHub refused the request: the rate limit may be used up, or the key may lack permission."),
                _ => L("GitHub yanıtı: ", "GitHub answered: ") + (int)response.StatusCode,
            });
        }
    }

    private static string InvalidToken => L("GitHub erişim anahtarı geçersiz ya da süresi dolmuş.", "The GitHub access key is not valid or has expired.");

    private static void DeleteFolder(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class ReleaseDto
    {
        [JsonPropertyName("tag_name")] public string TagName { get; set; } = "";
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("published_at")] public DateTimeOffset PublishedAt { get; set; }
        [JsonPropertyName("assets")] public List<AssetDto>? Assets { get; set; }
    }

    private sealed class AssetDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("url")] public string Url { get; set; } = "";
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
    }
}

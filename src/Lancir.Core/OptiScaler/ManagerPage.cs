using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace Lancir.Core.OptiScaler;

/// <summary>
/// "OptiScaler Yonetici.exe" içindeki sayfa (html, js, css). Exe tek dosyalık bir .NET paketidir; içindeki derlemenin gömülü
/// kaynakları yalnızca okunur, exe'nin hiçbir kodu çalıştırılmaz. Böylece sayfanın tek kaynağı OptiScaler deposu kalır:
/// Yönetici güncellenince Lancir de yeni sayfayı gösterir.
/// </summary>
public sealed class ManagerPage
{
    public const string ExeName = "OptiScaler Yonetici.exe";
    private const string AssemblyFile = "OptiScaler Yonetici.dll";
    private const string MainScript = "yonetici.js";
    private const long MaxExeSize = 256L * 1024 * 1024;

    // .NET tek dosya paketinin imzası (hostfxr bundle_marker); hemen önündeki 8 bayt paket başlığının yeridir
    private static readonly byte[] BundleSignature = Convert.FromHexString("8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE");

    private ManagerPage(string html, IReadOnlyList<KeyValuePair<string, string>> scripts, string style)
    {
        Html = html;
        Scripts = scripts;
        Style = style;
    }

    public string Html { get; }

    /// <summary>
    /// Exe'deki bütün betikler (adı, metni), yüklenecekleri sırayla: "yonetici.js" ötekilerin işlevlerini kullandığı için sondadır.
    /// Adları burada sayılmaz; Yönetici yeni bir betik eklerse o da yüklenir.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Scripts { get; }

    public string Style { get; }

    public static ManagerPage Load(string exePath)
    {
        try
        {
            if (new FileInfo(exePath).Length > MaxExeSize)
            {
                throw new InvalidDataException("exe");
            }

            using var pe = new PEReader(new MemoryStream(ReadBundledFile(File.ReadAllBytes(exePath), AssemblyFile)));
            var scripts = ResourceNames(pe).Where(n => n.EndsWith(".js", StringComparison.Ordinal) && n != MainScript)
                .Order(StringComparer.Ordinal).Append(MainScript).Select(n => KeyValuePair.Create(n, Resource(pe, n)));
            return new ManagerPage(Resource(pe, "ayarlar.html"), [.. scripts], Resource(pe, "yonetici.css"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or BadImageFormatException
                                      or ArgumentException or OverflowException)
        {
            throw new OptiScalerException(OptiScalerException.L(
                "OptiScaler Yönetici'nin sayfası okunamadı: ", "The page of OptiScaler Manager could not be read: ") + exePath + "\n" + e.Message);
        }
    }

    private static byte[] ReadBundledFile(byte[] exe, string name)
    {
        var marker = exe.AsSpan().IndexOf(BundleSignature);
        if (marker < 8)
        {
            throw new InvalidDataException("bundle");
        }

        using var reader = new BinaryReader(new MemoryStream(exe), Encoding.UTF8);
        reader.BaseStream.Position = BitConverter.ToInt64(exe, marker - 8);
        var major = reader.ReadUInt32();
        reader.ReadUInt32();
        var count = reader.ReadInt32();
        reader.ReadString(); // paket kimliği
        if (major < 6)
        {
            throw new InvalidDataException("bundle " + major);
        }

        reader.BaseStream.Position += 5 * sizeof(long); // deps.json ve runtimeconfig.json yerleri, bayraklar
        for (var i = 0; i < count; i++)
        {
            var offset = reader.ReadInt64();
            var size = reader.ReadInt64();
            var compressed = reader.ReadInt64();
            reader.ReadByte();
            if (reader.ReadString() != name)
            {
                continue;
            }

            if (compressed == 0)
            {
                return exe.AsSpan(checked((int)offset), checked((int)size)).ToArray();
            }

            using var deflate = new System.IO.Compression.DeflateStream(
                new MemoryStream(exe, checked((int)offset), checked((int)compressed)), System.IO.Compression.CompressionMode.Decompress);
            var data = new byte[checked((int)size)];
            deflate.ReadExactly(data);
            return data;
        }

        throw new InvalidDataException(name);
    }

    private static List<string> ResourceNames(PEReader pe)
    {
        var metadata = pe.GetMetadataReader();
        return [.. metadata.ManifestResources.Select(h => metadata.GetString(metadata.GetManifestResource(h).Name))];
    }

    private static string Resource(PEReader pe, string name)
    {
        var metadata = pe.GetMetadataReader();
        foreach (var handle in metadata.ManifestResources)
        {
            var resource = metadata.GetManifestResource(handle);
            if (!resource.Implementation.IsNil || metadata.GetString(resource.Name) != name)
            {
                continue;
            }

            var section = pe.GetSectionData(pe.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress);
            var reader = section.GetReader(checked((int)resource.Offset), section.Length - checked((int)resource.Offset));
            using var text = new StreamReader(new MemoryStream(reader.ReadBytes(reader.ReadInt32())), Encoding.UTF8);
            return text.ReadToEnd();
        }

        throw new InvalidDataException(name);
    }
}

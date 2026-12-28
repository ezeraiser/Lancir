using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Lancir.Core.OptiScaler;

/// <summary>Bir ekran kartı: adı, PCI üretici ve aygıt numarası.</summary>
public sealed record GraphicsCard(string Name, int Vendor, int Device);

/// <summary>
/// Yönetici sayfasının, bu bilgisayarda çalışmayacak kare üretme seçeneklerini kapatmak için sorduğu bilgiler
/// (OptiScaler deposunda yonetici/Sistem.cs ile aynı kurallar).
/// </summary>
public static class OptiScalerSystem
{
    private const long LogLimit = 64L * 1024 * 1024;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice info, uint flags);

    /// <summary>Windows'un tanıdığı ekran kartları (monitör başına değil, kart başına bir tane).</summary>
    public static List<GraphicsCard> Cards()
    {
        var cards = new List<GraphicsCard>();
        for (uint i = 0; ; i++)
        {
            var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevicesW(null, i, ref device, 0))
            {
                return cards;
            }

            if (ParseCard(device.Text, device.Id) is { } card && !cards.Contains(card))
            {
                cards.Add(card);
            }
        }
    }

    /// <summary>"PCI\VEN_10DE&amp;DEV_2482&amp;…" biçimindeki kimlikten; PCI'da olmayan aygıtlar (uzak masaüstü, sanal ekran) null.</summary>
    public static GraphicsCard? ParseCard(string name, string id) =>
        Regex.Match(id, "VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase) is { Success: true } m
            ? new GraphicsCard(name, int.Parse(m.Groups[1].Value, NumberStyles.HexNumber), int.Parse(m.Groups[2].Value, NumberStyles.HexNumber))
            : null;

    /// <summary>
    /// Oyunun son OptiScaler.log'undaki API: "dx12", "dx11" ya da günlük söylemiyorsa null. İkisi de geçiyorsa dx12
    /// (kare üretmeli Direct3D 11 oyunu), oyun içi menüdeki gibi.
    /// </summary>
    public static string? Api(string log)
    {
        if (!File.Exists(log))
        {
            return null;
        }

        using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string? found = null;
        while (stream.Position < LogLimit && reader.ReadLine() is { } line)
        {
            if (line.Contains("D3D12CommandQueue captured", StringComparison.Ordinal))
            {
                return "dx12";
            }

            if (line.Contains("D3D11Device captured", StringComparison.Ordinal))
            {
                found = "dx11";
            }
        }

        return found;
    }
}

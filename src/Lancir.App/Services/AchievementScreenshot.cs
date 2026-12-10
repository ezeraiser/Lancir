using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Lancir.App.Services;

/// <summary>
/// Başarım açıldığında, öndeki pencerenin (oyunun) bulunduğu monitörün ekran görüntüsünü Resimler\Lancir\&lt;oyun&gt;\ altına kaydeder.
/// Ekran kopyalanarak alınır; gerçek (exclusive) tam ekranda oyun görüntüsü siyah gelebilir, pencereli/kenarlıksız modda çalışır.
/// </summary>
public static class AchievementScreenshot
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>Dosya adında geçemeyen karakterleri atar; boşsa "Oyun".</summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimEnd('.');
        return clean.Length == 0 ? "Oyun" : clean.Length > 80 ? clean[..80] : clean;
    }

    /// <summary>UI iş parçacığında, bildirim gösterilmeden önce çağrılır. Başarısız olursa sessizce null döner.</summary>
    public static string? Capture(string game, string achievement)
    {
        try
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(MonitorFromWindow(GetForegroundWindow(), 1), ref info))
            {
                return null;
            }

            var r = info.Monitor;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0)
            {
                return null;
            }

            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Lancir",
                SafeName(string.IsNullOrWhiteSpace(game) ? "Oyun" : game));
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"{SafeName(achievement)} - {DateTime.Now:yyyyMMdd-HHmmss}.png");

            using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
            }

            bitmap.Save(file, ImageFormat.Png);
            return file;
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

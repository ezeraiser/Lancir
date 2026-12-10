namespace Lancir.Core.Models;

/// <summary>
/// Tek bir oyun için anlık sistem performans fotoğrafı (CPU, RAM, GPU, FPS).
/// PlaytimeTracker tarafından oyun çalışırken periyodik olarak kaydedilir.
/// </summary>
public sealed class GamePerformanceSnapshot
{
    public int Id { get; set; }

    public int GameId { get; set; }

    public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>%0-100 arası işlemci kullanımı (hedef oyun süreci için).</summary>
    public double CpuPercent { get; set; }

    /// <summary>İşlemci sıcaklığı (Celsius), bildirim sağlayamazsa null.</summary>
    public double? CpuTemperatureCelsius { get; set; }

    /// <summary>Hedef oyun sürecinin çalışma kümesi bellek kullanımı (byte).</summary>
    public long RamBytes { get; set; }

    /// <summary>GPU yüzdelik kullanımı, bildirim sağlayamazsa null.</summary>
    public double? GpuPercent { get; set; }

    /// <summary>GPU sıcaklığı (Celsius), bildirim sağlayamazsa null.</summary>
    public double? GpuTemperatureCelsius { get; set; }

    /// <summary>Saniyedeki kare sayısı (FPS), henüz doğrudan ölçülemediğinde null.</summary>
    public double? FramesPerSecond { get; set; }
}

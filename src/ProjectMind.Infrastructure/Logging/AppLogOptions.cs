using Microsoft.Extensions.Logging;

namespace ProjectMind.Infrastructure.Logging;

/// <summary>appsettings "AppLog" bölümü: veritabanına yazılan log kayıtları (D37).</summary>
public sealed class AppLogOptions
{
    public const string Section = "AppLog";

    /// <summary>Kapalıysa hiçbir kayıt yazılmaz (testlerdeki paylaşılan bellek içi veritabanı için).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Bu kadar günden eski kayıtlar uygulama açılışında silinir.</summary>
    public int RetentionDays { get; set; } = 30;

    /// <summary>Ham cevap / istisna metninin saklanan en fazla karakter sayısı (fazlası kesilir).</summary>
    public int MaxDetailLength { get; set; } = 50_000;

    /// <summary>Yazılmayı bekleyen en fazla kayıt; dolarsa en eskisi düşer (uygulama yavaşlamasın).</summary>
    public int QueueCapacity { get; set; } = 1000;

    /// <summary>Veritabanına tek seferde yazılan en fazla kayıt.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>Uygulamanın kendi (ProjectMind.*) logları için en düşük seviye.</summary>
    public LogLevel MinLevel { get; set; } = LogLevel.Warning;

    /// <summary>Diğer kaynakların (ASP.NET Core, EF Core …) logları için en düşük seviye.</summary>
    public LogLevel FrameworkMinLevel { get; set; } = LogLevel.Error;
}

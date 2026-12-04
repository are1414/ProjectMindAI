using ProjectMind.Domain.Enums;

namespace ProjectMind.Domain.Entities;

/// <summary>
/// Log kaydı (D37): AI sağlayıcısına yapılan her HTTP isteği — durum kodu, süre ve gelen ham cevap (ya da hata) — ve
/// uygulamanın uyarı/hata logları. "AI neden cevap vermedi?" sorusu uygulama içinden (Log kayıtları sayfası) görülsün diye.
/// İstek gövdesi (proje bağlamı) ve API anahtarı saklanmaz. <see cref="Entity"/>'den türemez: zaman, olayın kendi zamanıdır
/// (kayıt arka planda toplu yazılır), güncellenmez. Eski kayıtlar saklama süresi sonunda silinir.
/// </summary>
public class AppLog
{
    public const int SourceMaxLength = 256;
    public const int MessageMaxLength = 4000;
    public const int ProviderMaxLength = 32;
    public const int ModelMaxLength = 128;

    public long Id { get; set; }

    /// <summary>Olayın zamanı (UTC).</summary>
    public DateTime OccurredAt { get; set; }

    public AppLogKind Kind { get; set; }
    public AppLogLevel Level { get; set; }

    /// <summary>Log kategorisi (uygulama logu) ya da istek yolu (AI isteği; ör. "POST /v1/chat/completions").</summary>
    public required string Source { get; set; }

    /// <summary>Tek satırlık özet (ör. "429 Too Many Requests · 1,2 sn").</summary>
    public required string Message { get; set; }

    /// <summary>Ham cevap gövdesi ya da istisna metni; uzunsa kesilir.</summary>
    public string? Detail { get; set; }

    /// <summary>AI isteğinde sağlayıcı (Gemini / Claude / Groq).</summary>
    public string? Provider { get; set; }

    public string? Model { get; set; }

    /// <summary>AI isteğinde HTTP durum kodu; cevap gelmediyse (bağlantı / zaman aşımı) null.</summary>
    public int? HttpStatus { get; set; }

    public long? DurationMs { get; set; }
}

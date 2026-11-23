using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ProjectMind.Application.Ai;
using ProjectMind.Domain.Entities;
using ProjectMind.Domain.Enums;

namespace ProjectMind.Infrastructure.Logging;

/// <summary>
/// AI sağlayıcılarının HttpClient hattına eklenen kaydedici (D37): her istek için yol, model, HTTP durumu, süre ve gelen
/// ham cevabı (ya da bağlantı / zaman aşımı hatasını) <see cref="AppLogQueue"/>'ya yazar. İstek gövdesi (proje bağlamı)
/// ve başlıklar (API anahtarı) saklanmaz; adresin sorgu kısmı yazılmaz. Cevap belleğe alınır, sağlayıcı aynen okur.
/// </summary>
public sealed partial class AiHttpLogHandler(AppLogQueue queue, TimeProvider time) : DelegatingHandler
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!queue.Enabled)
            return await base.SendAsync(request, cancellationToken);

        var provider = ProviderOf(request.RequestUri);
        var model = ModelFromPath(request.RequestUri) ?? await ModelFromBodyAsync(request.Content, cancellationToken);
        var source = $"{request.Method} {request.RequestUri?.AbsolutePath}";
        var occurredAt = time.GetUtcNow().UtcDateTime;
        var started = Stopwatch.GetTimestamp();

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            var reason = ex switch
            {
                OperationCanceledException when cancellationToken.IsCancellationRequested => "İstek iptal edildi (kullanıcı ya da zaman aşımı)",
                OperationCanceledException => "Zaman aşımı — cevap gelmedi",
                HttpRequestException => $"Bağlantı hatası: {ex.Message}",
                _ => $"İstek başarısız: {ex.Message}"
            };
            queue.Write(new AppLog
            {
                OccurredAt = occurredAt, Kind = AppLogKind.AiRequest, Level = AppLogLevel.Error, Source = source,
                Provider = provider, Model = model, DurationMs = (long)elapsed.TotalMilliseconds,
                Message = $"{reason} · {FormatDuration(elapsed)}", Detail = ex.ToString()
            });
            throw;
        }

        var duration = Stopwatch.GetElapsedTime(started);
        string body;
        try
        {
            await response.Content.LoadIntoBufferAsync();   // sağlayıcı da okuyabilsin
            body = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            body = $"(cevap gövdesi okunamadı: {ex.Message})";
        }

        var status = (int)response.StatusCode;
        var summary = AiResponseInspector.Inspect(provider, status, body);
        queue.Write(new AppLog
        {
            OccurredAt = occurredAt,
            Kind = AppLogKind.AiRequest,
            Level = !response.IsSuccessStatusCode ? AppLogLevel.Error : summary.Suspicious ? AppLogLevel.Warning : AppLogLevel.Information,
            Source = source,
            Provider = provider,
            Model = model ?? summary.Model,
            HttpStatus = status,
            DurationMs = (long)duration.TotalMilliseconds,
            Message = $"{status} {response.ReasonPhrase} · {FormatDuration(duration)} · {summary.Summary}",
            Detail = body
        });
        return response;
    }

    /// <summary>Sağlayıcı adı, isteğin sunucusundan.</summary>
    public static string? ProviderOf(Uri? uri) => uri?.Host.ToLowerInvariant() switch
    {
        null => null,
        "generativelanguage.googleapis.com" => AiOptions.GeminiProvider,
        "api.anthropic.com" => AiOptions.ClaudeProvider,
        "api.x.ai" => AiOptions.GrokProvider,
        "api.groq.com" => AiOptions.GroqProvider,
        var host => host
    };

    /// <summary>Gemini adresindeki model ("…/models/gemini-3.5-flash:generateContent").</summary>
    public static string? ModelFromPath(Uri? uri) =>
        uri is not null && GeminiModelPath().Match(uri.AbsolutePath) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>JSON istek gövdesindeki "model" alanı (Claude, Grok). Gövde belleğe alınır; saklanmaz.</summary>
    private static async Task<string?> ModelFromBodyAsync(HttpContent? content, CancellationToken ct)
    {
        if (content is null)
            return null;
        try
        {
            await content.LoadIntoBufferAsync();
            using var doc = JsonDocument.Parse(await content.ReadAsStringAsync(ct));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String
                ? model.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string FormatDuration(TimeSpan elapsed) => elapsed.TotalSeconds >= 1
        ? $"{elapsed.TotalSeconds.ToString("0.0", Turkish)} sn"
        : $"{(int)elapsed.TotalMilliseconds} ms";

    [GeneratedRegex(@"/models/([^/:]+):")]
    private static partial Regex GeminiModelPath();
}

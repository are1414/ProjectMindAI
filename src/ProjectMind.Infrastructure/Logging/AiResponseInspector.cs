using System.Text.Json;
using System.Text.Json.Nodes;
using ProjectMind.Application.Ai;

namespace ProjectMind.Infrastructure.Logging;

/// <summary>Ham AI cevabının tek satırlık özeti ve "cevap neden gelmedi?" işareti.</summary>
/// <param name="Summary">Ör. "bitiş: MAX_TOKENS · metin yok" ya da "Hata: Resource has been exhausted".</param>
/// <param name="Suspicious">Başarılı (2xx) cevapta kullanılabilir içerik yok ya da bitiş nedeni normal değil.</param>
/// <param name="Model">Cevapta yazan model (varsa).</param>
public sealed record AiResponseSummary(string Summary, bool Suspicious, string? Model = null);

/// <summary>
/// Sağlayıcıya göre ham cevabı okur (D37): Gemini <c>candidates[0].finishReason</c> / <c>promptFeedback.blockReason</c>,
/// Claude <c>stop_reason</c>, OpenAI uyumlu (Grok, Groq) <c>choices[0].finish_reason</c>; hata gövdesinden mesajı çıkarır. Yalnız teşhis içindir,
/// cevap işlemeyi etkilemez.
/// </summary>
public static class AiResponseInspector
{
    private const int MaxSummaryLength = 300;

    public static AiResponseSummary Inspect(string? provider, int status, string body)
    {
        JsonNode? root;
        try
        {
            root = string.IsNullOrWhiteSpace(body) ? null : JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return new AiResponseSummary(string.IsNullOrWhiteSpace(body) ? "boş gövde" : "JSON olmayan cevap", status is >= 200 and < 300);
        }

        if (root is null)
            return new AiResponseSummary("boş gövde", status is >= 200 and < 300);
        if (status is < 200 or >= 300)
            return new AiResponseSummary(Shorten("Hata: " + (ErrorText(root["error"]) ?? root.ToJsonString())), false);

        try
        {
            return AiOptions.Canonical(provider) switch
            {
                AiOptions.GeminiProvider => Gemini(root),
                AiOptions.ClaudeProvider => Claude(root),
                AiOptions.GrokProvider or AiOptions.GroqProvider => OpenAiCompatible(root),
                _ => new AiResponseSummary("cevap alındı", false)
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            return new AiResponseSummary("cevap biçimi beklenenden farklı", true);
        }
    }

    private static AiResponseSummary Gemini(JsonNode root)
    {
        if (root["models"] is JsonArray models)
            return new AiResponseSummary($"model listesi: {models.Count} model", false);

        var candidate = (root["candidates"] as JsonArray)?.FirstOrDefault();
        if (candidate is null)
        {
            var block = Text(root["promptFeedback"]?["blockReason"]);
            return new AiResponseSummary(block is null ? "cevap yok (aday dönmedi)" : $"cevap yok: istek engellendi ({block})", true,
                Text(root["modelVersion"]));
        }

        var finish = Text(candidate["finishReason"]);
        var parts = (candidate["content"]?["parts"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var texts = parts.Count(p => p["text"] is not null && p["thought"]?.GetValue<bool>() != true);
        var calls = parts.Count(p => p["functionCall"] is not null);
        var suspicious = (finish is not null && finish != "STOP") || (texts == 0 && calls == 0);
        return new AiResponseSummary(Describe(finish, texts, calls), suspicious, Text(root["modelVersion"]));
    }

    private static AiResponseSummary Claude(JsonNode root)
    {
        var stop = Text(root["stop_reason"]);
        var blocks = (root["content"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var texts = blocks.Count(b => Text(b["type"]) == "text");
        var calls = blocks.Count(b => Text(b["type"]) == "tool_use");
        var suspicious = stop is "max_tokens" or "refusal" || (texts == 0 && calls == 0);
        return new AiResponseSummary(Describe(stop, texts, calls), suspicious, Text(root["model"]));
    }

    private static AiResponseSummary OpenAiCompatible(JsonNode root)
    {
        if (root["data"] is JsonArray models)
            return new AiResponseSummary($"model listesi: {models.Count} model", false);

        var choice = (root["choices"] as JsonArray)?.FirstOrDefault();
        if (choice is null)
            return new AiResponseSummary("cevap yok (choices boş)", true, Text(root["model"]));

        var finish = Text(choice["finish_reason"]);
        var message = choice["message"];
        var content = message?["content"];
        var texts = content is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? 1
            : content is JsonArray { Count: > 0 } ? 1 : 0;
        var calls = (message?["tool_calls"] as JsonArray)?.Count ?? 0;
        var suspicious = finish is "length" or "content_filter" || (texts == 0 && calls == 0);
        return new AiResponseSummary(Describe(finish, texts, calls), suspicious, Text(root["model"]));
    }

    private static string Describe(string? finish, int texts, int calls)
    {
        var content = (texts, calls) switch
        {
            (0, 0) => "metin ve araç çağrısı yok",
            (_, 0) => "metin",
            (0, _) => $"{calls} araç çağrısı",
            _ => $"metin + {calls} araç çağrısı"
        };
        return $"bitiş: {finish ?? "—"} · {content}";
    }

    /// <summary>Hata gövdesindeki mesaj: düz metin ya da {message, status|type|code}.</summary>
    private static string? ErrorText(JsonNode? error) => error switch
    {
        JsonValue value => Text(value),
        JsonObject obj => string.Join(" · ", new[]
        {
            Text(obj["status"]) ?? Text(obj["type"]) ?? Text(obj["code"]),
            Text(obj["message"])
        }.Where(t => !string.IsNullOrWhiteSpace(t))) is { Length: > 0 } joined ? joined : null,
        _ => null
    };

    private static string? Text(JsonNode? node) => node is JsonValue value
        ? value.TryGetValue<string>(out var s) ? s : value.ToJsonString()
        : null;

    private static string Shorten(string text)
    {
        var line = text.ReplaceLineEndings(" ");
        return line.Length <= MaxSummaryLength ? line : line[..MaxSummaryLength] + "…";
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ProjectMind.Application.Ai;
using ProjectMind.Domain.Enums;

namespace ProjectMind.Infrastructure.Ai;

/// <summary>
/// xAI Grok — OpenAI uyumlu Chat Completions REST API (<c>POST /v1/chat/completions</c>, Bearer anahtar). Durumsuzdur:
/// her istekte tüm mesajlar gönderilir. Model <c>tool_calls</c> döndükçe araçlar executor ile çalıştırılır, sonuç
/// <c>role: "tool"</c> mesajıyla geri gönderilir; model metinle bitirene kadar döner. Yeni paket gerekmez (D35).
/// </summary>
public sealed class GrokChatModel(HttpClient http, AiOptions options, ILogger<GrokChatModel> logger) : IChatModel
{
    public const string BaseUrl = "https://api.x.ai/v1/";
    private const string CompletionsPath = "chat/completions";

    public bool IsConfigured => true;

    public string ProviderKey => $"{AiOptions.GrokProvider}/{options.Grok.Model}";

    public async Task<ChatTurnResult> CompleteTurnAsync(ChatTurnRequest request, IChatToolExecutor tools, CancellationToken ct)
    {
        var o = options;
        var model = o.Grok.Model;

        var messages = new JsonArray(Message("system", request.SystemPrompt));
        foreach (var h in request.History)
            messages.Add(Message(h.Role == ChatRole.User ? "user" : "assistant", h.Content));
        messages.Add(Message("user", request.UserMessage));

        var toolDefinitions = new JsonArray(request.Tools.Select(ToTool).ToArray<JsonNode?>());
        var reply = new StringBuilder();
        ChatUsage? usage = null;

        for (var round = 0; round < o.MaxToolRounds; round++)
        {
            var body = BaseBody(o, model, messages);
            if (toolDefinitions.Count > 0)
                body["tools"] = toolDefinitions.DeepClone();

            var response = await SendWithRetryAsync(o, body, ct);
            usage = ChatUsage.Add(usage, ReadUsage(response));
            if (response["choices"]?.AsArray().FirstOrDefault()?["message"] is not JsonObject message)
            {
                logger.LogWarning("Grok boş cevap döndü: {Body}", response.ToJsonString());
                return new ChatTurnResult("Bu isteği işleyemedim. Lütfen farklı şekilde ifade edin.", model, usage);
            }

            var text = TextOf(message["content"]);
            if (!string.IsNullOrWhiteSpace(text))
                reply.AppendLine(text);

            if (message["tool_calls"] is not JsonArray { Count: > 0 } toolCalls)
                return new ChatTurnResult(reply.ToString(), model, usage);

            // Asistan mesajı araç çağrılarıyla birlikte geri eklenir; ardından her çağrının sonucu kendi id'siyle.
            messages.Add(new JsonObject
            {
                ["role"] = "assistant",
                ["content"] = string.IsNullOrEmpty(text) ? null : text,
                ["tool_calls"] = toolCalls.DeepClone()
            });
            foreach (var call in toolCalls.OfType<JsonObject>())
            {
                var name = call["function"]?["name"]?.GetValue<string>() ?? "";
                var result = await tools.ExecuteAsync(name, ParseArguments(call["function"]?["arguments"]), ct);
                messages.Add(new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = call["id"]?.DeepClone(),
                    ["content"] = result.IsError ? $"HATA: {result.Content}" : result.Content
                });
            }
        }

        logger.LogWarning("Araç turu sınırına ({Max}) ulaşıldı", o.MaxToolRounds);
        reply.AppendLine("(İşlem çok uzun sürdü; şu ana kadarki önerileri kontrol edin.)");
        return new ChatTurnResult(reply.ToString(), model, usage);
    }

    /// <summary>
    /// Araçsız, yapılandırılmış çıktılı tek çağrı: <c>response_format = { type: "json_schema", json_schema: { name, schema,
    /// strict: true } }</c>. Metin olduğu gibi döner; şema doğrulaması çağıranda yapılır.
    /// </summary>
    public async Task<ChatJsonResult> CompleteJsonAsync(ChatJsonRequest request, CancellationToken ct)
    {
        var o = options;
        var body = BaseBody(o, o.Grok.Model,
            new JsonArray(Message("system", request.SystemPrompt), Message("user", request.UserMessage)));
        body["response_format"] = new JsonObject
        {
            ["type"] = "json_schema",
            ["json_schema"] = new JsonObject
            {
                ["name"] = request.SchemaName,
                ["schema"] = JsonNode.Parse(request.Schema.GetRawText()),
                ["strict"] = true
            }
        };

        var response = await SendWithRetryAsync(o, body, ct);
        var json = TextOf(response["choices"]?.AsArray().FirstOrDefault()?["message"]?["content"]);
        if (string.IsNullOrWhiteSpace(json))
        {
            logger.LogWarning("Grok boş JSON cevabı döndü: {Body}", response.ToJsonString());
            throw new ChatModelException(ChatModelMessages.EmptyJson);
        }
        return new ChatJsonResult(json, o.Grok.Model, ReadUsage(response));
    }

    /// <summary>
    /// Chat Completions <c>usage</c>: giriş = prompt_tokens, çıkış = total_tokens − prompt_tokens. xAI'de akıl yürütme
    /// token'ları (completion_tokens_details.reasoning_tokens) completion_tokens'a dahil değildir ama total'e ve faturaya
    /// girer; bu fark her iki gösterimde de doğru sonucu verir. total yoksa completion + reasoning. Alan yoksa null.
    /// </summary>
    public static ChatUsage? ReadUsage(JsonNode? response)
    {
        if (response?["usage"] is not JsonObject usage || usage["prompt_tokens"] is not JsonValue promptNode
            || !promptNode.TryGetValue<int>(out var prompt))
            return null;
        static int? Count(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

        var output = Count(usage["total_tokens"]) is { } total && total >= prompt
            ? total - prompt
            : (Count(usage["completion_tokens"]) ?? 0) + (Count(usage["completion_tokens_details"]?["reasoning_tokens"]) ?? 0);
        return new ChatUsage(prompt, output);
    }

    private static JsonObject BaseBody(AiOptions o, string model, JsonArray messages)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages.DeepClone(),
            ["max_completion_tokens"] = o.MaxTokens
        };
        if (!string.IsNullOrWhiteSpace(o.GrokReasoningEffort))
            body["reasoning_effort"] = o.GrokReasoningEffort.Trim().ToLowerInvariant();
        return body;
    }

    /// <summary>Geçici hatalarda (503/429/500/504) artan beklemeyle tekrar dener.</summary>
    private async Task<JsonNode> SendWithRetryAsync(AiOptions o, JsonObject body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SendAsync(o, body, ct);
            }
            catch (TransientException) when (attempt < o.RetryCount)
            {
                var delay = TimeSpan.FromMilliseconds(o.RetryDelayMs * Math.Pow(2, attempt));
                logger.LogInformation("Grok yoğun; {Delay} sonra tekrar denenecek ({Attempt}/{Max})", delay, attempt + 1, o.RetryCount);
                await Task.Delay(delay, ct);
            }
            catch (TransientException)
            {
                throw new ChatModelException(
                    "Grok (xAI) şu an yoğun veya kullanım limiti doldu. Birkaç dakika sonra mesajınızı tekrar gönderin.");
            }
        }
    }

    private static readonly HashSet<HttpStatusCode> TransientStatusCodes =
    [
        HttpStatusCode.ServiceUnavailable, HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError, HttpStatusCode.GatewayTimeout
    ];

    private async Task<JsonNode> SendAsync(AiOptions o, JsonObject body, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, BaseUrl + CompletionsPath) { Content = JsonContent.Create(body) };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.Grok.ApiKey);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, ct);
        }
        catch (HttpRequestException ex)
        {
            throw Fail(ex, ChatModelMessages.Unreachable);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // HttpClient zaman aşımı TaskCanceledException olarak gelir; kullanıcı iptali (ct) olduğu gibi yayılır.
            throw Fail(ex, ChatModelMessages.Timeout);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (TransientStatusCodes.Contains(response.StatusCode))
            {
                logger.LogWarning("Grok geçici hata {Status}: {Body}", (int)response.StatusCode, text);
                throw new TransientException();
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("Grok hata {Status}: {Body}", (int)response.StatusCode, text);
                throw new ChatModelException(ErrorMessage(response.StatusCode, text, o.Grok.Model));
            }

            var json = JsonNode.Parse(text) ?? throw new ChatModelException(ChatModelMessages.EmptyJson);
            logger.LogInformation("Grok çağrısı: model {Model}, kullanım {Usage}", o.Grok.Model, json["usage"]?.ToJsonString());
            return json;
        }
    }

    /// <summary>HTTP hatasını kullanıcıya gösterilecek Türkçe mesaja çevirir (ayrıntı logda).</summary>
    public static string ErrorMessage(HttpStatusCode status, string body, string model) => status switch
    {
        HttpStatusCode.Unauthorized => InvalidKey,
        HttpStatusCode.BadRequest when body.Contains("API key", StringComparison.OrdinalIgnoreCase) => InvalidKey,
        HttpStatusCode.Forbidden =>
            "Grok (xAI) isteği reddetti: hesapta kredi olmayabilir ya da anahtarın bu modele izni yok. Ayrıntı loglarda.",
        HttpStatusCode.NotFound =>
            $"Grok modeli bulunamadı: '{model}'. ⚙ Ayarlar'dan güncel bir model adı girin (ör. grok-4.7).",
        HttpStatusCode.BadRequest =>
            "Grok (xAI) isteği kabul etmedi (model bu ayarı desteklemiyor olabilir). Ayrıntı loglarda.",
        _ => "AI servisinden beklenmeyen bir hata döndü. Ayrıntı loglarda."
    };

    private const string InvalidKey = "Grok (xAI) API anahtarı geçersiz. ⚙ Ayarlar sayfasından anahtarı kontrol edip yeniden kaydedin.";

    private sealed class TransientException : Exception;

    private ChatModelException Fail(Exception ex, string message)
    {
        logger.LogError(ex, "Grok çağrısı başarısız");
        return new ChatModelException(message, ex);
    }

    private static JsonObject Message(string role, string content) => new() { ["role"] = role, ["content"] = content };

    /// <summary>Mesaj içeriği metin ya da (bazı OpenAI uyumlu cevaplarda) {type:"text", text} parça dizisi olabilir.</summary>
    private static string TextOf(JsonNode? content) => content switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonArray parts => string.Concat(parts.OfType<JsonObject>()
            .Where(p => p["text"] is JsonValue).Select(p => p["text"]!.GetValue<string>())),
        _ => ""
    };

    /// <summary>function.arguments JSON metnidir; boş ya da bozuksa boş nesne (araç kendi doğrulama hatasını döner).</summary>
    private static JsonElement ParseArguments(JsonNode? arguments)
    {
        var raw = arguments switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            JsonObject obj => obj.ToJsonString(),
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                // aşağıda boş nesne
            }
        }
        return JsonSerializer.SerializeToElement(new { });
    }

    private static JsonObject ToTool(ChatToolDefinition d) => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = d.Name,
            ["description"] = d.Description,
            ["parameters"] = JsonNode.Parse(d.InputSchema.GetRawText())
        }
    };
}

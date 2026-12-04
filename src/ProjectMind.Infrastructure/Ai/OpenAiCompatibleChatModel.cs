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
/// OpenAI uyumlu Chat Completions REST API'si (<c>POST {BaseUrl}chat/completions</c>, Bearer anahtar) için ortak sohbet
/// modeli: Groq (D38). Durumsuzdur: her istekte tüm mesajlar gönderilir. Model <c>tool_calls</c>
/// döndükçe araçlar executor ile çalıştırılır, sonuç <c>role: "tool"</c> mesajıyla geri gönderilir; model metinle bitirene
/// kadar döner. Yeni paket gerekmez.
/// </summary>
public abstract class OpenAiCompatibleChatModel(HttpClient http, AiOptions options, ILogger logger) : IChatModel
{
    private const string CompletionsPath = "chat/completions";

    /// <summary>Sağlayıcı adı (<see cref="AiOptions.ProviderNames"/>).</summary>
    protected abstract string ProviderName { get; }

    /// <summary>Kullanıcı mesajlarındaki ad (ör. "Groq").</summary>
    protected abstract string DisplayName { get; }

    /// <summary>"/" ile biten API kökü (ör. https://api.groq.com/openai/v1/).</summary>
    protected abstract string BaseUrl { get; }

    protected abstract ProviderOptions Settings { get; }

    /// <summary><c>reasoning_effort</c>; boşsa gönderilmez.</summary>
    protected abstract string? ReasoningEffort { get; }

    /// <summary>Model bulunamadı mesajındaki örnek model adı.</summary>
    protected abstract string ExampleModel { get; }

    /// <summary>Araç sonucu mesajına fonksiyon adı (<c>name</c>) da eklensin mi (Groq örnekleri ekler).</summary>
    protected virtual bool ToolResultIncludesName => false;

    protected AiOptions Options => options;

    public bool IsConfigured => true;

    public string ProviderKey => $"{ProviderName}/{Settings.Model}";

    public async Task<ChatTurnResult> CompleteTurnAsync(ChatTurnRequest request, IChatToolExecutor tools, CancellationToken ct)
    {
        var o = options;
        var model = Settings.Model;

        var messages = new JsonArray(Message("system", request.SystemPrompt));
        foreach (var h in request.History)
            messages.Add(Message(h.Role == ChatRole.User ? "user" : "assistant", h.Content));
        messages.Add(Message("user", request.UserMessage));

        var toolDefinitions = new JsonArray(request.Tools.Select(ToTool).ToArray<JsonNode?>());
        var reply = new StringBuilder();
        ChatUsage? usage = null;

        for (var round = 0; round < o.MaxToolRounds; round++)
        {
            var body = BaseBody(model, messages);
            if (toolDefinitions.Count > 0)
                body["tools"] = toolDefinitions.DeepClone();

            var response = await SendWithRetryAsync(body, ct);
            usage = ChatUsage.Add(usage, ReadUsage(response));
            if (response["choices"]?.AsArray().FirstOrDefault()?["message"] is not JsonObject message)
            {
                logger.LogWarning("{Provider} boş cevap döndü: {Body}", ProviderName, response.ToJsonString());
                return new ChatTurnResult("Bu isteği işleyemedim. Lütfen farklı şekilde ifade edin.", model, usage);
            }

            var text = TextOf(message["content"]);
            if (!string.IsNullOrWhiteSpace(text))
                reply.AppendLine(text);

            if (message["tool_calls"] is not JsonArray { Count: > 0 } toolCalls)
                return new ChatTurnResult(reply.ToString(), model, usage);

            // Asistan mesajı araç çağrılarıyla birlikte geri eklenir (akıl yürütme metni hariç); ardından her çağrının
            // sonucu kendi id'siyle.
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
                var toolMessage = new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = call["id"]?.DeepClone(),
                    ["content"] = result.IsError ? $"HATA: {result.Content}" : result.Content
                };
                if (ToolResultIncludesName)
                    toolMessage["name"] = name;
                messages.Add(toolMessage);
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
        var body = BaseBody(Settings.Model,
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

        var response = await SendWithRetryAsync(body, ct);
        var json = TextOf(response["choices"]?.AsArray().FirstOrDefault()?["message"]?["content"]);
        if (string.IsNullOrWhiteSpace(json))
        {
            logger.LogWarning("{Provider} boş JSON cevabı döndü: {Body}", ProviderName, response.ToJsonString());
            throw new ChatModelException(ChatModelMessages.EmptyJson);
        }
        return new ChatJsonResult(json, Settings.Model, ReadUsage(response));
    }

    /// <summary>
    /// Chat Completions <c>usage</c>: giriş = prompt_tokens, çıkış = total_tokens − prompt_tokens. Bazı OpenAI uyumlu
    /// sağlayıcılarda akıl yürütme token'ları (completion_tokens_details.reasoning_tokens) completion_tokens'a dahil değildir
    /// ama total'e ve faturaya girer; bu fark her iki gösterimde de doğru sonucu verir. total yoksa completion + reasoning.
    /// Alan yoksa null.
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

    private JsonObject BaseBody(string model, JsonArray messages)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages.DeepClone(),
            ["max_completion_tokens"] = options.MaxTokens
        };
        if (!string.IsNullOrWhiteSpace(ReasoningEffort))
            body["reasoning_effort"] = ReasoningEffort.Trim().ToLowerInvariant();
        return body;
    }

    /// <summary>Geçici hatalarda (503/429/500/504) artan beklemeyle tekrar dener.</summary>
    private async Task<JsonNode> SendWithRetryAsync(JsonObject body, CancellationToken ct)
    {
        var o = options;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SendAsync(body, ct);
            }
            catch (TransientException) when (attempt < o.RetryCount)
            {
                var delay = TimeSpan.FromMilliseconds(o.RetryDelayMs * Math.Pow(2, attempt));
                logger.LogInformation("{Provider} yoğun; {Delay} sonra tekrar denenecek ({Attempt}/{Max})",
                    ProviderName, delay, attempt + 1, o.RetryCount);
                await Task.Delay(delay, ct);
            }
            catch (TransientException)
            {
                throw new ChatModelException(
                    $"{DisplayName} şu an yoğun veya kullanım (istek / dakikalık token) sınırı doldu. Birkaç dakika sonra " +
                    $"mesajınızı tekrar gönderin. Ayrıntı: {LogsHint}.");
            }
        }
    }

    private const string LogsHint = "🧾 Log kayıtları sayfası";

    private static readonly HashSet<HttpStatusCode> TransientStatusCodes =
    [
        HttpStatusCode.ServiceUnavailable, HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError, HttpStatusCode.GatewayTimeout
    ];

    private async Task<JsonNode> SendAsync(JsonObject body, CancellationToken ct)
    {
        // Anahtar başka bir sağlayıcıya aitse (ör. Groq satırında "sk-ant-" Claude anahtarı) istek gönderilmez: sonuç zaten
        // "anahtar geçersiz" olurdu, asıl neden görünmezdi.
        if (AiOptions.ProviderForKey(Settings.ApiKey) is { } owner && owner != ProviderName)
        {
            logger.LogWarning("{Provider} için kayıtlı anahtar bir {Owner} anahtarı; istek gönderilmedi", ProviderName, owner);
            throw new ChatModelException(
                $"{DisplayName} için kayıtlı anahtar aslında bir {owner} anahtarı (ön ekinden belli). ⚙ Ayarlar'da anahtar " +
                $"tablosundaki \"{owner} satırına taşı\" düğmesine basın ya da sağlayıcı olarak {owner}'u seçip anahtarı oraya kaydedin.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, BaseUrl + CompletionsPath) { Content = JsonContent.Create(body) };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Settings.ApiKey);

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
                logger.LogWarning("{Provider} geçici hata {Status}: {Body}", ProviderName, (int)response.StatusCode, text);
                throw new TransientException();
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("{Provider} hata {Status}: {Body}", ProviderName, (int)response.StatusCode, text);
                throw new ChatModelException(ErrorMessage(response.StatusCode, text, Settings.Model));
            }

            var json = JsonNode.Parse(text) ?? throw new ChatModelException(ChatModelMessages.EmptyJson);
            logger.LogInformation("{Provider} çağrısı: model {Model}, kullanım {Usage}", ProviderName, Settings.Model,
                json["usage"]?.ToJsonString());
            return json;
        }
    }

    /// <summary>HTTP hatasını kullanıcıya gösterilecek Türkçe mesaja çevirir (ayrıntı Log kayıtları sayfasında).</summary>
    protected string ErrorMessage(HttpStatusCode status, string body, string model) => status switch
    {
        HttpStatusCode.Unauthorized => InvalidKey,
        HttpStatusCode.BadRequest when body.Contains("API key", StringComparison.OrdinalIgnoreCase) => InvalidKey,
        HttpStatusCode.Forbidden =>
            $"{DisplayName} isteği reddetti: hesapta kredi olmayabilir ya da anahtarın bu modele izni yok. Ayrıntı: {LogsHint}.",
        HttpStatusCode.NotFound =>
            $"{DisplayName} modeli bulunamadı: '{model}'. ⚙ Ayarlar'dan güncel bir model adı girin (ör. {ExampleModel}).",
        HttpStatusCode.RequestEntityTooLarge =>
            $"İstek {DisplayName} sınırını aşıyor (istek çok büyük ya da dakikalık token sınırı düşük). Daha kısa bir mesaj " +
            $"deneyin ya da başka bir sağlayıcı seçin. Ayrıntı: {LogsHint}.",
        HttpStatusCode.BadRequest when body.Contains("tool_use_failed", StringComparison.OrdinalIgnoreCase) =>
            $"{DisplayName} modeli araç çağrısını hatalı üretti. Mesajı tekrar gönderin. Ayrıntı: {LogsHint}.",
        HttpStatusCode.BadRequest =>
            $"{DisplayName} isteği kabul etmedi (model bu ayarı desteklemiyor olabilir). Ayrıntı: {LogsHint}.",
        _ => $"AI servisinden beklenmeyen bir hata döndü. Ayrıntı: {LogsHint}."
    };

    private string InvalidKey =>
        $"{DisplayName} API anahtarı geçersiz. ⚙ Ayarlar sayfasından anahtarı ve sağlayıcıyı kontrol edip yeniden kaydedin.";

    private sealed class TransientException : Exception;

    private ChatModelException Fail(Exception ex, string message)
    {
        logger.LogError(ex, "{Provider} çağrısı başarısız", ProviderName);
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

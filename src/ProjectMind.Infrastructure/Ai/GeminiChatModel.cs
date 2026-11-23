using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ProjectMind.Application.Ai;
using ProjectMind.Domain.Enums;

namespace ProjectMind.Infrastructure.Ai;

/// <summary>
/// Google Gemini (generateContent REST API) ile bir sohbet turu yürütür. Model functionCall döndükçe araçlar
/// executor ile çalıştırılır, sonuç functionResponse olarak geri gönderilir; model metinle bitirene kadar döner.
/// Modelin içeriği (thoughtSignature dahil) olduğu gibi geri eklenir.
/// </summary>
public sealed class GeminiChatModel(HttpClient http, AiOptions options, ILogger<GeminiChatModel> logger) : IChatModel
{
    public const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/";
    private const string PreferredFamily = "flash";

    // Ayarlanan model kapatılmışsa bulunan yedek model; uygulama yeniden başlayana kadar tekrar aranmaz.
    private static string? _resolvedFallbackModel;

    public async Task<ChatTurnResult> CompleteTurnAsync(ChatTurnRequest request, IChatToolExecutor tools, CancellationToken ct)
    {
        var o = options;
        var model = _resolvedFallbackModel ?? o.Gemini.Model;

        var contents = new JsonArray();
        foreach (var h in request.History)
            contents.Add(TextContent(h.Role == ChatRole.User ? "user" : "model", h.Content));
        contents.Add(TextContent("user", request.UserMessage));

        var functionDeclarations = new JsonArray(request.Tools.Select(ToDeclaration).ToArray<JsonNode?>());
        var reply = new StringBuilder();
        ChatUsage? usage = null;

        for (var round = 0; round < o.MaxToolRounds; round++)
        {
            var body = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = request.SystemPrompt }) },
                ["contents"] = contents.DeepClone(),
                ["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = functionDeclarations.DeepClone() }),
                ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = o.MaxTokens }
            };

            JsonNode response;
            (response, model) = await SendWithFallbackAsync(model, o, body, ct);
            usage = ChatUsage.Add(usage, ReadUsage(response));
            var candidate = response["candidates"]?.AsArray().FirstOrDefault();
            var content = candidate?["content"];
            if (content?["parts"] is not JsonArray parts)
            {
                var reason = candidate?["finishReason"]?.GetValue<string>() ?? response["promptFeedback"]?["blockReason"]?.GetValue<string>();
                logger.LogWarning("Gemini boş cevap döndü: {Reason}", reason);
                return new ChatTurnResult("Bu isteği işleyemedim. Lütfen farklı şekilde ifade edin.", model, usage);
            }

            contents.Add(content.DeepClone());

            var functionResponses = new JsonArray();
            foreach (var part in parts.OfType<JsonObject>())
            {
                if (part["functionCall"] is JsonObject call)
                {
                    var name = call["name"]?.GetValue<string>() ?? "";
                    var args = call["args"] is JsonNode a ? JsonSerializer.SerializeToElement(a) : JsonSerializer.SerializeToElement(new { });
                    var result = await tools.ExecuteAsync(name, args, ct);

                    var functionResponse = new JsonObject
                    {
                        ["name"] = name,
                        ["response"] = new JsonObject { [result.IsError ? "error" : "result"] = result.Content }
                    };
                    if (call["id"] is JsonNode id)
                        functionResponse["id"] = id.DeepClone();
                    functionResponses.Add(new JsonObject { ["functionResponse"] = functionResponse });
                }
                else if (part["text"] is JsonNode text && part["thought"]?.GetValue<bool>() != true)
                {
                    reply.AppendLine(text.GetValue<string>());
                }
            }

            if (functionResponses.Count == 0)
                return new ChatTurnResult(reply.ToString(), model, usage);

            contents.Add(new JsonObject { ["role"] = "user", ["parts"] = functionResponses });
        }

        logger.LogWarning("Araç turu sınırına ({Max}) ulaşıldı", o.MaxToolRounds);
        reply.AppendLine("(İşlem çok uzun sürdü; şu ana kadarki önerileri kontrol edin.)");
        return new ChatTurnResult(reply.ToString(), model, usage);
    }

    public bool IsConfigured => true;

    public string ProviderKey => $"{AiOptions.GeminiProvider}/{options.Gemini.Model}";

    /// <summary>
    /// Araçsız, JSON şemalı tek çağrı: generationConfig.responseMimeType = application/json ve responseJsonSchema.
    /// Düşünce parçaları atlanır; metin parçaları birleştirilip olduğu gibi döner (doğrulama çağıranda).
    /// </summary>
    public async Task<ChatJsonResult> CompleteJsonAsync(ChatJsonRequest request, CancellationToken ct)
    {
        var o = options;
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = request.SystemPrompt }) },
            ["contents"] = new JsonArray(TextContent("user", request.UserMessage)),
            ["generationConfig"] = new JsonObject
            {
                ["maxOutputTokens"] = o.MaxTokens,
                ["responseMimeType"] = JsonMimeType,
                ["responseJsonSchema"] = JsonNode.Parse(request.Schema.GetRawText())
            }
        };

        var (response, model) = await SendWithFallbackAsync(_resolvedFallbackModel ?? o.Gemini.Model, o, body, ct);
        var candidate = response["candidates"]?.AsArray().FirstOrDefault();
        if (candidate?["content"]?["parts"] is not JsonArray parts)
        {
            var reason = candidate?["finishReason"]?.GetValue<string>() ?? response["promptFeedback"]?["blockReason"]?.GetValue<string>();
            logger.LogWarning("Gemini boş JSON cevabı döndü: {Reason}", reason);
            throw new ChatModelException(ChatModelMessages.EmptyJson);
        }

        var json = string.Concat(parts.OfType<JsonObject>()
            .Where(p => p["thought"]?.GetValue<bool>() != true && p["text"] is not null)
            .Select(p => p["text"]!.GetValue<string>()));
        return new ChatJsonResult(json, model, ReadUsage(response));
    }

    /// <summary>
    /// generateContent cevabındaki usageMetadata: giriş = promptTokenCount, çıkış = candidatesTokenCount + thoughtsTokenCount
    /// (düşünce token'ları da çıkış olarak faturalanır). Alan yoksa null.
    /// </summary>
    public static ChatUsage? ReadUsage(JsonNode? response)
    {
        if (response?["usageMetadata"] is not JsonObject usage || usage["promptTokenCount"] is not JsonValue prompt)
            return null;
        static int Count(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
        return new ChatUsage(Count(prompt), Count(usage["candidatesTokenCount"]) + Count(usage["thoughtsTokenCount"]));
    }

    private const string JsonMimeType = "application/json";

    /// <summary>
    /// İsteği gönderir; ayarlı model kapatılmışsa kalıcı yedek modele geçer. Model yoğunsa ya da kotası dolduysa bu çağrı
    /// için uygun yedek modeller sırayla (birer kez) denenir. Kullanılan modeli de döner.
    /// </summary>
    private async Task<(JsonNode Response, string Model)> SendWithFallbackAsync(string model, AiOptions o, JsonObject body, CancellationToken ct)
    {
        // Kotası dolduğu bilinen model, kota açılana kadar hiç denenmez (istek ve bekleme harcanmasın).
        var quota = QuotaBlock(model);
        if (quota is null)
        {
            try
            {
                return (await SendWithRetryAsync(model, o, body, ct), model);
            }
            catch (ModelNotFoundException)
            {
                var fallback = (await FindAvailableModelsAsync(o.Gemini.ApiKey, exclude: model, allowLite: false, ct)).FirstOrDefault()
                    ?? throw new ChatModelException(
                        $"Gemini modeli bulunamadı: '{model}' ve uygun bir yedek model de bulunamadı. " +
                        "appsettings 'AI:Gemini:Model' değerini AI Studio'daki güncel bir model adıyla değiştirin.");
                logger.LogWarning("Gemini modeli '{Model}' kullanılamıyor; '{Fallback}' modeline geçildi", model, fallback);
                _resolvedFallbackModel = fallback;
                return (await SendWithRetryAsync(fallback, o, body, ct), fallback);
            }
            catch (ModelOverloadedException)
            {
                // Yoğun: aşağıda yedek modeller denenir.
            }
            catch (QuotaExceededException ex)
            {
                quota = ex.Block;
            }
        }

        var alternatives = (await FindAvailableModelsAsync(o.Gemini.ApiKey, exclude: model, allowLite: true, ct))
            .Where(m => QuotaBlock(m) is null && !RetiredModels.ContainsKey(m))
            .Take(o.MaxFallbackModels);
        var alternativeBusy = false;
        foreach (var alternative in alternatives)
        {
            logger.LogWarning("Gemini modeli '{Model}' {Reason}; bu tur '{Alternative}' ile deneniyor",
                model, quota is null ? "yoğun" : "kotası dolu", alternative);
            try
            {
                return (await SendAsync(alternative, o.Gemini.ApiKey, body, ct), alternative);
            }
            catch (ModelOverloadedException)
            {
                alternativeBusy = true;
            }
            catch (ModelNotFoundException)
            {
                RetiredModels.TryAdd(alternative, 0);   // listede görünse de kapatılmış; bir daha denenmez
            }
            catch (QuotaExceededException)
            {
                // Bu yedeğin de kotası dolu (kaydedildi); sıradaki denenir.
            }
        }

        throw quota is null ? Overloaded() : new ChatModelException(QuotaMessage(quota, DateTimeOffset.UtcNow, alternativeBusy));
    }

    /// <summary>Geçici hatalarda (503/500/504) artan beklemeyle tekrar dener. Kota hatası (429) tekrar denenmez.</summary>
    private async Task<JsonNode> SendWithRetryAsync(string model, AiOptions o, JsonObject body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SendAsync(model, o.Gemini.ApiKey, body, ct);
            }
            catch (ModelOverloadedException) when (attempt < o.RetryCount)
            {
                var delay = TimeSpan.FromMilliseconds(o.RetryDelayMs * Math.Pow(2, attempt));
                logger.LogInformation("Gemini '{Model}' yoğun; {Delay} sonra tekrar denenecek ({Attempt}/{Max})",
                    model, delay, attempt + 1, o.RetryCount);
                await Task.Delay(delay, ct);
            }
        }
    }

    private static ChatModelException Overloaded() => new(
        "Gemini şu an çok yoğun (Google tarafında geçici bir durum). Birkaç dakika sonra mesajınızı tekrar gönderin.");

    private static readonly HashSet<HttpStatusCode> TransientStatusCodes =
    [
        HttpStatusCode.ServiceUnavailable, HttpStatusCode.InternalServerError, HttpStatusCode.GatewayTimeout
    ];

    // ---- Kota (429 RESOURCE_EXHAUSTED) ----

    /// <summary>Kotası dolan modelin ne zamana kadar denenmeyeceği; ücretsiz katman kotası mı.</summary>
    public sealed record QuotaBlockInfo(DateTimeOffset Until, bool FreeTier);

    // Kotası dolan modeller (Google'ın bildirdiği bekleme süresi boyunca). Uygulama genelinde paylaşılır.
    private static readonly ConcurrentDictionary<string, QuotaBlockInfo> QuotaBlocks = new(StringComparer.OrdinalIgnoreCase);

    // Model listesinde görünüp 404 dönen (kapatılmış) yedekler; uygulama yeniden başlayana kadar yedek olarak denenmez.
    private static readonly ConcurrentDictionary<string, byte> RetiredModels = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Google bekleme süresi bildirmezse kotası dolan model bu kadar süre denenmez.</summary>
    private static readonly TimeSpan DefaultQuotaBlock = TimeSpan.FromMinutes(1);

    private static QuotaBlockInfo? QuotaBlock(string model) =>
        QuotaBlocks.TryGetValue(model, out var block) && block.Until > DateTimeOffset.UtcNow ? block : null;

    /// <summary>
    /// 429 cevabından kota bilgisini okur: RetryInfo.retryDelay ("45263s") ve QuotaFailure ihlalleri (ücretsiz katman mı,
    /// kotanın ait olduğu asıl model — ör. "gemini-3.5-flash" isteği "gemini-3.6-flash" kotasına sayılabilir).
    /// </summary>
    public static (TimeSpan? RetryAfter, bool FreeTier, IReadOnlyList<string> QuotaModels) ParseQuotaError(string body)
    {
        JsonNode? error;
        try
        {
            error = JsonNode.Parse(body)?["error"];
        }
        catch (JsonException)
        {
            return (null, false, []);
        }

        var details = error?["details"] as JsonArray ?? [];
        TimeSpan? retryAfter = null;
        var freeTier = false;
        var models = new List<string>();
        foreach (var detail in details.OfType<JsonObject>())
        {
            if (detail["retryDelay"] is JsonValue delay && delay.TryGetValue<string>(out var text)
                && text.EndsWith('s')
                && double.TryParse(text[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
                retryAfter = TimeSpan.FromSeconds(seconds);

            foreach (var violation in (detail["violations"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (violation["quotaId"] is JsonValue id && id.TryGetValue<string>(out var quotaId)
                    && quotaId.Contains("FreeTier", StringComparison.OrdinalIgnoreCase))
                    freeTier = true;
                if (violation["quotaDimensions"]?["model"] is JsonValue m && m.TryGetValue<string>(out var quotaModel))
                    models.Add(quotaModel);
            }
        }
        return (retryAfter, freeTier, models.Distinct().ToList());
    }

    /// <summary>
    /// Kullanıcıya gösterilen kota mesajı; kalan süre Google'ın bildirdiği bekleme süresinden hesaplanır.
    /// alternativeBusy: kotası olan yedek modeller yalnız yoğun olduğu için cevap vermedi (biraz sonra yine denenebilir).
    /// </summary>
    public static string QuotaMessage(QuotaBlockInfo block, DateTimeOffset now, bool alternativeBusy = false)
    {
        var remaining = block.Until - now;
        var when = remaining >= TimeSpan.FromHours(1)
            ? $"Kota yaklaşık {Math.Ceiling(remaining.TotalHours)} saat sonra yenilenir."
            : remaining >= TimeSpan.FromMinutes(1)
                ? $"Yaklaşık {Math.Ceiling(remaining.TotalMinutes)} dakika sonra tekrar deneyin."
                : "Biraz sonra tekrar deneyin.";
        var tier = block.FreeTier ? "ücretsiz katman " : "";
        var busy = alternativeBusy
            ? " Yedek Gemini modelleri de şu an yoğun; birkaç dakika sonra tekrar gönderirseniz yedek modelle cevap alınabilir."
            : "";
        return $"Gemini API {tier}kotanız doldu (Google'ın istek sınırı). {when}{busy} " +
               "Hemen devam etmek için Google AI Studio'da faturalandırmayı açabilir ya da ⚙ Ayarlar'dan başka bir sağlayıcının " +
               "anahtarını girebilirsiniz. Bu sırada işleri ve kişileri İşler / Ekip sekmelerinden elle ekleyebilirsiniz.";
    }

    private QuotaExceededException QuotaExceeded(string model, string body)
    {
        var (retryAfter, freeTier, quotaModels) = ParseQuotaError(body);
        var block = new QuotaBlockInfo(DateTimeOffset.UtcNow + (retryAfter ?? DefaultQuotaBlock), freeTier);
        foreach (var name in quotaModels.Append(model))
            QuotaBlocks[name] = block;
        logger.LogWarning("Gemini kotası doldu ({Model}, kota modeli {QuotaModels}); {Until} UTC'ye kadar denenmeyecek",
            model, string.Join(",", quotaModels), block.Until);
        return new QuotaExceededException(block);
    }

    private async Task<JsonNode> SendAsync(string model, string? apiKey, JsonObject body, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}models/{model}:generateContent")
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.Add("x-goog-api-key", apiKey);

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
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                logger.LogWarning("Gemini modeli bulunamadı ({Model}): {Body}", model, text);
                throw new ModelNotFoundException();
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                logger.LogWarning("Gemini kota hatası 429 ({Model}): {Body}", model, text);
                throw QuotaExceeded(model, text);
            }

            if (TransientStatusCodes.Contains(response.StatusCode))
            {
                logger.LogWarning("Gemini geçici hata {Status} ({Model}): {Body}", (int)response.StatusCode, model, text);
                throw new ModelOverloadedException();
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("Gemini hata {Status}: {Body}", (int)response.StatusCode, text);
                throw new ChatModelException(response.StatusCode switch
                {
                    HttpStatusCode.BadRequest when text.Contains("API_KEY_INVALID") =>
                        "Gemini API anahtarı geçersiz. ⚙ Ayarlar sayfasından anahtarı kontrol edip yeniden kaydedin.",
                    HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized =>
                        "Gemini API anahtarının bu modele erişimi yok.",
                    _ => "AI servisinden beklenmeyen bir hata döndü. Ayrıntı loglarda."
                });
            }

            logger.LogInformation("Gemini turu: model {Model}, kullanım {Usage}", model,
                JsonNode.Parse(text)?["usageMetadata"]?.ToJsonString());
            return JsonNode.Parse(text) ?? throw new ChatModelException("AI servisinden boş cevap geldi.");
        }
    }

    /// <summary>
    /// ListModels ile generateContent destekleyen, sohbete uygun "flash" modellerini tercih sırasıyla döner
    /// (<see cref="OrderFallbackModels"/>). allowLite: "lite" sürümler de (tam sürümlerden sonra) listelenir.
    /// </summary>
    private async Task<IReadOnlyList<string>> FindAvailableModelsAsync(string? apiKey, string exclude, bool allowLite, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}models?pageSize=1000");
        message.Headers.Add("x-goog-api-key", apiKey);
        HttpResponseMessage listResponse;
        try
        {
            listResponse = await http.SendAsync(message, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Gemini model listesi alınamadı");
            return [];   // yedek model aranamıyor; çağıran kendi hata mesajını verir
        }
        using var response = listResponse;
        if (!response.IsSuccessStatusCode)
            return [];

        var models = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["models"]?.AsArray() ?? [];
        var names = models
            .Where(m => m?["supportedGenerationMethods"]?.AsArray()
                .Any(x => x?.GetValue<string>() == "generateContent") == true)
            .Select(m => m!["name"]!.GetValue<string>().Replace("models/", ""))
            .Where(n => n != exclude && (allowLite || !n.Contains("lite")));
        return OrderFallbackModels(names);
    }

    // Sohbete uygun olmayanlar (görüntü / ses / canlı / önizleme / omni: çok kipli, ücretsiz katmanda kotası yok) ve
    // "-latest" takma adları (zaten listede olan sürümlü bir modeli gösterir; aynı model iki kez denenmesin).
    private static readonly string[] ExcludedModelParts =
        ["image", "tts", "audio", "live", "embedding", "preview", "exp", "omni", "latest"];

    private static readonly Regex ModelVersion = new(@"^gemini-(\d+(?:\.\d+)*)-", RegexOptions.Compiled);

    /// <summary>
    /// Yedek model sırası: sohbete uygun "gemini-…-flash" modelleri; önce tam sürümler, sonra "lite"; her grupta sürüm
    /// numarası büyükten küçüğe (sayısal: 3.10 &gt; 3.9).
    /// </summary>
    public static IReadOnlyList<string> OrderFallbackModels(IEnumerable<string> names) => names
        .Where(n => n.StartsWith("gemini-") && n.Contains(PreferredFamily) && !ExcludedModelParts.Any(n.Contains))
        .Distinct()
        .OrderBy(n => n.Contains("lite"))
        .ThenByDescending(VersionOf)
        .ThenByDescending(n => n, StringComparer.Ordinal)
        .ToList();

    private static Version VersionOf(string name)
    {
        var match = ModelVersion.Match(name);
        if (!match.Success)
            return new Version(0, 0);
        var text = match.Groups[1].Value;
        return Version.TryParse(text.Contains('.') ? text : $"{text}.0", out var version) ? version : new Version(0, 0);
    }

    public static void ResetModelCache()
    {
        _resolvedFallbackModel = null;
        QuotaBlocks.Clear();
        RetiredModels.Clear();
    }

    private sealed class ModelNotFoundException : Exception;

    private sealed class ModelOverloadedException : Exception;

    private sealed class QuotaExceededException(QuotaBlockInfo block) : Exception
    {
        public QuotaBlockInfo Block { get; } = block;
    }

    private ChatModelException Fail(Exception ex, string message)
    {
        logger.LogError(ex, "Gemini çağrısı başarısız");
        return new ChatModelException(message, ex);
    }

    private static JsonObject TextContent(string role, string text) => new()
    {
        ["role"] = role,
        ["parts"] = new JsonArray(new JsonObject { ["text"] = text })
    };

    private static JsonObject ToDeclaration(ChatToolDefinition d)
    {
        var parameters = JsonNode.Parse(d.InputSchema.GetRawText())!.AsObject();
        // Gemini boş "required" dizisini ve özelliksiz nesne şemasını kabul etmiyor; parametresiz araçta şema gönderilmez.
        if (parameters["required"] is JsonArray { Count: 0 })
            parameters.Remove("required");
        var declaration = new JsonObject { ["name"] = d.Name, ["description"] = d.Description };
        if (parameters["properties"] is JsonObject { Count: > 0 })
            declaration["parameters"] = parameters;
        return declaration;
    }
}

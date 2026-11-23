using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectMind.Application.Ai;
using ProjectMind.Domain.Enums;
using ProjectMind.Infrastructure.Ai;

namespace ProjectMind.Tests.Unit;

/// <summary>Gemini araç döngüsü, gerçek ağa çıkmadan sahte HTTP cevaplarıyla test edilir.</summary>
public class GeminiChatModelTests
{
    private sealed class FakeHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
    {
        private int _index;
        public List<(string Url, string? ApiKey, JsonNode Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.RequestUri!.ToString(),
                request.Headers.TryGetValues("x-goog-api-key", out var k) ? k.Single() : null,
                request.Content is null ? new JsonObject() : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct))!));
            var (status, body) = responses[_index++];
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class RecordingExecutor : IChatToolExecutor
    {
        public List<(string Name, JsonElement Input)> Calls { get; } = [];

        public Task<ToolExecutionResult> ExecuteAsync(string toolName, JsonElement input, CancellationToken ct)
        {
            Calls.Add((toolName, input));
            return Task.FromResult(new ToolExecutionResult("Öneri #1 oluşturuldu", false));
        }
    }

    public GeminiChatModelTests() => GeminiChatModel.ResetModelCache();

    private static GeminiChatModel Model(FakeHandler handler) => new(
        new HttpClient(handler),
        new AiOptions { Gemini = new() { Model = "gemini-test", ApiKey = "KEY" }, RetryDelayMs = 0 },
        NullLogger<GeminiChatModel>.Instance);

    private static ChatTurnRequest Request() => new(
        "sistem", [new ChatHistoryItem(ChatRole.User, "önceki"), new ChatHistoryItem(ChatRole.Assistant, "cevap")],
        "proje aç", AiTools.All);

    private const string FunctionCallResponse = """
        {"candidates":[{"content":{"role":"model","parts":[
          {"functionCall":{"name":"create_project","args":{"name":"X","startDate":"2026-11-01","targetEndDate":"2027-01-01"}},
           "thoughtSignature":"SIG"}]}}]}
        """;

    private const string TextResponse = """
        {"candidates":[{"content":{"role":"model","parts":[
          {"text":"düşünce","thought":true},{"text":"Projeyi önerdim."}]}}]}
        """;

    [Fact]
    public async Task Tool_call_is_executed_and_result_sent_back_with_model_content_preserved()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, FunctionCallResponse), (HttpStatusCode.OK, TextResponse));
        var executor = new RecordingExecutor();

        var result = await Model(handler).CompleteTurnAsync(Request(), executor, CancellationToken.None);

        Assert.Equal("Projeyi önerdim.", result.Text.Trim());   // "thought" parçası cevaba girmez
        Assert.Equal("gemini-test", result.Model);
        Assert.Equal("create_project", executor.Calls.Single().Name);
        Assert.Equal("X", executor.Calls.Single().Input.GetProperty("name").GetString());

        var first = handler.Requests[0];
        Assert.EndsWith("models/gemini-test:generateContent", first.Url);
        Assert.Equal("KEY", first.ApiKey);
        Assert.Equal("sistem", first.Body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(["user", "model", "user"], first.Body["contents"]!.AsArray().Select(c => c!["role"]!.GetValue<string>()));
        Assert.Equal(AiTools.All.Count, first.Body["tools"]![0]!["functionDeclarations"]!.AsArray().Count);

        var second = handler.Requests[1].Body["contents"]!.AsArray();
        Assert.Equal("SIG", second[3]!["parts"]![0]!["thoughtSignature"]!.GetValue<string>());
        var functionResponse = second[4]!["parts"]![0]!["functionResponse"]!;
        Assert.Equal("create_project", functionResponse["name"]!.GetValue<string>());
        Assert.Equal("Öneri #1 oluşturuldu", functionResponse["response"]!["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task Empty_required_arrays_are_removed_from_declarations()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, TextResponse));
        await Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);

        var updateProject = handler.Requests[0].Body["tools"]![0]!["functionDeclarations"]!.AsArray()
            .Single(d => d!["name"]!.GetValue<string>() == AiTools.UpdateProject)!;
        Assert.Null(updateProject["parameters"]!["required"]);

        var checkMissing = handler.Requests[0].Body["tools"]![0]!["functionDeclarations"]!.AsArray()
            .Single(d => d!["name"]!.GetValue<string>() == AiTools.CheckMissingWork)!;
        Assert.Null(checkMissing["parameters"]);   // parametresiz araçta şema gönderilmez
    }

    [Fact]
    public async Task Retired_model_falls_back_to_newest_available_flash_model()
    {
        const string models = """
            {"models":[
              {"name":"models/gemini-3.5-flash","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-4.0-flash-lite","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-4.0-flash-preview","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-4.0-flash","supportedGenerationMethods":["generateContent","countTokens"]},
              {"name":"models/text-embedding-004","supportedGenerationMethods":["embedContent"]}]}
            """;
        var handler = new FakeHandler(
            (HttpStatusCode.NotFound, """{"error":{"code":404,"message":"no longer available"}}"""),
            (HttpStatusCode.OK, models),
            (HttpStatusCode.OK, TextResponse));

        var result = await Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);

        Assert.Equal("gemini-4.0-flash", result.Model);
        Assert.Contains("/models?", handler.Requests[1].Url);
        Assert.EndsWith("models/gemini-4.0-flash:generateContent", handler.Requests[2].Url);
    }

    /// <summary>Hiç cevap vermeyen sunucu: istek ancak iptal/zaman aşımı ile biter.</summary>
    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("ulaşılmaz");
        }
    }

    private static GeminiChatModel HangingModel() => new(
        new HttpClient(new HangingHandler()) { Timeout = TimeSpan.FromMilliseconds(50) },
        new AiOptions { Gemini = new() { Model = "gemini-test", ApiKey = "KEY" }, RetryDelayMs = 0 },
        NullLogger<GeminiChatModel>.Instance);

    [Fact]
    public async Task Http_timeout_becomes_friendly_chat_model_exception()
    {
        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            HangingModel().CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None));

        Assert.Equal(ChatModelMessages.Timeout, ex.Message);
    }

    [Fact]
    public async Task User_cancellation_is_not_reported_as_timeout()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(10));
        var model = new GeminiChatModel(new HttpClient(new HangingHandler()),
            new AiOptions { Gemini = new() { Model = "gemini-test", ApiKey = "KEY" } }, NullLogger<GeminiChatModel>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.CompleteTurnAsync(Request(), new RecordingExecutor(), cts.Token));
    }

    private const string Overloaded = """{"error":{"code":503,"message":"high demand","status":"UNAVAILABLE"}}""";

    [Fact]
    public async Task Temporary_overload_is_retried_and_succeeds()
    {
        var handler = new FakeHandler((HttpStatusCode.ServiceUnavailable, Overloaded), (HttpStatusCode.OK, TextResponse));

        var result = await Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);

        Assert.Equal("Projeyi önerdim.", result.Text.Trim());
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.EndsWith("models/gemini-test:generateContent", r.Url));
    }

    [Fact]
    public async Task Persistent_overload_switches_to_another_model_for_this_turn()
    {
        const string models = """
            {"models":[
              {"name":"models/gemini-test","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-9-flash-lite","supportedGenerationMethods":["generateContent"]}]}
            """;
        var handler = new FakeHandler(
            (HttpStatusCode.ServiceUnavailable, Overloaded), (HttpStatusCode.ServiceUnavailable, Overloaded),
            (HttpStatusCode.ServiceUnavailable, Overloaded),          // 1 deneme + 2 tekrar
            (HttpStatusCode.OK, models),
            (HttpStatusCode.OK, TextResponse));

        var result = await Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);

        Assert.Equal("gemini-9-flash-lite", result.Model);
        Assert.EndsWith("models/gemini-9-flash-lite:generateContent", handler.Requests[4].Url);
    }

    [Fact]
    public async Task Overload_without_alternative_gives_friendly_message()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.ServiceUnavailable, Overloaded), (HttpStatusCode.ServiceUnavailable, Overloaded),
            (HttpStatusCode.ServiceUnavailable, Overloaded), (HttpStatusCode.OK, """{"models":[]}"""));

        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None));
        Assert.Contains("çok yoğun", ex.Message);
    }

    // Google'ın gerçek 429 cevabının kısaltılmışı: ücretsiz katman günlük istek sınırı, kota asıl modele (alias) sayılıyor.
    private const string DailyQuota = """
        {"error":{"code":429,"message":"You exceeded your current quota","status":"RESOURCE_EXHAUSTED","details":[
          {"@type":"type.googleapis.com/google.rpc.QuotaFailure","violations":[
            {"quotaId":"GenerateRequestsPerDayPerProjectPerModel-FreeTier","quotaDimensions":{"model":"gemini-test-target","location":"global"},"quotaValue":"20"}]},
          {"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"45263s"}]}}
        """;

    [Fact]
    public async Task Quota_error_is_not_retried_and_next_suitable_models_are_tried_once_each()
    {
        const string models = """
            {"models":[
              {"name":"models/gemini-test","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-omni-9-flash","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-flash-latest","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-8-flash-lite","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-9-flash","supportedGenerationMethods":["generateContent"]}]}
            """;
        var handler = new FakeHandler(
            (HttpStatusCode.TooManyRequests, DailyQuota),       // ayarlı model: tekrar denenmez
            (HttpStatusCode.OK, models),
            (HttpStatusCode.ServiceUnavailable, Overloaded),    // en yeni tam sürüm yoğun: tekrar denenmez, sıradaki
            (HttpStatusCode.OK, TextResponse));                 // lite

        var result = await Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);

        Assert.Equal("gemini-8-flash-lite", result.Model);
        Assert.Equal(4, handler.Requests.Count);
        Assert.EndsWith("models/gemini-9-flash:generateContent", handler.Requests[2].Url);
        Assert.EndsWith("models/gemini-8-flash-lite:generateContent", handler.Requests[3].Url);
        Assert.DoesNotContain(handler.Requests, r => r.Url.Contains("omni") || r.Url.Contains("latest"));
    }

    [Fact]
    public async Task Model_with_exhausted_quota_is_skipped_until_quota_resets()
    {
        const string models = """
            {"models":[{"name":"models/gemini-8-flash-lite","supportedGenerationMethods":["generateContent"]}]}
            """;
        var handler = new FakeHandler(
            (HttpStatusCode.TooManyRequests, DailyQuota), (HttpStatusCode.OK, models), (HttpStatusCode.OK, TextResponse),
            (HttpStatusCode.OK, models), (HttpStatusCode.OK, TextResponse));
        var model = Model(handler);

        await model.CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);
        var second = await model.CompleteJsonAsync(JsonRequest(), CancellationToken.None);

        Assert.Equal("gemini-8-flash-lite", second.Model);
        Assert.Single(handler.Requests, r => r.Url.EndsWith("models/gemini-test:generateContent"));   // yalnız ilk çağrıda
        Assert.Equal(5, handler.Requests.Count);
    }

    [Fact]
    public async Task Quota_error_without_alternative_explains_quota_instead_of_overload()
    {
        var handler = new FakeHandler((HttpStatusCode.TooManyRequests, DailyQuota), (HttpStatusCode.OK, """{"models":[]}"""));

        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None));

        Assert.Contains("ücretsiz katman kotanız doldu", ex.Message);
        Assert.Contains("13 saat", ex.Message);              // 45263 sn = 12,6 saat → yukarı yuvarlanır
        Assert.DoesNotContain("yoğun)", ex.Message);
        Assert.Equal(2, handler.Requests.Count);             // 429 tekrar denenmedi
    }

    [Fact]
    public async Task Busy_alternatives_are_mentioned_and_retired_alternative_is_not_tried_again()
    {
        const string models = """
            {"models":[
              {"name":"models/gemini-9-flash","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-8-flash-lite","supportedGenerationMethods":["generateContent"]}]}
            """;
        var handler = new FakeHandler(
            (HttpStatusCode.TooManyRequests, DailyQuota), (HttpStatusCode.OK, models),
            (HttpStatusCode.NotFound, """{"error":{"code":404}}"""), (HttpStatusCode.ServiceUnavailable, Overloaded),
            (HttpStatusCode.OK, models), (HttpStatusCode.OK, TextResponse));
        var model = Model(handler);

        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            model.CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None));
        var second = await model.CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);

        Assert.Contains("kotanız doldu", ex.Message);
        Assert.Contains("Yedek Gemini modelleri de şu an yoğun", ex.Message);
        Assert.Equal("gemini-8-flash-lite", second.Model);
        Assert.Single(handler.Requests, r => r.Url.EndsWith("models/gemini-9-flash:generateContent"));   // 404 sonrası atlandı
        Assert.Equal(6, handler.Requests.Count);
    }

    [Fact]
    public void Quota_error_body_is_parsed()
    {
        var (retryAfter, freeTier, models) = GeminiChatModel.ParseQuotaError(DailyQuota);

        Assert.Equal(TimeSpan.FromSeconds(45263), retryAfter);
        Assert.True(freeTier);
        Assert.Equal(["gemini-test-target"], models);
        Assert.Null(GeminiChatModel.ParseQuotaError("not json").RetryAfter);
        Assert.False(GeminiChatModel.ParseQuotaError("{}").FreeTier);
    }

    [Theory]
    [InlineData(5400, "2 saat")]          // 1,5 saat → 2
    [InlineData(150, "3 dakika")]         // 2,5 dakika → 3
    [InlineData(20, "Biraz sonra")]
    public void Quota_message_shows_remaining_time_rounded_up(int seconds, string expected)
    {
        var now = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        var message = GeminiChatModel.QuotaMessage(new GeminiChatModel.QuotaBlockInfo(now.AddSeconds(seconds), FreeTier: false), now);

        Assert.Contains(expected, message);
        Assert.StartsWith("Gemini API kotanız doldu", message);
    }

    [Fact]
    public void Fallback_models_are_ordered_by_numeric_version_with_lite_last_and_unsuitable_ones_removed()
    {
        string[] names =
        [
            "gemini-3.8-flash", "gemini-3.10-flash", "gemini-3.5-flash-lite", "gemini-omni-1.2-flash", "gemini-flash-latest",
            "gemini-3.9-flash-image", "gemini-3-flash-preview", "gemini-3.5-flash", "gemini-4-pro", "gemini-3.8-flash-tts"
        ];

        Assert.Equal(["gemini-3.10-flash", "gemini-3.8-flash", "gemini-3.5-flash", "gemini-3.5-flash-lite"],
            GeminiChatModel.OrderFallbackModels(names));
    }

    [Fact]
    public async Task Invalid_key_becomes_friendly_error()
    {
        var handler = new FakeHandler((HttpStatusCode.BadRequest, """{"error":{"status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}"""));

        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None));
        Assert.Contains("anahtarı geçersiz", ex.Message);
    }

    private static ChatJsonRequest JsonRequest() => new(
        "yorum sistemi", "<analiz_verisi>{}</analiz_verisi>", AnalysisCommentSchema.Name, AnalysisCommentSchema.Schema);

    [Fact]
    public async Task Json_call_sends_schema_without_tools_and_returns_text_without_thoughts()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"candidates":[{"content":{"role":"model","parts":[
              {"text":"plan","thought":true},{"text":"{\"summary\":\"İyi\","},{"text":"\"keyFindings\":[],\"recommendedActions\":[],\"caveats\":[]}"}]}}]}
            """));

        var result = await Model(handler).CompleteJsonAsync(JsonRequest(), CancellationToken.None);

        Assert.Equal("""{"summary":"İyi","keyFindings":[],"recommendedActions":[],"caveats":[]}""", result.Json);
        Assert.Equal("gemini-test", result.Model);
        var body = handler.Requests.Single().Body;
        Assert.Null(body["tools"]);
        Assert.Equal("yorum sistemi", body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        var config = body["generationConfig"]!;
        Assert.Equal("application/json", config["responseMimeType"]!.GetValue<string>());
        Assert.Equal(["summary", "keyFindings", "recommendedActions", "caveats"],
            config["responseJsonSchema"]!["required"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.False(config["responseJsonSchema"]!["additionalProperties"]!.GetValue<bool>());
        Assert.NotNull(AnalysisCommentSchema.TryParse(result.Json, out _));
    }

    [Fact]
    public async Task Json_call_with_empty_candidate_throws_friendly_exception()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """{"candidates":[{"finishReason":"SAFETY"}]}"""));

        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            Model(handler).CompleteJsonAsync(JsonRequest(), CancellationToken.None));
        Assert.Equal(ChatModelMessages.EmptyJson, ex.Message);
    }

    [Fact]
    public async Task Json_call_uses_same_retired_model_fallback()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.NotFound, """{"error":{"code":404}}"""),
            (HttpStatusCode.OK, """{"models":[{"name":"models/gemini-9-flash","supportedGenerationMethods":["generateContent"]}]}"""),
            (HttpStatusCode.OK, """{"candidates":[{"content":{"parts":[{"text":"{}"}]}}]}"""));

        var result = await Model(handler).CompleteJsonAsync(JsonRequest(), CancellationToken.None);

        Assert.Equal("gemini-9-flash", result.Model);
        Assert.EndsWith("models/gemini-9-flash:generateContent", handler.Requests[2].Url);
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectMind.Application.Ai;
using ProjectMind.Application.Evaluation;
using ProjectMind.Domain.Enums;
using ProjectMind.Infrastructure.Ai;

namespace ProjectMind.Tests.Unit;

/// <summary>
/// OpenAI uyumlu Chat Completions tabanı (<see cref="OpenAiCompatibleChatModel"/>) Groq üzerinden: araç döngüsü, JSON çağrısı,
/// tekrar deneme ve hata mesajları; gerçek ağa çıkmadan sahte HTTP cevaplarıyla test edilir.
/// </summary>
public class OpenAiCompatibleChatModelTests
{
    private sealed class FakeHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
    {
        private int _index;
        public List<(string Url, string? Authorization, JsonNode Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
                JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!));
            var (status, body) = responses[_index++];
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class RecordingExecutor(bool isError = false) : IChatToolExecutor
    {
        public List<(string Name, JsonElement Input)> Calls { get; } = [];

        public Task<ToolExecutionResult> ExecuteAsync(string toolName, JsonElement input, CancellationToken ct)
        {
            Calls.Add((toolName, input));
            return Task.FromResult(new ToolExecutionResult("Öneri #1 oluşturuldu", isError));
        }
    }

    private static AiOptions Options(string effort = "low") =>
        new() { Groq = new() { Model = "groq-test", ApiKey = "gsk_KEY" }, RetryDelayMs = 0, GroqReasoningEffort = effort };

    private static GroqChatModel Model(FakeHandler handler, AiOptions? options = null) =>
        new(new HttpClient(handler), options ?? Options(), NullLogger<GroqChatModel>.Instance);

    private static ChatTurnRequest Request() => new(
        "sistem", [new ChatHistoryItem(ChatRole.User, "önceki"), new ChatHistoryItem(ChatRole.Assistant, "cevap")],
        "proje aç", AiTools.All);

    private const string ToolCallResponse = """
        {"choices":[{"index":0,"finish_reason":"tool_calls","message":{"role":"assistant","content":null,
          "reasoning_content":"düşünce",
          "tool_calls":[{"id":"call_1","type":"function","function":{"name":"create_project",
            "arguments":"{\"name\":\"X\",\"startDate\":\"2026-11-01\",\"targetEndDate\":\"2027-01-01\"}"}}]}}],
         "usage":{"prompt_tokens":100,"completion_tokens":10,"total_tokens":150,"completion_tokens_details":{"reasoning_tokens":40}}}
        """;

    private const string TextResponse = """
        {"choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"Projeyi önerdim."}}],
         "usage":{"prompt_tokens":200,"completion_tokens":5,"total_tokens":205}}
        """;

    [Fact]
    public async Task Tool_call_is_executed_and_result_sent_back_with_call_id()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, ToolCallResponse), (HttpStatusCode.OK, TextResponse));
        var executor = new RecordingExecutor();

        var result = await Model(handler).CompleteTurnAsync(Request(), executor, CancellationToken.None);

        Assert.Equal("Projeyi önerdim.", result.Text.Trim());   // reasoning_content cevaba girmez
        Assert.Equal("groq-test", result.Model);
        Assert.Equal("create_project", executor.Calls.Single().Name);
        Assert.Equal("X", executor.Calls.Single().Input.GetProperty("name").GetString());
        // İki turun toplamı; akıl yürütme token'ları çıkışa dahil (150 − 100 = 50, 205 − 200 = 5).
        Assert.Equal(new ChatUsage(300, 55), result.Usage);

        var (url, authorization, first) = handler.Requests[0];
        Assert.Equal("https://api.groq.com/openai/v1/chat/completions", url);
        Assert.Equal("Bearer gsk_KEY", authorization);
        Assert.Equal("groq-test", first["model"]!.GetValue<string>());
        Assert.Equal("low", first["reasoning_effort"]!.GetValue<string>());
        Assert.Equal(8000, first["max_completion_tokens"]!.GetValue<int>());
        Assert.Equal(["system", "user", "assistant", "user"],
            first["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()));
        Assert.Equal("sistem", first["messages"]![0]!["content"]!.GetValue<string>());
        var tools = first["tools"]!.AsArray();
        Assert.Equal(AiTools.All.Count, tools.Count);
        Assert.All(tools, t => Assert.Equal("function", t!["type"]!.GetValue<string>()));
        Assert.Contains(tools, t => t!["function"]!["name"]!.GetValue<string>() == AiTools.CreateProject);

        var second = handler.Requests[1].Body["messages"]!.AsArray();
        Assert.Equal(6, second.Count);
        var assistant = second[4]!;
        Assert.Equal("assistant", assistant["role"]!.GetValue<string>());
        Assert.Null(assistant["content"]);
        Assert.Equal("call_1", assistant["tool_calls"]![0]!["id"]!.GetValue<string>());
        Assert.Null(assistant["reasoning_content"]);   // akıl yürütme metni geri gönderilmez
        var tool = second[5]!;
        Assert.Equal("tool", tool["role"]!.GetValue<string>());
        Assert.Equal("call_1", tool["tool_call_id"]!.GetValue<string>());
        Assert.Equal("Öneri #1 oluşturuldu", tool["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Tool_error_is_marked_and_bad_arguments_become_empty_object()
    {
        const string badArguments = """
            {"choices":[{"message":{"role":"assistant","content":"Bakıyorum.","tool_calls":[
              {"id":"c9","type":"function","function":{"name":"get_project_status","arguments":"{bozuk"}}]}}]}
            """;
        var handler = new FakeHandler((HttpStatusCode.OK, badArguments), (HttpStatusCode.OK, TextResponse));
        var executor = new RecordingExecutor(isError: true);

        var result = await Model(handler).CompleteTurnAsync(Request(), executor, CancellationToken.None);

        Assert.Equal(JsonValueKind.Object, executor.Calls.Single().Input.ValueKind);
        Assert.Empty(executor.Calls.Single().Input.EnumerateObject());
        var messages = handler.Requests[1].Body["messages"]!.AsArray();
        Assert.Equal("Bakıyorum.", messages[4]!["content"]!.GetValue<string>());
        Assert.Equal("HATA: Öneri #1 oluşturuldu", messages[5]!["content"]!.GetValue<string>());
        Assert.Equal("Bakıyorum.\nProjeyi önerdim.", result.Text.Trim().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Empty_reasoning_effort_is_not_sent()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, TextResponse));

        await Model(handler, Options(effort: "")).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);

        Assert.Null(handler.Requests.Single().Body["reasoning_effort"]);
    }

    private static ChatJsonRequest JsonRequest() => new(
        "yorum sistemi", "<analiz_verisi>{}</analiz_verisi>", AnalysisCommentSchema.Name, AnalysisCommentSchema.Schema);

    [Fact]
    public async Task Json_call_sends_strict_schema_without_tools_and_returns_content()
    {
        const string content = """{"summary":"İyi","keyFindings":[],"recommendedActions":[],"caveats":[]}""";
        var response = new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content } }),
            ["usage"] = JsonNode.Parse("""{"prompt_tokens":50,"completion_tokens":20,"completion_tokens_details":{"reasoning_tokens":30}}""")
        };
        var handler = new FakeHandler((HttpStatusCode.OK, response.ToJsonString()));

        var result = await Model(handler).CompleteJsonAsync(JsonRequest(), CancellationToken.None);

        Assert.Equal(content, result.Json);
        Assert.Equal("groq-test", result.Model);
        Assert.Equal(new ChatUsage(50, 50), result.Usage);   // total yoksa completion + reasoning
        Assert.NotNull(AnalysisCommentSchema.TryParse(result.Json, out _));

        var body = handler.Requests.Single().Body;
        Assert.Null(body["tools"]);
        Assert.Equal(["system", "user"], body["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()));
        var format = body["response_format"]!;
        Assert.Equal("json_schema", format["type"]!.GetValue<string>());
        Assert.Equal(AnalysisCommentSchema.Name, format["json_schema"]!["name"]!.GetValue<string>());
        Assert.True(format["json_schema"]!["strict"]!.GetValue<bool>());
        Assert.Equal(["summary", "keyFindings", "recommendedActions", "caveats"],
            format["json_schema"]!["schema"]!["required"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public async Task Json_call_with_empty_content_throws_friendly_exception()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":""}}]}"""));

        var ex = await Assert.ThrowsAsync<ChatModelException>(() => Model(handler).CompleteJsonAsync(JsonRequest(), CancellationToken.None));
        Assert.Equal(ChatModelMessages.EmptyJson, ex.Message);
    }

    [Fact]
    public async Task Temporary_overload_is_retried_and_persistent_overload_gives_friendly_message()
    {
        const string busy = """{"error":"Service temporarily unavailable"}""";
        var retried = new FakeHandler((HttpStatusCode.ServiceUnavailable, busy), (HttpStatusCode.OK, TextResponse));
        var result = await Model(retried).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None);
        Assert.Equal("Projeyi önerdim.", result.Text.Trim());
        Assert.Equal(2, retried.Requests.Count);

        var persistent = new FakeHandler((HttpStatusCode.TooManyRequests, busy), (HttpStatusCode.TooManyRequests, busy),
            (HttpStatusCode.TooManyRequests, busy));   // 1 deneme + 2 tekrar
        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            Model(persistent).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None));
        Assert.Contains("yoğun", ex.Message);
        Assert.Equal(3, persistent.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{}", "anahtarı geçersiz")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"Incorrect API key provided"}""", "anahtarı geçersiz")]
    [InlineData(HttpStatusCode.Forbidden, "{}", "kredi")]
    [InlineData(HttpStatusCode.NotFound, "{}", "'groq-test'")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"unknown parameter"}""", "kabul etmedi")]
    public async Task Http_errors_become_friendly_messages(HttpStatusCode status, string body, string expected)
    {
        var handler = new FakeHandler((status, body));

        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            Model(handler).CompleteTurnAsync(Request(), new RecordingExecutor(), CancellationToken.None));
        Assert.Contains(expected, ex.Message);
        Assert.Single(handler.Requests);   // kalıcı hata tekrar denenmez
    }

    [Fact]
    public void Usage_is_null_when_provider_does_not_report_it()
    {
        Assert.Null(OpenAiCompatibleChatModel.ReadUsage(JsonNode.Parse("""{"choices":[]}""")));
        Assert.Equal(new ChatUsage(10, 7), OpenAiCompatibleChatModel.ReadUsage(JsonNode.Parse(
            """{"usage":{"prompt_tokens":10,"completion_tokens":7}}""")));
    }

    [Fact]
    public void Provider_key_and_catalog_include_groq_only_with_key()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient<GroqChatModel>();
        services.AddScoped<GeminiChatModel>(_ => throw new InvalidOperationException("anahtarsız sağlayıcı çözülmemeli"));
        services.AddScoped<ClaudeChatModel>(_ => throw new InvalidOperationException("anahtarsız sağlayıcı çözülmemeli"));
        var options = Options();
        services.AddSingleton(options);
        using var provider = services.BuildServiceProvider();

        var catalog = new EvaluationModelCatalog(provider, options).GetProviders();

        var groq = Assert.Single(catalog, p => p.Name == AiOptions.GroqProvider);
        Assert.True(groq.IsAvailable);
        Assert.Equal("groq-test", groq.ModelName);
        Assert.Equal("Groq/groq-test", Assert.IsType<GroqChatModel>(groq.Model).ProviderKey);
        Assert.All(catalog.Where(p => p.Name != AiOptions.GroqProvider), p => Assert.False(p.IsAvailable));
        Assert.Equal(["Gemini", "Claude", "Groq", "Mock"], catalog.Select(p => p.Name));   // xAI Grok yok (D39)
    }
}

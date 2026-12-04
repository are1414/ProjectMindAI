using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectMind.Application.Ai;
using ProjectMind.Domain.Enums;
using ProjectMind.Infrastructure.Ai;

namespace ProjectMind.Tests.Unit;

/// <summary>Groq (groq.com) Chat Completions ve anahtar–sağlayıcı uyumu; gerçek ağa çıkılmaz.</summary>
public class GroqChatModelTests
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

    private sealed class Executor : IChatToolExecutor
    {
        public Task<ToolExecutionResult> ExecuteAsync(string toolName, JsonElement input, CancellationToken ct) =>
            Task.FromResult(new ToolExecutionResult("Öneri #1 oluşturuldu", false));
    }

    private static AiOptions Options(string? groqKey = "gsk_KEY") => new()
    {
        Groq = new() { Model = "openai/gpt-oss-120b", ApiKey = groqKey },
        RetryDelayMs = 0
    };

    private static ChatTurnRequest Request() => new("sistem", [], "proje aç", AiTools.All);

    private const string ToolCallResponse = """
        {"choices":[{"message":{"role":"assistant","content":null,"reasoning":"düşünce",
          "tool_calls":[{"id":"call_7","type":"function","function":{"name":"create_project","arguments":"{\"name\":\"X\"}"}}]},
          "finish_reason":"tool_calls"}],
         "usage":{"prompt_tokens":900,"completion_tokens":40,"total_tokens":940}}
        """;

    private const string TextResponse = """
        {"choices":[{"message":{"role":"assistant","content":"Tamam."},"finish_reason":"stop"}],
         "usage":{"prompt_tokens":1000,"completion_tokens":5,"total_tokens":1005}}
        """;

    [Fact]
    public async Task Groq_uses_its_own_endpoint_and_sends_tool_name_with_result()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, ToolCallResponse), (HttpStatusCode.OK, TextResponse));
        var model = new GroqChatModel(new HttpClient(handler), Options(), NullLogger<GroqChatModel>.Instance);

        var result = await model.CompleteTurnAsync(Request(), new Executor(), CancellationToken.None);

        Assert.Equal("Tamam.", result.Text.Trim());
        Assert.Equal("openai/gpt-oss-120b", result.Model);
        Assert.Equal("Groq/openai/gpt-oss-120b", model.ProviderKey);
        Assert.Equal(new ChatUsage(1900, 45), result.Usage);

        var (url, authorization, first) = handler.Requests[0];
        Assert.Equal("https://api.groq.com/openai/v1/chat/completions", url);
        Assert.Equal("Bearer gsk_KEY", authorization);
        Assert.Equal("low", first["reasoning_effort"]!.GetValue<string>());

        var tool = handler.Requests[1].Body["messages"]!.AsArray().Last()!;
        Assert.Equal("tool", tool["role"]!.GetValue<string>());
        Assert.Equal("call_7", tool["tool_call_id"]!.GetValue<string>());
        Assert.Equal("create_project", tool["name"]!.GetValue<string>());
        Assert.Null(handler.Requests[1].Body["messages"]![2]!["reasoning"]);   // akıl yürütme geri gönderilmez
    }

    [Fact]
    public async Task Claude_key_saved_under_groq_is_rejected_before_any_request()
    {
        var handler = new FakeHandler();
        var model = new GroqChatModel(new HttpClient(handler), Options(groqKey: "sk-ant-WRONGPLACE"), NullLogger<GroqChatModel>.Instance);

        var ex = await Assert.ThrowsAsync<ChatModelException>(() =>
            model.CompleteTurnAsync(Request(), new Executor(), CancellationToken.None));

        Assert.Contains("Claude anahtarı", ex.Message);
        Assert.Contains("Claude satırına taşı", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Too_large_request_gets_friendly_message()
    {
        var handler = new FakeHandler((HttpStatusCode.RequestEntityTooLarge,
            """{"error":{"message":"Request too large for model on tokens per minute (TPM)","type":"tokens"}}"""));
        var model = new GroqChatModel(new HttpClient(handler), Options(), NullLogger<GroqChatModel>.Instance);

        var ex = await Assert.ThrowsAsync<ChatModelException>(() => model.CompleteJsonAsync(
            new ChatJsonRequest("s", "u", AnalysisCommentSchema.Name, AnalysisCommentSchema.Schema), CancellationToken.None));

        Assert.Contains("dakikalık token", ex.Message);
        Assert.Contains("Log kayıtları", ex.Message);
    }

    [Theory]
    [InlineData("xai-abc", null)]   // xAI Grok desteklenmez (D39)
    [InlineData("gsk_abc", AiOptions.GroqProvider)]
    [InlineData(" sk-ant-abc", AiOptions.ClaudeProvider)]
    [InlineData("AIzaabc", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Key_prefix_identifies_provider(string? key, string? expected) =>
        Assert.Equal(expected, AiOptions.ProviderForKey(key));
}

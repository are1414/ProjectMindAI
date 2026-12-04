using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProjectMind.Domain.Entities;
using ProjectMind.Domain.Enums;
using ProjectMind.Infrastructure.Logging;

namespace ProjectMind.Tests.Unit;

/// <summary>Log kayıtları (D37): AI HTTP kaydedicisi, cevap özetleyici, veritabanı log sağlayıcısı ve kuyruk.</summary>
public class AppLoggingTests
{
    private sealed class Monitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private static AppLogQueue Queue(AppLogOptions? options = null) => new(new Monitor<AppLogOptions>(options ?? new AppLogOptions()));

    private static List<AppLog> Drain(AppLogQueue queue)
    {
        var entries = new List<AppLog>();
        while (queue.Reader.TryRead(out var entry))
            entries.Add(entry);
        return entries;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));
    }

    private static HttpClient Client(AppLogQueue queue, Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new AiHttpLogHandler(queue, TimeProvider.System) { InnerHandler = new StubHandler(respond) });

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json"), ReasonPhrase = status.ToString() };

    // ---- AI HTTP kaydedicisi ----

    [Fact]
    public async Task Gemini_quota_error_is_recorded_with_raw_body_and_caller_can_still_read_it()
    {
        const string body = """{"error":{"code":429,"message":"Resource has been exhausted","status":"RESOURCE_EXHAUSTED"}}""";
        var queue = Queue();
        using var client = Client(queue, _ => Json(HttpStatusCode.TooManyRequests, body));

        var response = await client.PostAsync(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-x-flash:generateContent?key=SECRET",
            JsonContent.Create(new { contents = "proje bağlamı" }));

        Assert.Equal(body, await response.Content.ReadAsStringAsync());   // sağlayıcı cevabı aynen okur
        var entry = Assert.Single(Drain(queue));
        Assert.Equal(AppLogKind.AiRequest, entry.Kind);
        Assert.Equal(AppLogLevel.Error, entry.Level);
        Assert.Equal("Gemini", entry.Provider);
        Assert.Equal("gemini-x-flash", entry.Model);
        Assert.Equal(429, entry.HttpStatus);
        Assert.Equal("POST /v1beta/models/gemini-x-flash:generateContent", entry.Source);   // sorgu (anahtar) yazılmaz
        Assert.Contains("429", entry.Message);
        Assert.Contains("RESOURCE_EXHAUSTED · Resource has been exhausted", entry.Message);
        Assert.Equal(body, entry.Detail);
        Assert.DoesNotContain("SECRET", entry.Source + entry.Message + entry.Detail);
        Assert.DoesNotContain("proje bağlamı", entry.Detail);   // istek gövdesi saklanmaz
    }

    [Fact]
    public async Task Successful_but_truncated_answer_is_a_warning_and_model_comes_from_request_body()
    {
        const string body = """{"model":"groq-x","choices":[{"message":{"role":"assistant","content":""},"finish_reason":"length"}]}""";
        var queue = Queue();
        using var client = Client(queue, _ => Json(HttpStatusCode.OK, body));

        await client.PostAsync("https://api.groq.com/openai/v1/chat/completions",
            JsonContent.Create(new { model = "openai/gpt-oss-120b", messages = Array.Empty<object>() }));

        var entry = Assert.Single(Drain(queue));
        Assert.Equal(AppLogLevel.Warning, entry.Level);
        Assert.Equal("Groq", entry.Provider);
        Assert.Equal("openai/gpt-oss-120b", entry.Model);
        Assert.Contains("bitiş: length · metin ve araç çağrısı yok", entry.Message);
    }

    [Fact]
    public async Task Connection_failure_is_recorded_and_rethrown()
    {
        var queue = Queue();
        using var client = Client(queue, _ => throw new HttpRequestException("DNS çözülemedi"));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.PostAsync("https://api.groq.com/openai/v1/chat/completions", JsonContent.Create(new { model = "openai/gpt-oss-120b" })));

        var entry = Assert.Single(Drain(queue));
        Assert.Equal(AppLogLevel.Error, entry.Level);
        Assert.Equal("Groq", entry.Provider);
        Assert.Equal("openai/gpt-oss-120b", entry.Model);
        Assert.Null(entry.HttpStatus);
        Assert.StartsWith("Bağlantı hatası: DNS çözülemedi", entry.Message);
        Assert.Contains("HttpRequestException", entry.Detail);
    }

    [Fact]
    public async Task Disabled_logging_records_nothing()
    {
        var queue = Queue(new AppLogOptions { Enabled = false });
        using var client = Client(queue, _ => Json(HttpStatusCode.OK, "{}"));

        await client.GetAsync("https://api.groq.com/openai/v1/models");

        Assert.Empty(Drain(queue));
    }

    // ---- Cevap özetleyici ----

    [Theory]
    [InlineData("Gemini", """{"candidates":[{"content":{"parts":[{"text":"x"}]},"finishReason":"STOP"}]}""", false, "bitiş: STOP · metin")]
    [InlineData("Gemini", """{"candidates":[{"content":{"parts":[{"functionCall":{"name":"a"}}]},"finishReason":"STOP"}]}""", false, "1 araç çağrısı")]
    [InlineData("Gemini", """{"candidates":[{"finishReason":"MAX_TOKENS"}]}""", true, "bitiş: MAX_TOKENS · metin ve araç çağrısı yok")]
    [InlineData("Gemini", """{"candidates":[{"content":{"parts":[{"text":"düşünce","thought":true}]},"finishReason":"STOP"}]}""", true, "metin ve araç çağrısı yok")]
    [InlineData("Gemini", """{"promptFeedback":{"blockReason":"SAFETY"}}""", true, "cevap yok: istek engellendi (SAFETY)")]
    [InlineData("Gemini", """{"models":[{},{}]}""", false, "model listesi: 2 model")]
    [InlineData("Claude", """{"model":"claude-x","stop_reason":"max_tokens","content":[]}""", true, "bitiş: max_tokens")]
    [InlineData("Claude", """{"stop_reason":"tool_use","content":[{"type":"text","text":"a"},{"type":"tool_use"}]}""", false, "metin + 1 araç çağrısı")]
    [InlineData("Groq", """{"choices":[{"message":{"content":"Tamam"},"finish_reason":"stop"}]}""", false, "bitiş: stop · metin")]
    [InlineData("Groq", """{"choices":[]}""", true, "cevap yok (choices boş)")]
    [InlineData("Groq", "<html>Bad gateway</html>", true, "JSON olmayan cevap")]
    public void Inspector_explains_successful_responses(string provider, string body, bool suspicious, string expected)
    {
        var summary = AiResponseInspector.Inspect(provider, 200, body);

        Assert.Equal(suspicious, summary.Suspicious);
        Assert.Contains(expected, summary.Summary);
    }

    [Theory]
    [InlineData("""{"error":{"message":"Invalid API Key","type":"invalid_request_error"}}""", "Hata: invalid_request_error · Invalid API Key")]
    [InlineData("""{"error":"Incorrect API key provided"}""", "Hata: Incorrect API key provided")]
    [InlineData("""{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""", "Hata: overloaded_error · Overloaded")]
    public void Inspector_extracts_error_message(string body, string expected)
    {
        var summary = AiResponseInspector.Inspect("Groq", 401, body);

        Assert.Equal(expected, summary.Summary);
        Assert.False(summary.Suspicious);   // hata seviyesini HTTP durumu belirler
    }

    // ---- Veritabanı log sağlayıcısı ----

    [Fact]
    public void Own_warnings_and_all_errors_are_queued_framework_warnings_are_not()
    {
        var queue = Queue();
        var options = new Monitor<AppLogOptions>(new AppLogOptions());
        using var provider = new DatabaseLoggerProvider(queue, options, TimeProvider.System);

        provider.CreateLogger("ProjectMind.Infrastructure.Ai.GroqChatModel").LogWarning("Araç turu sınırına ulaşıldı");
        provider.CreateLogger("ProjectMind.Application.Chat.ChatService").LogInformation("bilgi yazılmaz");
        provider.CreateLogger("Microsoft.AspNetCore.Hosting").LogWarning("framework uyarısı yazılmaz");
        provider.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command").LogError(new InvalidOperationException("bağlantı koptu"), "Komut başarısız");

        var entries = Drain(queue);
        Assert.Equal(2, entries.Count);
        Assert.Equal(AppLogKind.Application, entries[0].Kind);
        Assert.Equal(AppLogLevel.Warning, entries[0].Level);
        Assert.Equal("ProjectMind.Infrastructure.Ai.GroqChatModel", entries[0].Source);
        Assert.Equal("Araç turu sınırına ulaşıldı", entries[0].Message);
        Assert.Equal(AppLogLevel.Error, entries[1].Level);
        Assert.Contains("bağlantı koptu", entries[1].Detail);
    }

    [Fact]
    public async Task Writer_flow_is_suppressed_so_failed_log_writes_cannot_loop()
    {
        var queue = Queue();
        using var provider = new DatabaseLoggerProvider(queue, new Monitor<AppLogOptions>(new AppLogOptions()), TimeProvider.System);
        var logger = provider.CreateLogger("Microsoft.EntityFrameworkCore.Update");

        await Task.Run(async () =>
        {
            AppLogQueue.SuppressInCurrentFlow();
            await Task.Yield();
            logger.LogError("yazıcının kendi hatası");
        });
        logger.LogError("başka akıştaki hata");

        Assert.Equal("başka akıştaki hata", Assert.Single(Drain(queue)).Message);
    }

    [Fact]
    public void Long_detail_is_truncated_with_total_length_note()
    {
        var queue = Queue(new AppLogOptions { MaxDetailLength = 100 });

        queue.Write(new AppLog { Source = "s", Message = new string('m', 5000), Detail = new string('x', 1000) });

        var entry = Assert.Single(Drain(queue));
        Assert.Equal(100, entry.Detail!.Length);
        Assert.EndsWith("(kesildi, toplam 1000 karakter)", entry.Detail);
        Assert.Equal(AppLog.MessageMaxLength, entry.Message.Length);
    }
}

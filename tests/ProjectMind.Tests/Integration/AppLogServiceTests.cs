using ProjectMind.Application.Diagnostics;
using ProjectMind.Domain.Entities;
using ProjectMind.Domain.Enums;

namespace ProjectMind.Tests.Integration;

/// <summary>Log kayıtları sayfasının sorgusu (D37): filtreler, sıralama, sayfa, ayrıntı.</summary>
public class AppLogServiceTests : ServiceTestBase
{
    private const string QuotaBody = """{"error":{"code":429,"message":"Kota doldu: günlük sınır","status":"RESOURCE_EXHAUSTED"}}""";

    private async Task SeedAsync()
    {
        // Öğlen UTC: yerel saat dilimi ne olursa olsun aynı takvim gününde kalır.
        Db.AppLogs.AddRange(
            new AppLog
            {
                OccurredAt = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc), Kind = AppLogKind.AiRequest,
                Level = AppLogLevel.Error, Source = "POST /v1beta/models/gemini-x:generateContent", Provider = "Gemini",
                Model = "gemini-x", HttpStatus = 429, DurationMs = 300, Message = "429 Too Many Requests · 300 ms", Detail = QuotaBody
            },
            new AppLog
            {
                OccurredAt = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc), Kind = AppLogKind.AiRequest,
                Level = AppLogLevel.Information, Source = "POST /openai/v1/chat/completions", Provider = "Groq",
                Model = "openai/gpt-oss-120b", HttpStatus = 200, DurationMs = 900, Message = "200 OK · bitiş: stop · metin", Detail = "{}"
            },
            new AppLog
            {
                OccurredAt = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc), Kind = AppLogKind.Application,
                Level = AppLogLevel.Warning, Source = "ProjectMind.Infrastructure.Ai.GroqChatModel", Message = "Araç turu sınırına ulaşıldı"
            });
        await Db.SaveChangesAsync();
    }

    private AppLogService Service() => new(Db);

    private async Task<IReadOnlyList<string>> MessagesAsync(AppLogFilter filter) =>
        (await Service().SearchAsync(filter, CancellationToken.None)).Rows.Select(r => r.Message).ToList();

    [Fact]
    public async Task Filters_by_kind_level_provider_date_and_text()
    {
        await SeedAsync();

        var all = await Service().SearchAsync(new AppLogFilter(), CancellationToken.None);
        Assert.Equal(3, all.Total);
        Assert.Equal(["Araç turu sınırına ulaşıldı", "200 OK · bitiş: stop · metin", "429 Too Many Requests · 300 ms"],
            all.Rows.Select(r => r.Message));   // en yeni önce
        Assert.True(all.Rows[2].HasDetail);
        Assert.Equal(429, all.Rows[2].HttpStatus);

        Assert.Equal(2, (await MessagesAsync(new AppLogFilter(Kind: AppLogKind.AiRequest))).Count);
        Assert.Equal(["Araç turu sınırına ulaşıldı", "429 Too Many Requests · 300 ms"],
            await MessagesAsync(new AppLogFilter(MinLevel: AppLogLevel.Warning)));
        Assert.Equal(["429 Too Many Requests · 300 ms"], await MessagesAsync(new AppLogFilter(MinLevel: AppLogLevel.Error)));
        Assert.Equal(["200 OK · bitiş: stop · metin"], await MessagesAsync(new AppLogFilter(Provider: "Groq")));
        Assert.Equal(["429 Too Many Requests · 300 ms"], await MessagesAsync(new AppLogFilter(Search: "günlük sınır")));   // ham cevapta
        Assert.Equal(["200 OK · bitiş: stop · metin"], await MessagesAsync(new AppLogFilter(Search: "gpt-oss")));          // modelde
        Assert.Equal(["Araç turu sınırına ulaşıldı", "200 OK · bitiş: stop · metin"],
            await MessagesAsync(new AppLogFilter(From: new DateOnly(2026, 11, 21))));
        Assert.Equal(["200 OK · bitiş: stop · metin"],
            await MessagesAsync(new AppLogFilter(From: new DateOnly(2026, 11, 21), To: new DateOnly(2026, 11, 21))));
    }

    [Fact]
    public async Task Take_limits_rows_but_total_counts_all()
    {
        await SeedAsync();

        var page = await Service().SearchAsync(new AppLogFilter(Take: 1), CancellationToken.None);

        Assert.Equal(3, page.Total);
        Assert.Equal("Araç turu sınırına ulaşıldı", Assert.Single(page.Rows).Message);
    }

    [Fact]
    public async Task Detail_is_pretty_printed_json_with_turkish_characters()
    {
        await SeedAsync();
        var id = (await Service().SearchAsync(new AppLogFilter(Provider: "Gemini"), CancellationToken.None)).Rows.Single().Id;

        var detail = await Service().GetDetailAsync(id, CancellationToken.None);

        Assert.Contains("\"message\": \"Kota doldu: günlük sınır\"", detail);
        Assert.Contains("\n", detail);
        Assert.Null(await Service().GetDetailAsync(id + 1000, CancellationToken.None));
        Assert.Equal("düz metin", AppLogService.PrettyPrint("düz metin"));
        Assert.Equal("{bozuk", AppLogService.PrettyPrint("{bozuk"));
    }
}

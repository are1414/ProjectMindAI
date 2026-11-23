using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProjectMind.Application.Abstractions;
using ProjectMind.Domain.Enums;

namespace ProjectMind.Application.Diagnostics;

/// <summary>Log kayıtları sayfasının filtresi. Tarihler yerel gün; boş alan = filtre yok.</summary>
/// <param name="MinLevel">Bu seviye ve üstü (ör. Warning = uyarı + hata).</param>
/// <param name="Search">Mesaj, ayrıntı (ham cevap), kaynak ve model içinde arar.</param>
public sealed record AppLogFilter(
    AppLogKind? Kind = null,
    AppLogLevel? MinLevel = null,
    string? Provider = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Search = null,
    int Take = AppLogService.PageSize);

public sealed record AppLogRow(
    long Id,
    DateTime OccurredAtUtc,
    AppLogKind Kind,
    AppLogLevel Level,
    string Source,
    string Message,
    string? Provider,
    string? Model,
    int? HttpStatus,
    long? DurationMs,
    bool HasDetail);

/// <summary>Filtreye uyan kayıtların ilk <see cref="AppLogFilter.Take"/> tanesi (en yeni önce) ve toplam sayı.</summary>
public sealed record AppLogPage(IReadOnlyList<AppLogRow> Rows, int Total);

/// <summary>
/// Log kayıtlarını (D37) okur: filtreli liste ve tek kaydın ayrıntısı. Kayıtları yazan Infrastructure/Web katmanıdır;
/// bu servis yalnız okur. Ayrıntı (ham cevap, 50 bin karaktere kadar) listede taşınmaz, satır açılınca yüklenir.
/// </summary>
public sealed class AppLogService(IAppDbContext db)
{
    public const int PageSize = 100;
    public const int MaxTake = 2000;

    public async Task<AppLogPage> SearchAsync(AppLogFilter filter, CancellationToken ct)
    {
        var query = db.AppLogs.AsNoTracking();
        if (filter.Kind is { } kind)
            query = query.Where(l => l.Kind == kind);
        if (filter.MinLevel is { } level)
        {
            // Seviye metin olarak saklanır; "en az" karşılaştırması izin verilen değerler listesiyle yapılır.
            var levels = Enum.GetValues<AppLogLevel>().Where(l => l >= level).ToList();
            query = query.Where(l => levels.Contains(l.Level));
        }
        if (!string.IsNullOrWhiteSpace(filter.Provider))
            query = query.Where(l => l.Provider == filter.Provider);
        if (filter.From is { } from)
        {
            var fromUtc = ToUtc(from);
            query = query.Where(l => l.OccurredAt >= fromUtc);
        }
        if (filter.To is { } to)
        {
            var toUtc = ToUtc(to.AddDays(1));
            query = query.Where(l => l.OccurredAt < toUtc);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var text = filter.Search.Trim();
            query = query.Where(l => l.Message.Contains(text) || l.Source.Contains(text)
                                     || (l.Model != null && l.Model.Contains(text))
                                     || (l.Detail != null && l.Detail.Contains(text)));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(l => l.OccurredAt).ThenByDescending(l => l.Id)
            .Take(Math.Clamp(filter.Take, 1, MaxTake))
            .Select(l => new AppLogRow(l.Id, l.OccurredAt, l.Kind, l.Level, l.Source, l.Message, l.Provider, l.Model,
                l.HttpStatus, l.DurationMs, l.Detail != null))
            .ToListAsync(ct);
        return new AppLogPage(rows, total);
    }

    /// <summary>Kaydın ayrıntısı (ham cevap / istisna); JSON ise okunur biçimde girintilenir. Yoksa null.</summary>
    public async Task<string?> GetDetailAsync(long id, CancellationToken ct)
    {
        var detail = await db.AppLogs.AsNoTracking().Where(l => l.Id == id).Select(l => l.Detail).FirstOrDefaultAsync(ct);
        return detail is null ? null : PrettyPrint(detail);
    }

    /// <summary>Geçerli JSON'u girintili ve Türkçe karakterleri kaçışsız yazar; JSON değilse (ya da kesilmişse) aynen döner.</summary>
    public static string PrettyPrint(string text)
    {
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('['))
            return text;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return JsonSerializer.Serialize(doc.RootElement, PrettyOptions);
        }
        catch (JsonException)
        {
            return text;
        }
    }

    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Yerel günün başlangıcının UTC karşılığı (kayıt zamanları UTC).</summary>
    private static DateTime ToUtc(DateOnly localDay) =>
        TimeZoneInfo.ConvertTimeToUtc(localDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), TimeZoneInfo.Local);
}

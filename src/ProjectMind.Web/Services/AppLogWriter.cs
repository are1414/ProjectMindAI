using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProjectMind.Domain.Entities;
using ProjectMind.Infrastructure.Logging;
using ProjectMind.Infrastructure.Persistence;

namespace ProjectMind.Web.Services;

/// <summary>
/// Log kuyruğunu (<see cref="AppLogQueue"/>) arka planda veritabanına toplu yazar ve açılışta saklama süresi geçmiş
/// kayıtları siler (D37). Bu servisin kendi akışındaki loglar kuyruğa girmez (döngü olmasın). Yazma hatası (veritabanı
/// kapalı vb.) yalnız konsola uyarı olarak düşer: arka plan servisinden kaçan istisna uygulamayı durdurur, log yazıcısı
/// uygulamayı asla düşürmemeli.
/// </summary>
public sealed class AppLogWriter(
    AppLogQueue queue, IServiceScopeFactory scopes, IOptionsMonitor<AppLogOptions> options, TimeProvider time,
    ILogger<AppLogWriter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!queue.Enabled)
            return;
        AppLogQueue.SuppressInCurrentFlow();

        await DeleteExpiredAsync(stoppingToken);

        var batch = new List<AppLog>();
        try
        {
            while (await queue.Reader.WaitToReadAsync(stoppingToken))
            {
                while (batch.Count < Math.Max(1, options.CurrentValue.BatchSize) && queue.Reader.TryRead(out var entry))
                    batch.Add(entry);
                await SaveAsync(batch, stoppingToken);
                batch.Clear();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Kapanış: kuyrukta kalanları son bir kez yaz.
            while (queue.Reader.TryRead(out var entry))
                batch.Add(entry);
            await SaveAsync(batch, CancellationToken.None);
        }
    }

    private async Task SaveAsync(List<AppLog> batch, CancellationToken ct)
    {
        if (batch.Count == 0)
            return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AppLogs.AddRange(batch);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{Count} log kaydı veritabanına yazılamadı", batch.Count);
        }
    }

    private async Task DeleteExpiredAsync(CancellationToken ct)
    {
        var days = options.CurrentValue.RetentionDays;
        if (days <= 0)
            return;
        try
        {
            var cutoff = time.GetUtcNow().UtcDateTime.AddDays(-days);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var deleted = await db.AppLogs.Where(l => l.OccurredAt < cutoff).ExecuteDeleteAsync(ct);
            if (deleted > 0)
                logger.LogInformation("{Count} eski log kaydı silindi ({Days} günden eski)", deleted, days);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Eski log kayıtları silinemedi");
        }
    }
}

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProjectMind.Domain.Entities;
using ProjectMind.Domain.Enums;

namespace ProjectMind.Infrastructure.Logging;

/// <summary>
/// Uyarı ve hata loglarını veritabanına (AppLogs) yazan log sağlayıcısı (D37). Uygulamanın kendi kategorileri
/// (ProjectMind.*) <see cref="AppLogOptions.MinLevel"/>, diğerleri <see cref="AppLogOptions.FrameworkMinLevel"/>
/// seviyesinden itibaren yazılır. Kayıt kuyruğa eklenir; log çağrısı veritabanını beklemez.
/// </summary>
public sealed class DatabaseLoggerProvider(AppLogQueue queue, IOptionsMonitor<AppLogOptions> options, TimeProvider time)
    : ILoggerProvider
{
    public const string OwnCategoryPrefix = "ProjectMind";

    public ILogger CreateLogger(string categoryName) => new DatabaseLogger(categoryName, queue, options, time);

    public void Dispose()
    {
    }

    /// <summary>Kategori için yazılacak en düşük seviye.</summary>
    public static LogLevel Threshold(string category, AppLogOptions o) =>
        category.StartsWith(OwnCategoryPrefix, StringComparison.Ordinal) ? o.MinLevel : o.FrameworkMinLevel;

    public static AppLogLevel Map(LogLevel level) => level switch
    {
        >= LogLevel.Error => AppLogLevel.Error,
        LogLevel.Warning => AppLogLevel.Warning,
        _ => AppLogLevel.Information
    };

    private sealed class DatabaseLogger(
        string category, AppLogQueue queue, IOptionsMonitor<AppLogOptions> options, TimeProvider time) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && queue.Enabled && !AppLogQueue.IsSuppressed
            && logLevel >= Threshold(category, options.CurrentValue);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var message = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(message))
                message = exception?.Message ?? eventId.ToString();
            queue.Write(new AppLog
            {
                OccurredAt = time.GetUtcNow().UtcDateTime,
                Kind = AppLogKind.Application,
                Level = Map(logLevel),
                Source = category,
                Message = message,
                Detail = exception?.ToString()
            });
        }
    }
}

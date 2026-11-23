using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProjectMind.Application.Abstractions;
using ProjectMind.Application.Ai;
using ProjectMind.Application.Ml;
using ProjectMind.Infrastructure.Ai;
using ProjectMind.Infrastructure.Logging;
using ProjectMind.Infrastructure.Ml;
using ProjectMind.Infrastructure.Persistence;

namespace ProjectMind.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(connectionString));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddSingleton<IDelayLearner, MlNetDelayLearner>();
        services.AddSingleton<IDelayModelStore, FileDelayModelStore>();

        // Log kayıtları (D37): uyarı/hata logları ve AI sağlayıcılarına giden her HTTP isteği kuyruğa, oradan
        // veritabanına (yazıcı Web katmanında, arka plan servisi).
        services.AddOptions<AppLogOptions>();
        services.AddSingleton<AppLogQueue>();
        services.AddSingleton<ILoggerProvider, DatabaseLoggerProvider>();
        services.AddTransient<AiHttpLogHandler>();

        // Ayarlar sayfasından anahtar değişince yeniden başlatmadan geçerli olsun: her kapsamda güncel değer.
        services.AddScoped(sp => sp.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue);
        services.AddHttpClient<GeminiChatModel>(c => c.Timeout = TimeSpan.FromMinutes(2)).AddHttpMessageHandler<AiHttpLogHandler>();
        services.AddHttpClient<GrokChatModel>(c => c.Timeout = TimeSpan.FromMinutes(2)).AddHttpMessageHandler<AiHttpLogHandler>();
        services.AddHttpClient<GroqChatModel>(c => c.Timeout = TimeSpan.FromMinutes(2)).AddHttpMessageHandler<AiHttpLogHandler>();
        // Claude SDK'sı kendi zaman aşımını uygular; HttpClient'ınki sınırsız olmalı (SDK belgesi).
        services.AddHttpClient(ClaudeChatModel.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
            .AddHttpMessageHandler<AiHttpLogHandler>();
        services.AddScoped<ClaudeChatModel>();
        services.AddScoped<NotConfiguredChatModel>();
        services.AddScoped<Application.Evaluation.IEvaluationModelCatalog, Ai.EvaluationModelCatalog>();
        services.AddScoped<IChatModel>(sp =>
        {
            // Ölçüm koşucusu bu kapsam için sağlayıcıyı seçtiyse o kullanılır (D31).
            if (sp.GetRequiredService<Application.Evaluation.EvaluationRunContext>().ModelOverride is { } evaluationModel)
                return evaluationModel;
            // Seçili sağlayıcının anahtarı yoksa Mock (D8).
            return Resolve(sp, sp.GetRequiredService<AiOptions>().ActiveProvider())
                ?? sp.GetRequiredService<NotConfiguredChatModel>();
        });
        return services;
    }

    /// <summary>Sağlayıcı adına göre somut model; bilinmeyen ad ya da null için null.</summary>
    internal static IChatModel? Resolve(IServiceProvider sp, string? provider) => AiOptions.Canonical(provider) switch
    {
        AiOptions.GeminiProvider => sp.GetRequiredService<GeminiChatModel>(),
        AiOptions.ClaudeProvider => sp.GetRequiredService<ClaudeChatModel>(),
        AiOptions.GrokProvider => sp.GetRequiredService<GrokChatModel>(),
        AiOptions.GroqProvider => sp.GetRequiredService<GroqChatModel>(),
        _ => null
    };
}

using ProjectMind.Application.Ai;
using ProjectMind.Application.Evaluation;

namespace ProjectMind.Infrastructure.Ai;

/// <summary>
/// Sağlayıcı karşılaştırmasının adayları (D31): API anahtarı olan her sağlayıcı (seçili olup olmamasından bağımsız) somut
/// tipiyle döner; anahtarsız sağlayıcı ve Mock atlanır ve nedeni raporda yazılır.
/// </summary>
public sealed class EvaluationModelCatalog(IServiceProvider services, AiOptions options) : IEvaluationModelCatalog
{
    public const string MockName = "Mock";
    public const string NoKeyReason = "API anahtarı yok — atlandı.";
    public const string MockReason = "LLM değil (anahtarsız mod) — karşılaştırmaya alınmaz.";

    public IReadOnlyList<EvaluationProvider> GetProviders() =>
    [
        .. AiOptions.ProviderNames.Select(name =>
        {
            var provider = options.For(name)!;
            return string.IsNullOrWhiteSpace(provider.ApiKey)
                ? new EvaluationProvider(name, provider.Model, null, NoKeyReason)
                : new EvaluationProvider(name, provider.Model, DependencyInjection.Resolve(services, name));
        }),
        new EvaluationProvider(MockName, NotConfiguredChatModel.ModelName, null, MockReason)
    ];
}

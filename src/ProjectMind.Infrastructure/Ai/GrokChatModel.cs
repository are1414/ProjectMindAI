using Microsoft.Extensions.Logging;
using ProjectMind.Application.Ai;

namespace ProjectMind.Infrastructure.Ai;

/// <summary>
/// xAI Grok (Elon Musk'ın xAI şirketi; anahtar "xai-" ile başlar) — OpenAI uyumlu Chat Completions (D35).
/// Groq (groq.com) ile karıştırılmamalı: o <see cref="GroqChatModel"/>.
/// </summary>
public sealed class GrokChatModel(HttpClient http, AiOptions options, ILogger<GrokChatModel> logger)
    : OpenAiCompatibleChatModel(http, options, logger)
{
    public const string ApiBaseUrl = "https://api.x.ai/v1/";

    protected override string ProviderName => AiOptions.GrokProvider;
    protected override string DisplayName => "Grok (xAI)";
    protected override string BaseUrl => ApiBaseUrl;
    protected override ProviderOptions Settings => Options.Grok;
    protected override string? ReasoningEffort => Options.GrokReasoningEffort;
    protected override string ExampleModel => "grok-4.7";
}

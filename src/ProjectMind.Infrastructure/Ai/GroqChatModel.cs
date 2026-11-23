using Microsoft.Extensions.Logging;
using ProjectMind.Application.Ai;

namespace ProjectMind.Infrastructure.Ai;

/// <summary>
/// Groq (groq.com; anahtar "gsk_" ile başlar) — OpenAI uyumlu Chat Completions, <c>https://api.groq.com/openai/v1</c> (D38).
/// Varsayılan model <c>openai/gpt-oss-120b</c> (araç çağırma ve strict JSON şeması destekli). Groq örnekleri araç sonucu
/// mesajına fonksiyon adını da yazar. xAI Grok ile karıştırılmamalı: o <see cref="GrokChatModel"/>.
/// </summary>
public sealed class GroqChatModel(HttpClient http, AiOptions options, ILogger<GroqChatModel> logger)
    : OpenAiCompatibleChatModel(http, options, logger)
{
    public const string ApiBaseUrl = "https://api.groq.com/openai/v1/";

    protected override string ProviderName => AiOptions.GroqProvider;
    protected override string DisplayName => "Groq";
    protected override string BaseUrl => ApiBaseUrl;
    protected override ProviderOptions Settings => Options.Groq;
    protected override string? ReasoningEffort => Options.GroqReasoningEffort;
    protected override string ExampleModel => "openai/gpt-oss-120b";
    protected override bool ToolResultIncludesName => true;
}

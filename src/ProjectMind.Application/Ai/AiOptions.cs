namespace ProjectMind.Application.Ai;

/// <summary>
/// appsettings "AI" bölümü. API anahtarları repoya yazılmaz: git'e girmeyen appsettings.Local.json,
/// user-secrets veya ortam değişkeni (GEMINI_API_KEY / ANTHROPIC_API_KEY / XAI_API_KEY / GROQ_API_KEY) kullanılır.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "AI";
    public const string GeminiProvider = "Gemini";
    public const string ClaudeProvider = "Claude";
    public const string GrokProvider = "Grok";

    /// <summary>Groq (groq.com) — xAI Grok ile karıştırılmamalı.</summary>
    public const string GroqProvider = "Groq";

    /// <summary>Bilinen sağlayıcılar (Ayarlar sayfasındaki sıra).</summary>
    public static readonly IReadOnlyList<string> ProviderNames = [GeminiProvider, ClaudeProvider, GrokProvider, GroqProvider];

    /// <summary>"Gemini", "Claude", "Grok", "Groq" veya "Mock". Seçili sağlayıcının anahtarı yoksa Mock'a düşülür.</summary>
    public string Provider { get; set; } = GeminiProvider;
    public int MaxTokens { get; set; } = 8000;
    public int MaxToolRounds { get; set; } = 8;
    public int MaxHistoryMessages { get; set; } = 20;

    /// <summary>Sağlayıcı geçici olarak yoğunsa (503/500/504) kaç kez daha denensin. Kota hatası (429) tekrar denenmez.</summary>
    public int RetryCount { get; set; } = 2;

    /// <summary>İlk tekrar denemeden önceki bekleme; her denemede iki katına çıkar.</summary>
    public int RetryDelayMs { get; set; } = 1500;

    /// <summary>
    /// Ayarlı model yoğunsa ya da kotası dolduysa bu çağrı için sırayla (birer kez) denenecek en fazla yedek model sayısı
    /// (yalnız Gemini; yedekler hesaptaki model listesinden bulunur).
    /// </summary>
    public int MaxFallbackModels { get; set; } = 4;

    public ProviderOptions Gemini { get; set; } = new() { Model = "gemini-3.5-flash" };
    public ProviderOptions Claude { get; set; } = new() { Model = "claude-opus-5-5" };
    public ProviderOptions Grok { get; set; } = new() { Model = "grok-4.7" };
    public ProviderOptions Groq { get; set; } = new() { Model = "openai/gpt-oss-120b" };

    /// <summary>Eski yapı ("AI": { "ApiKey": "..." }) — seçili sağlayıcının anahtarı boşsa bu kullanılır.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Ayarların nereden okunduğuna dair teşhis (bağlanmadan değil, açılışta Web katmanı doldurur).</summary>
    public string? Diagnostics { get; set; }

    /// <summary>Claude'a özgü: düşünme derinliği (low/medium/high/max).</summary>
    public string ClaudeEffort { get; set; } = "low";

    /// <summary>
    /// Grok'a özgü: <c>reasoning_effort</c> (grok-4.7: low/medium/high/xhigh; xAI varsayılanı high). Boşsa gönderilmez —
    /// bu parametreyi desteklemeyen bir Grok modeli seçilirse boş bırakılmalı.
    /// </summary>
    public string GrokReasoningEffort { get; set; } = "low";

    /// <summary>
    /// Groq'a özgü: <c>reasoning_effort</c> (gpt-oss: low/medium/high; Groq varsayılanı medium). Boşsa gönderilmez —
    /// akıl yürütme ayarı olmayan bir Groq modeli (ör. Llama) seçilirse boş bırakılmalı, yoksa Groq 400 döner.
    /// </summary>
    public string GroqReasoningEffort { get; set; } = "low";

    /// <summary>Sağlayıcı adına (büyük/küçük harf duyarsız) göre ayar bölümü; bilinmeyen ad ya da Mock için null.</summary>
    public ProviderOptions? For(string? provider) => Canonical(provider) switch
    {
        GeminiProvider => Gemini,
        ClaudeProvider => Claude,
        GrokProvider => Grok,
        GroqProvider => Groq,
        _ => null
    };

    /// <summary>Adın <see cref="ProviderNames"/> içindeki yazımı ("grok" → "Grok"); bilinmiyorsa null.</summary>
    public static string? Canonical(string? provider) =>
        ProviderNames.FirstOrDefault(n => string.Equals(n, provider?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Ayar dosyasında anahtar yoksa bakılan standart ortam değişkeni.</summary>
    public static string? EnvironmentVariableFor(string provider) => Canonical(provider) switch
    {
        GeminiProvider => "GEMINI_API_KEY",
        ClaudeProvider => "ANTHROPIC_API_KEY",
        GrokProvider => "XAI_API_KEY",
        GroqProvider => "GROQ_API_KEY",
        _ => null
    };

    /// <summary>
    /// Anahtarın ön ekinden belli olan sağlayıcı: "xai-" Grok, "gsk_" Groq, "sk-ant-" Claude; tanınmazsa null.
    /// Ayarlar'da anahtarın yanlış sağlayıcıya kaydedilmesini yakalamak için (ör. Groq anahtarı Grok satırına).
    /// </summary>
    public static string? ProviderForKey(string? key)
    {
        var k = key?.Trim() ?? "";
        if (k.StartsWith("xai-", StringComparison.Ordinal)) return GrokProvider;
        if (k.StartsWith("gsk_", StringComparison.Ordinal)) return GroqProvider;
        if (k.StartsWith("sk-ant-", StringComparison.Ordinal)) return ClaudeProvider;
        return null;
    }

    /// <summary>Seçili sağlayıcı bilinen bir sağlayıcıysa ve anahtarı varsa onun adı; değilse null (Mock).</summary>
    public string? ActiveProvider()
    {
        var name = Canonical(Provider);
        return name is not null && !string.IsNullOrWhiteSpace(For(name)!.ApiKey) ? name : null;
    }
}

public sealed class ProviderOptions
{
    public string Model { get; set; } = "";
    public string? ApiKey { get; set; }
}

public static class AiOptionsExtensions
{
    /// <summary>Arayüzde gösterilecek etkin sağlayıcı/model ("Gemini · gemini-3.5-flash" ya da "Mock").</summary>
    public static string ActiveModelLabel(this AiOptions o) =>
        o.ActiveProvider() is { } name ? $"{name} · {o.For(name)!.Model}" : "Mock (API anahtarı okunamadı)";
}

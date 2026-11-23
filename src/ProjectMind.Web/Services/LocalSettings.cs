using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using ProjectMind.Application.Ai;

namespace ProjectMind.Web.Services;

/// <summary>Ayarlar sayfasındaki anahtar tablosunun bir satırı. Anahtarın kendisi yoktur, yalnız maskeli hali.</summary>
/// <param name="MaskedKey">"xai-…k3Fw (84 karakter)"; anahtar yoksa null.</param>
/// <param name="Source">Anahtarın okunduğu yer (dosya adı / ortam değişkeni); anahtar yoksa null.</param>
/// <param name="IsSelected">Ayarlarda seçili sağlayıcı (AI:Provider) bu mu?</param>
public sealed record ProviderKeyStatus(string Provider, string Model, string? MaskedKey, string? Source, bool IsSelected)
{
    public bool HasKey => MaskedKey is not null;

    /// <summary>Seçili ve anahtarı var: sohbet ve yorumlar bu sağlayıcıyla yapılır.</summary>
    public bool IsActive => IsSelected && HasKey;
}

/// <summary>
/// Git'e girmeyen kişisel ayar dosyası (appsettings.Local.json): okuma, teşhis ve Ayarlar sayfasından yazma.
/// Asıl konum proje klasörüdür; dosya sonradan oluşturulsa da değişiklik yeniden başlatmadan okunur.
/// </summary>
public static class LocalSettings
{
    public const string FileName = "appsettings.Local.json";

    private static readonly JsonDocumentOptions ParseOptions =
        new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string PrimaryPath(string contentRoot) => Path.Combine(contentRoot, FileName);

    /// <param name="binDirectory">Bin klasörü; verilmezse <see cref="AppContext.BaseDirectory"/>. Testler kendi
    /// klasörünü verir, çünkü Web SDK gerçek dosyayı test projesinin bin klasörüne de kopyalar.</param>
    private static IEnumerable<string> Candidates(string contentRoot, string? binDirectory) => new[]
        {
            PrimaryPath(contentRoot),                                              // src/ProjectMind.Web
            Path.GetFullPath(Path.Combine(contentRoot, "..", "..", FileName)),     // çözüm (repo) kökü
            Path.Combine(binDirectory ?? AppContext.BaseDirectory, FileName)       // bin klasörü
        }
        .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ayar dosyalarını yapılandırmaya ekler. Proje klasöründeki dosya yoksa da izlenir (sonradan oluşturulabilir).
    /// Proje klasöründeki dosya <b>en son</b> eklenir, yani önceliklidir: Ayarlar sayfası oraya yazar; bin klasöründeki
    /// derleme anı kopyası yeni kaydı ezmemeli.
    /// </summary>
    public static void Register(ConfigurationManager configuration, string contentRoot, string? binDirectory = null)
    {
        var primary = PrimaryPath(contentRoot);
        foreach (var path in Candidates(contentRoot, binDirectory).Reverse())
        {
            var exists = File.Exists(path);
            if ((exists && IsValidJson(path, out _)) || (!exists && path == primary))
                configuration.AddJsonFile(path, optional: true, reloadOnChange: true);
        }
    }

    /// <summary>Hangi dosyanın bulunduğunu/okunduğunu anlatan teşhis metni.</summary>
    public static string Inspect(string contentRoot, string? binDirectory = null)
    {
        var notes = new List<string>();
        foreach (var path in Candidates(contentRoot, binDirectory))
        {
            if (File.Exists(path))
                notes.Add(IsValidJson(path, out var error) ? $"Okundu: {path}" : $"'{path}' okunamadı, JSON hatası: {error}");
            else if (File.Exists(path + ".txt"))
                notes.Add($"'{path}.txt' bulundu: dosya adının sonundaki .txt silinmeli.");
        }

        if (notes.Count == 0)
            notes.Add($"{FileName} bulunamadı. Beklenen yer: {PrimaryPath(contentRoot)}");
        return string.Join("\n", notes);
    }

    /// <summary>
    /// Sağlayıcının anahtarını (ve verildiyse modelini) proje klasöründeki dosyaya yazar ve onu seçili sağlayıcı yapar.
    /// Dosyadaki diğer ayarlar — diğer sağlayıcıların anahtarları dahil — korunur.
    /// </summary>
    public static string Save(string contentRoot, string provider, string apiKey, string? model)
    {
        var name = KnownProvider(provider);
        var path = PrimaryPath(contentRoot);
        var root = Load(path);

        var ai = AiSection(root);
        ai["Provider"] = name;
        var section = ai[name] as JsonObject ?? new JsonObject();
        ai[name] = section;
        section["ApiKey"] = apiKey.Trim();
        if (!string.IsNullOrWhiteSpace(model))
            section["Model"] = model.Trim();

        Write(path, root);
        return path;
    }

    /// <summary>Yalnız seçili sağlayıcıyı (AI:Provider) değiştirir; anahtarlar ve diğer ayarlar olduğu gibi kalır.</summary>
    public static string SetActiveProvider(string contentRoot, string provider)
    {
        var name = KnownProvider(provider);
        var path = PrimaryPath(contentRoot);
        var root = Load(path);
        AiSection(root)["Provider"] = name;
        Write(path, root);
        return path;
    }

    /// <summary>Anahtarın kendisini göstermeden durumunu özetler (ör. "AIza…k3Fw (39 karakter)"); yoksa null.</summary>
    public static string? Mask(string? key) => string.IsNullOrWhiteSpace(key)
        ? null
        : $"{key[..Math.Min(4, key.Length)]}…{key[^Math.Min(4, key.Length)..]} ({key.Length} karakter)";

    /// <summary>Teşhis satırı: seçili sağlayıcı ve her sağlayıcının maskeli anahtarı.</summary>
    public static string Describe(AiOptions o) =>
        $"AI:Provider = {o.Provider} · " + string.Join(" · ", AiOptions.ProviderNames
            .Select(name => $"AI:{name}:ApiKey = {Mask(o.For(name)!.ApiKey) ?? "YOK"}"));

    /// <summary>
    /// Ayarlar sayfasındaki tablo: bilinen her sağlayıcı için anahtarın tanımlı olup olmadığı (maskeli), nereden okunduğu,
    /// model ve seçili olup olmadığı. Anahtarlar <paramref name="options"/>'tan (ortam değişkeni yedeği uygulanmış) okunur.
    /// </summary>
    /// <param name="environment">Ortam değişkeni okuyucu; verilmezse <see cref="Environment.GetEnvironmentVariable(string)"/>.</param>
    public static IReadOnlyList<ProviderKeyStatus> KeyStatuses(
        AiOptions options, IConfiguration configuration, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        var selected = AiOptions.Canonical(options.Provider);
        return AiOptions.ProviderNames.Select(name =>
        {
            var provider = options.For(name)!;
            var masked = Mask(provider.ApiKey);
            return new ProviderKeyStatus(name, provider.Model, masked,
                masked is null ? null : KeySource(name, selected, configuration, environment), name == selected);
        }).ToList();
    }

    /// <summary>
    /// Anahtarın kaynağı, Program.cs'teki okuma sırasıyla: yapılandırmada AI:{sağlayıcı}:ApiKey (en öncelikli kaynak),
    /// eski AI:ApiKey (yalnız seçili sağlayıcı), sonra standart ortam değişkeni.
    /// </summary>
    private static string KeySource(string provider, string? selected, IConfiguration configuration, Func<string, string?> environment)
    {
        var key = $"{AiOptions.SectionName}:{provider}:ApiKey";
        if (configuration is IConfigurationRoot root)
        {
            foreach (var source in root.Providers.Reverse())
            {
                if (source.TryGet(key, out var value) && !string.IsNullOrWhiteSpace(value))
                    return source switch
                    {
                        FileConfigurationProvider file => Path.GetFileName(file.Source.Path) ?? "ayar dosyası",
                        EnvironmentVariablesConfigurationProvider => $"ortam değişkeni AI__{provider}__ApiKey",
                        _ => "yapılandırma"
                    };
            }
        }

        if (provider == selected && !string.IsNullOrWhiteSpace(configuration[$"{AiOptions.SectionName}:ApiKey"]))
            return "eski AI:ApiKey ayarı";
        var variable = AiOptions.EnvironmentVariableFor(provider);
        return variable is not null && !string.IsNullOrWhiteSpace(environment(variable))
            ? $"ortam değişkeni {variable}"
            : "yapılandırma";
    }

    private static string KnownProvider(string provider) =>
        AiOptions.Canonical(provider) ?? throw new ArgumentException($"Bilinmeyen sağlayıcı: '{provider}'.", nameof(provider));

    private static JsonObject Load(string path) =>
        File.Exists(path) && IsValidJson(path, out _)
            ? JsonNode.Parse(File.ReadAllText(path), documentOptions: ParseOptions)?.AsObject() ?? new JsonObject()
            : new JsonObject();

    private static JsonObject AiSection(JsonObject root)
    {
        var ai = root[AiOptions.SectionName] as JsonObject ?? new JsonObject();
        root[AiOptions.SectionName] = ai;
        return ai;
    }

    private static void Write(string path, JsonObject root) =>
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    private static bool IsValidJson(string path, out string? error)
    {
        try
        {
            using var _ = JsonDocument.Parse(File.ReadAllText(path), ParseOptions);
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using ProjectMind.Application.Ai;
using ProjectMind.Web.Services;

namespace ProjectMind.Tests.Unit;

public class LocalSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pm-local-").FullName;

    // Web SDK gerçek appsettings.Local.json dosyasını test bin klasörüne de kopyalar; testler onu okumasın diye boş bir bin klasörü verilir.
    private string Bin => Path.Combine(_root, "bin");

    private string LocalFile => Path.Combine(_root, LocalSettings.FileName);

    [Fact]
    public void Reads_key_from_content_root_file()
    {
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Gemini", "Gemini": { "ApiKey": "AIzaTEST1234" } } }""");
        var config = new ConfigurationManager();

        LocalSettings.Register(config, _root, Bin);

        Assert.Equal("AIzaTEST1234", config["AI:Gemini:ApiKey"]);
        Assert.Contains("Okundu", LocalSettings.Inspect(_root, Bin));
    }

    [Fact]
    public void Saved_file_is_valid_keeps_other_settings_and_is_read_back()
    {
        File.WriteAllText(LocalFile, """{ "Other": 1, "AI": { "Gemini": { "Model": "x-model" } } }""");

        LocalSettings.Save(_root, AiOptions.GeminiProvider, "  AIzaNEWKEY  ", model: null);

        var json = JsonNode.Parse(File.ReadAllText(LocalFile))!;
        Assert.Equal(1, json["Other"]!.GetValue<int>());
        Assert.Equal("Gemini", json["AI"]!["Provider"]!.GetValue<string>());
        Assert.Equal("AIzaNEWKEY", json["AI"]!["Gemini"]!["ApiKey"]!.GetValue<string>());
        Assert.Equal("x-model", json["AI"]!["Gemini"]!["Model"]!.GetValue<string>());

        var config = new ConfigurationManager();
        LocalSettings.Register(config, _root, Bin);
        Assert.Equal("AIzaNEWKEY", config["AI:Gemini:ApiKey"]);
    }

    [Fact]
    public void Save_creates_file_when_missing()
    {
        LocalSettings.Save(_root, AiOptions.GeminiProvider, "AIzaFIRST", "gemini-test");

        Assert.Contains("gemini-test", File.ReadAllText(LocalFile));
    }

    [Fact]
    public void Reports_hidden_txt_extension_and_missing_file()
    {
        Assert.Contains("bulunamadı", LocalSettings.Inspect(_root, Bin));

        File.WriteAllText(LocalFile + ".txt", "{}");
        Assert.Contains(".txt silinmeli", LocalSettings.Inspect(_root, Bin));
    }

    [Fact]
    public void Reports_invalid_json_instead_of_crashing()
    {
        File.WriteAllText(LocalFile, """{ "AI": { "Gemini": { "ApiKey": "x" }  """);

        LocalSettings.Register(new ConfigurationManager(), _root, Bin);
        Assert.Contains("JSON hatası", LocalSettings.Inspect(_root, Bin));
    }

    [Fact]
    public void Describe_masks_the_key()
    {
        var text = LocalSettings.Describe(new AiOptions { Gemini = new() { ApiKey = "AIzaSECRETVALUE9876" } });

        Assert.Contains("AIza…9876", text);
        Assert.DoesNotContain("SECRET", text);
        Assert.Contains("AI:Groq:ApiKey = YOK", text);
        Assert.DoesNotContain("AI:Grok", text);   // xAI Grok kaldırıldı (D39)
    }

    [Fact]
    public void Saving_one_provider_keeps_other_keys_and_set_active_only_changes_provider()
    {
        LocalSettings.Save(_root, AiOptions.GeminiProvider, "AIzaGEMINI", model: null);
        LocalSettings.Save(_root, "groq", "gsk_GROQ", "groq-x");   // ad büyük/küçük harf duyarsız

        var json = JsonNode.Parse(File.ReadAllText(LocalFile))!["AI"]!;
        Assert.Equal("Groq", json["Provider"]!.GetValue<string>());
        Assert.Equal("AIzaGEMINI", json["Gemini"]!["ApiKey"]!.GetValue<string>());
        Assert.Equal("gsk_GROQ", json["Groq"]!["ApiKey"]!.GetValue<string>());
        Assert.Equal("groq-x", json["Groq"]!["Model"]!.GetValue<string>());

        LocalSettings.SetActiveProvider(_root, AiOptions.GeminiProvider);

        json = JsonNode.Parse(File.ReadAllText(LocalFile))!["AI"]!;
        Assert.Equal("Gemini", json["Provider"]!.GetValue<string>());
        Assert.Equal("gsk_GROQ", json["Groq"]!["ApiKey"]!.GetValue<string>());
        Assert.Throws<ArgumentException>(() => LocalSettings.SetActiveProvider(_root, "Mock"));
    }

    [Fact]
    public void Project_folder_file_wins_over_stale_bin_copy()
    {
        // Web SDK derlemede dosyayı bin'e kopyalar; Ayarlar sayfası ise proje klasöründekine yazar.
        Directory.CreateDirectory(Bin);
        File.WriteAllText(Path.Combine(Bin, LocalSettings.FileName),
            """{ "AI": { "Provider": "Gemini", "Gemini": { "ApiKey": "AIzaOLD" } } }""");
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Groq", "Groq": { "ApiKey": "gsk_NEW" } } }""");
        var config = new ConfigurationManager();

        LocalSettings.Register(config, _root, Bin);

        Assert.Equal("Groq", config["AI:Provider"]);
        Assert.Equal("gsk_NEW", config["AI:Groq:ApiKey"]);
        Assert.Equal("AIzaOLD", config["AI:Gemini:ApiKey"]);   // yalnız bin'de olan anahtar da okunur

        var options = new AiOptions { Provider = "Groq", Gemini = new() { ApiKey = "AIzaOLD" }, Groq = new() { ApiKey = "gsk_NEW" } };
        var statuses = LocalSettings.KeyStatuses(options, config, _ => null);
        Assert.Equal("appsettings.Local.json (bin klasöründeki derleme kopyası)", statuses.Single(s => s.Provider == "Gemini").Source);
        var groq = statuses.Single(s => s.Provider == "Groq");
        Assert.Equal(LocalSettings.FileName, groq.Source);
        Assert.Equal(LocalFile, groq.SourcePath);
    }

    [Fact]
    public void Key_statuses_list_every_provider_masked_with_source_and_selection()
    {
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Groq", "Groq": { "ApiKey": "gsk_SECRETGROQ1234" } } }""");
        var config = new ConfigurationManager();
        LocalSettings.Register(config, _root, Bin);
        var options = new AiOptions
        {
            Provider = "groq",
            Gemini = new() { Model = "g", ApiKey = "AIzaFROMENV5678" },   // Program.cs ortam değişkeni yedeğini uygulamış
            Claude = new() { Model = "c" },
            Groq = new() { Model = "openai/gpt-oss-120b", ApiKey = config["AI:Groq:ApiKey"] }
        };

        var statuses = LocalSettings.KeyStatuses(options, config,
            name => name == "GEMINI_API_KEY" ? "AIzaFROMENV5678" : null);

        Assert.Equal(["Gemini", "Claude", "Groq"], statuses.Select(s => s.Provider));   // xAI Grok yok (D39)
        var groq = statuses[2];
        Assert.Equal("gsk_…1234 (18 karakter)", groq.MaskedKey);
        Assert.Equal(LocalSettings.FileName, groq.Source);
        Assert.True(groq.IsActive);
        Assert.Equal("openai/gpt-oss-120b", groq.Model);

        var gemini = statuses[0];
        Assert.Equal("ortam değişkeni GEMINI_API_KEY", gemini.Source);
        Assert.False(gemini.IsSelected);

        var claude = statuses[1];
        Assert.False(claude.HasKey);
        Assert.Null(claude.Source);
        Assert.False(claude.IsActive);
        Assert.DoesNotContain(statuses, s => s.MaskedKey?.Contains("SECRET") == true);
    }

    [Fact]
    public void Selected_provider_without_key_is_not_active()
    {
        var statuses = LocalSettings.KeyStatuses(new AiOptions { Provider = "Claude" }, new ConfigurationManager(), _ => null);

        var claude = Assert.Single(statuses, s => s.IsSelected);
        Assert.Equal("Claude", claude.Provider);
        Assert.False(claude.IsActive);
        Assert.Equal("Mock (API anahtarı okunamadı)", new AiOptions { Provider = "Claude" }.ActiveModelLabel());
        Assert.Equal("Groq · openai/gpt-oss-120b",
            new AiOptions { Provider = "GROQ", Groq = new() { Model = "openai/gpt-oss-120b", ApiKey = "k" } }.ActiveModelLabel());
        // Kaldırılan sağlayıcı (xAI Grok, D39) seçili kalmışsa Mock'a düşülür.
        Assert.Equal("Mock (API anahtarı okunamadı)", new AiOptions { Provider = "Grok" }.ActiveModelLabel());
    }

    [Fact]
    public void Claude_key_saved_under_groq_is_flagged_and_can_be_moved()
    {
        File.WriteAllText(LocalFile,
            """{ "AI": { "Provider": "Groq", "Gemini": { "ApiKey": "AIzaG" }, "Groq": { "ApiKey": "sk-ant-CLAUDEKEY1234" } } }""");
        var options = new AiOptions { Provider = "Groq", Gemini = new() { ApiKey = "AIzaG" }, Groq = new() { ApiKey = "sk-ant-CLAUDEKEY1234" } };

        var groq = LocalSettings.KeyStatuses(options, new ConfigurationManager(), _ => null).Single(s => s.Provider == "Groq");
        Assert.Equal("Claude", groq.KeyOwner);

        LocalSettings.MoveKey(_root, "Groq", "Claude");

        var ai = JsonNode.Parse(File.ReadAllText(LocalFile))!["AI"]!;
        Assert.Equal("Claude", ai["Provider"]!.GetValue<string>());           // seçili sağlayıcı da taşındı
        Assert.Equal("sk-ant-CLAUDEKEY1234", ai["Claude"]!["ApiKey"]!.GetValue<string>());
        Assert.Equal("", ai["Groq"]!["ApiKey"]!.GetValue<string>());   // boş metin eski kopyaları da ezer
        Assert.Equal("AIzaG", ai["Gemini"]!["ApiKey"]!.GetValue<string>());  // diğer anahtarlar korunur
        Assert.Throws<InvalidOperationException>(() => LocalSettings.MoveKey(_root, "Groq", "Claude"));   // artık yok
    }

    [Fact]
    public void Moved_key_no_longer_appears_even_if_a_stale_bin_copy_still_has_it()
    {
        Directory.CreateDirectory(Bin);
        File.WriteAllText(Path.Combine(Bin, LocalSettings.FileName), """{ "AI": { "Groq": { "ApiKey": "sk-ant-STALECOPY" } } }""");
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Groq", "Groq": { "ApiKey": "sk-ant-STALECOPY" } } }""");

        LocalSettings.MoveKey(_root, "Groq", "Claude");
        var config = new ConfigurationManager();
        LocalSettings.Register(config, _root, Bin);

        Assert.Equal("", config["AI:Groq:ApiKey"]);            // proje dosyasındaki boş metin bin kopyasını ezer
        Assert.Equal("sk-ant-STALECOPY", config["AI:Claude:ApiKey"]);
        Assert.Equal("Claude", config["AI:Provider"]);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }
}

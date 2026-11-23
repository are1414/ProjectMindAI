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
        Assert.Contains("AI:Grok:ApiKey = YOK", text);
    }

    [Fact]
    public void Saving_one_provider_keeps_other_keys_and_set_active_only_changes_provider()
    {
        LocalSettings.Save(_root, AiOptions.GeminiProvider, "AIzaGEMINI", model: null);
        LocalSettings.Save(_root, "grok", "xai-GROK", "grok-x");   // ad büyük/küçük harf duyarsız

        var json = JsonNode.Parse(File.ReadAllText(LocalFile))!["AI"]!;
        Assert.Equal("Grok", json["Provider"]!.GetValue<string>());
        Assert.Equal("AIzaGEMINI", json["Gemini"]!["ApiKey"]!.GetValue<string>());
        Assert.Equal("xai-GROK", json["Grok"]!["ApiKey"]!.GetValue<string>());
        Assert.Equal("grok-x", json["Grok"]!["Model"]!.GetValue<string>());

        LocalSettings.SetActiveProvider(_root, AiOptions.GeminiProvider);

        json = JsonNode.Parse(File.ReadAllText(LocalFile))!["AI"]!;
        Assert.Equal("Gemini", json["Provider"]!.GetValue<string>());
        Assert.Equal("xai-GROK", json["Grok"]!["ApiKey"]!.GetValue<string>());
        Assert.Throws<ArgumentException>(() => LocalSettings.SetActiveProvider(_root, "Mock"));
    }

    [Fact]
    public void Project_folder_file_wins_over_stale_bin_copy()
    {
        // Web SDK derlemede dosyayı bin'e kopyalar; Ayarlar sayfası ise proje klasöründekine yazar.
        Directory.CreateDirectory(Bin);
        File.WriteAllText(Path.Combine(Bin, LocalSettings.FileName),
            """{ "AI": { "Provider": "Gemini", "Gemini": { "ApiKey": "AIzaOLD" } } }""");
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Grok", "Grok": { "ApiKey": "xai-NEW" } } }""");
        var config = new ConfigurationManager();

        LocalSettings.Register(config, _root, Bin);

        Assert.Equal("Grok", config["AI:Provider"]);
        Assert.Equal("xai-NEW", config["AI:Grok:ApiKey"]);
        Assert.Equal("AIzaOLD", config["AI:Gemini:ApiKey"]);   // yalnız bin'de olan anahtar da okunur

        var options = new AiOptions { Provider = "Grok", Gemini = new() { ApiKey = "AIzaOLD" }, Grok = new() { ApiKey = "xai-NEW" } };
        var statuses = LocalSettings.KeyStatuses(options, config, _ => null);
        Assert.Equal("appsettings.Local.json (bin klasöründeki derleme kopyası)", statuses.Single(s => s.Provider == "Gemini").Source);
        var grok = statuses.Single(s => s.Provider == "Grok");
        Assert.Equal(LocalSettings.FileName, grok.Source);
        Assert.Equal(LocalFile, grok.SourcePath);
    }

    [Fact]
    public void Key_statuses_list_every_provider_masked_with_source_and_selection()
    {
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Grok", "Grok": { "ApiKey": "xai-SECRETGROK1234" } } }""");
        var config = new ConfigurationManager();
        LocalSettings.Register(config, _root, Bin);
        var options = new AiOptions
        {
            Provider = "grok",
            Gemini = new() { Model = "g", ApiKey = "AIzaFROMENV5678" },   // Program.cs ortam değişkeni yedeğini uygulamış
            Claude = new() { Model = "c" },
            Grok = new() { Model = "grok-4.7", ApiKey = config["AI:Grok:ApiKey"] }
        };

        var statuses = LocalSettings.KeyStatuses(options, config,
            name => name == "GEMINI_API_KEY" ? "AIzaFROMENV5678" : null);

        Assert.Equal(["Gemini", "Claude", "Grok", "Groq"], statuses.Select(s => s.Provider));
        var grok = statuses[2];
        Assert.Equal("xai-…1234 (18 karakter)", grok.MaskedKey);
        Assert.Equal(LocalSettings.FileName, grok.Source);
        Assert.True(grok.IsActive);
        Assert.Equal("grok-4.7", grok.Model);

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
        Assert.Equal("Grok · grok-4.7", new AiOptions { Provider = "GROK", Grok = new() { Model = "grok-4.7", ApiKey = "k" } }.ActiveModelLabel());
    }

    [Fact]
    public void Groq_key_saved_under_xai_grok_is_flagged_and_can_be_moved()
    {
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Grok", "Gemini": { "ApiKey": "AIzaG" }, "Grok": { "ApiKey": "gsk_GROQKEY1234" } } }""");
        var options = new AiOptions { Provider = "Grok", Gemini = new() { ApiKey = "AIzaG" }, Grok = new() { ApiKey = "gsk_GROQKEY1234" } };

        var grok = LocalSettings.KeyStatuses(options, new ConfigurationManager(), _ => null).Single(s => s.Provider == "Grok");
        Assert.Equal("Groq", grok.KeyOwner);

        LocalSettings.MoveKey(_root, "Grok", "Groq");

        var ai = JsonNode.Parse(File.ReadAllText(LocalFile))!["AI"]!;
        Assert.Equal("Groq", ai["Provider"]!.GetValue<string>());           // seçili sağlayıcı da taşındı
        Assert.Equal("gsk_GROQKEY1234", ai["Groq"]!["ApiKey"]!.GetValue<string>());
        Assert.Equal("", ai["Grok"]!["ApiKey"]!.GetValue<string>());   // boş metin eski kopyaları da ezer
        Assert.Equal("AIzaG", ai["Gemini"]!["ApiKey"]!.GetValue<string>());  // diğer anahtarlar korunur
        Assert.Throws<InvalidOperationException>(() => LocalSettings.MoveKey(_root, "Grok", "Groq"));   // artık yok
    }

    [Fact]
    public void Moved_key_no_longer_appears_even_if_a_stale_bin_copy_still_has_it()
    {
        Directory.CreateDirectory(Bin);
        File.WriteAllText(Path.Combine(Bin, LocalSettings.FileName), """{ "AI": { "Grok": { "ApiKey": "gsk_STALECOPY" } } }""");
        File.WriteAllText(LocalFile, """{ "AI": { "Provider": "Grok", "Grok": { "ApiKey": "gsk_STALECOPY" } } }""");

        LocalSettings.MoveKey(_root, "Grok", "Groq");
        var config = new ConfigurationManager();
        LocalSettings.Register(config, _root, Bin);

        Assert.Equal("", config["AI:Grok:ApiKey"]);            // proje dosyasındaki boş metin bin kopyasını ezer
        Assert.Equal("gsk_STALECOPY", config["AI:Groq:ApiKey"]);
        Assert.Equal("Groq", config["AI:Provider"]);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }
}

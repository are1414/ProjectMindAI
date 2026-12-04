# İlerleme Günlüğü

Her oturum sonunda en üste yeni kayıt eklenir. Format: yapılanlar · varsayımlar · bilinen sorunlar · sıradaki adım.

---

## 2026-11-23 (34) — xAI Grok kaldırıldı; AI ajanları commit atmıyor

Kapsam: Kullanıcı istekleri. (1) "xAI Grok kaldır, son eklediğimiz (Groq) doğru çalışıyor." (2) "Otomatik commit atmayı
kaldır, ben commit atacağım." Aktif faz (Faz 9) dışında, PLAN'a ayrı madde. Karar: D39 (D35 ve D38'in Grok kısımları
üstü çizildi).

- **Grok kaldırıldı**:
  - `GrokChatModel` silindi. `AiOptions`'tan `GrokProvider`, `Grok` bölümü, `GrokReasoningEffort`, `XAI_API_KEY` ve
    `xai-` ön eki tanıma çıkarıldı.
  - DI kaydı, log eşlemesi (`api.x.ai`), cevap özetleyici, Ayarlar sayfası (satır, bağlantı, görünen ad),
    `appsettings.json` ve kod açıklamaları güncellendi.
  - Ortak `OpenAiCompatibleChatModel` tabanı kaldı; Groq kullanıyor.
- **Testler**:
  - Grok üzerinden yazılmış taban testleri `OpenAiCompatibleChatModelTests` adıyla Groq'a çevrildi (araç döngüsü, JSON
    şeması, tekrar deneme, hata mesajları, katalog).
  - Anahtar sahibi ve "satırına taşı" testleri, Groq satırına kaydedilmiş Claude anahtarıyla yeniden kuruldu.
  - LocalSettings ve log testleri Groq örneğine geçti.
  - Grok'a özgü 1 test silindi. "Grok seçili kalmışsa Mock'a düşer" kontrolü eklendi.
- **Commit kuralı**:
  - CLAUDE.md §5'te "commit edildi" maddesi "commit atılmadı; commit'i kullanıcı atar" oldu. §6 raporuna "önerilen
    commit mesajı" eklendi.
  - `pm-developer` ajanından ve `ekip-turu` becerisinden commit/push adımları çıkarıldı.
  - `.claude/settings.local.json`'dan `Bash(git commit *)` izni kaldırıldı; commit denemesi artık onay ister.
  - Paralel çalışan oturum da bilgilendirildi.
- **Test**: `dotnet build` 0 uyarı / 0 hata, `dotnet test` 401/401 yeşil (önceden 402; Grok'a özgü 1 test silindi).
- **Paket / DB**: yeni paket yok, şema ve migration değişmedi.

**Varsayımlar**:
- "Son eklediğimiz" = Groq.
- Kullanıcının `appsettings.Local.json` dosyasındaki eski `Grok` bölümüne dokunulmadı; uygulama onu yok sayar.

**Bilinen sorunlar**:
- `"Provider": "Grok"` kalmış eski bir ayar dosyası Mock'a düşer. Bu kullanıcıda Groq seçili.
- Groq satırına bir `xai-` anahtarı girilirse artık önceden yakalanmaz; Groq "anahtar geçersiz" der.

**Sıradaki adım**: Değişiklikleri kullanıcının commit etmesi; uygulamayı yeniden başlatıp Ayarlar'ı kontrol etmek.

---

## 2026-11-23 (33) — Log kayıtları sayfası ve Groq sağlayıcısı

Kapsam: Kullanıcı istekleri. (1) "Log tablosu aç, gelen hataları ve AI'dan gelen cevabı yaz, neden cevap dönmediğini
görelim; uygulama içinde filtreli sayfa olsun." (2) Groq hızlı başlangıç kodu ile "Bağlantı yöntemin doğru mu? Anahtarı doğru
yazdım ama erişmiyor." Aktif faz (Faz 9) dışında, PLAN'a ayrı maddeler. Kararlar: D37 (loglar), D38 (Groq).

- **Teşhis (2)**: Ayarlar'daki "Grok" satırında kayıtlı anahtar `gsk_` ile başlıyordu (yalnız ilk 4 karakter ve uzunluk
  okundu), yani **Groq** (groq.com) anahtarıydı; eklenen sağlayıcı ise xAI **Grok**'tu (`api.x.ai`). İstekler Groq anahtarıyla
  xAI'ye gittiği için reddediliyordu. Kod hatası değil, ad karışıklığı.
- **Doğrulama (uydurmamak için)**: Groq dokümanı okundu (console.groq.com/docs: overview, models, rate-limits,
  structured-outputs, tool-use, reasoning, errors, api-reference, deprecations).
  - Uç nokta `https://api.groq.com/openai/v1/chat/completions`, kimlik doğrulama Bearer.
  - Production modeller: `openai/gpt-oss-120b`, `openai/gpt-oss-20b`. Llama 3.x için kapatma tarihi geçmiş görünüyor.
  - Strict JSON şeması gpt-oss'ta destekleniyor: tüm alanlar `required`, `additionalProperties: false`. Bizim iki şema uyuyor.
  - Structured output araçlarla birlikte kullanılamıyor (bizim JSON çağrısı zaten araçsız).
  - `reasoning_effort` gpt-oss'ta low/medium/high; desteklenmeyen değerde 400.
  - Araç sonucu örneklerinde `name` var. gpt-oss için "paralel araç çağrısı yok".
  - Ücretsiz katman TPM: tabloda 8K, model sayfasında 250K (çelişkili).
  - Claude SDK'sının `HttpClient` özelliği paket XML belgesinden doğrulandı.
- **Domain / DB**: `AppLog` varlığı, `AppLogKind` ve `AppLogLevel` enum'ları (metin), migration `AddAppLogs` (yalnız yeni
  tablo + 2 indeks).
- **Infrastructure / Logging**:
  - `AppLogOptions` (`AppLog` bölümü), `AppLogQueue` (sınırlı kanal, kesme, AsyncLocal bastırma).
  - `DatabaseLoggerProvider` (ProjectMind.* ≥ Warning, diğerleri ≥ Error).
  - `AiHttpLogHandler` (DelegatingHandler; Gemini/Grok/Groq typed client'larına ve Claude'un adlandırılmış istemcisine).
  - `AiResponseInspector` ("bitiş: MAX_TOKENS · metin ve araç çağrısı yok", "Hata: RESOURCE_EXHAUSTED · …").
- **Infrastructure / Ai**:
  - `OpenAiCompatibleChatModel` tabanı; `GrokChatModel` ve yeni `GroqChatModel` ince alt sınıflar.
  - Anahtar sahibi kontrolü: yanlış sağlayıcıdaki anahtarla istek gönderilmez.
  - 413 ve `tool_use_failed` mesajları.
  - `ClaudeChatModel` SDK'ya adlandırılmış `HttpClient` verir.
  - DI: Groq kaydı; `EvaluationModelCatalog` sağlayıcı listesinden Groq'u kendiliğinden alır.
- **Application**: `AppLogService` (filtre, en az seviye, yerel gün → UTC, sayfa, ayrıntı + JSON girintileme),
  `AiOptions`: `GroqProvider`, `Groq` (`openai/gpt-oss-120b`), `GroqReasoningEffort`, `ProviderForKey`, `GROQ_API_KEY`.
- **Web**:
  - `AppLogWriter` (BackgroundService) ve Program.cs kaydı.
  - **`/logs` sayfası** ve kenar çubuğunda **🧾 Log kayıtları**.
  - Ayarlar:
    - Groq satırı ve bağlantısı (console.groq.com/keys).
    - Uyumsuz anahtar için uyarı, "Seçili, anahtar uyumsuz" durumu ve **"… satırına taşı"**. Kaydederken ön ek kontrolü
      sağlayıcıyı düzeltir.
    - Üstte uyumsuzluk uyarısı; uyumsuz satır yeşil (etkin) gösterilmez.
    - Kaynak sütunu bin kopyasını ayırır, tam yol ipucunda. Sayfa genişliği 720 → 880 px.
- **Bulunan ve düzeltilen hatalar (canlı denemede)**:
  - İlk taşıma sürümü alanı siliyordu. Proje klasöründeki dosyada alan kalmayınca bin klasöründeki **derleme kopyası**
    (gerçek dosyanın build anındaki hali) aynı anahtarı yeniden getiriyor ve satır "taşınmamış" görünüyordu. Artık boş
    metin yazılıyor (üst öncelikli boş değer alttaki kopyayı ezer); test eklendi.
  - Kaynak tespiti, en öncelikli kaynak boş yazmışken alttaki kopyayı kaynak gösterebiliyordu; düzeltildi.
  - HTTP kaydedici `api.groq.com`'u, cevap özetleyici Groq'un OpenAI biçimli cevabını tanımıyordu; testler yakaladı.
- **Testler (+36; toplam 402, diğer oturumun aynı gün eklediği 14 test dahil)**:
  - `AppLoggingTests`: kaydedici (ham cevap ve anahtar/sorgu/istek gövdesinin yazılmaması, model kaynağı, bağlantı
    hatası, kapalıyken kayıt yok), özetleyici (11 + 3 durum), log sağlayıcısı eşikleri ve bastırma, kesme.
  - `AppLogServiceTests`: filtreler, sayfa, ayrıntı biçimi.
  - `GroqChatModelTests`: uç nokta, `name`, anahtar sahibi kontrolü (istek gitmez), 413 mesajı, ön ek tablosu.
  - `LocalSettingsTests`: taşıma, uyumsuzluk, bin kopyası etiketi, taşınan anahtarın eski kopyadan geri gelmemesi.
  - `GrokChatModelTests` / katalog listeleri Groq'la güncellendi.
- **Test**: `dotnet build` 0 uyarı / 0 hata, `dotnet test` 402/402 yeşil (ayrı `--artifacts-path`).
- **Canlı deneme** (gerçek veritabanına dokunulmadı): ayrı `ProjectMindAIDb_LogTest` veritabanı (`ConnectionStrings__Default`)
  ve geçici klasörde sahte anahtarlar (Grok satırında `gsk_…`); 5203 portu, headless Edge. Deneme sonunda test
  veritabanı silindi.
  - Ayarlar uyumsuzluğu gösterdi. Sohbet mesajı istek göndermeden açıklayıcı hata verdi, uyarı logu yazıldı.
  - "Groq satırına taşı" sonrası Groq "Kullanılıyor" oldu. Bin kopyasında gerçek anahtar dururken Grok satırı "Tanımlı
    değil" oldu (düzeltmeden sonra).
  - Sahte anahtarlı Groq isteği (projesiz boş sohbet, yalnız sistem istemi) sayfada şöyle göründü:
    `401 Unauthorized · 348 ms · Hata: invalid_request_error · Invalid API Key`. Ham cevap girintili JSON olarak açıldı,
    uygulama hatası satırı da yazıldı.
- **Ölçüm**: sohbet isteği başına sabit yük ≈ 13 800 karakter (sistem istemi 3 954 + 13 aracın şeması 9 852), Türkçe
  için kabaca 4–5 bin token. Üstüne proje bağlamı ve geçmiş eklenir; her araç turunda tekrar gönderilir.
- **Paket**: yeni paket yok. Hosting soyutlamaları Infrastructure'da olmadığı için arka plan yazıcısı Web'de.

**Varsayımlar**:
- "Gelen hatalar" = uygulamanın uyarı/hata logları + AI isteklerinin hata cevapları. Başarılı AI cevapları da (Bilgi)
  saklanır, çünkü "cevap neden boş?" sorusu 200 dönen cevapta da çıkıyor (MAX_TOKENS, SAFETY).
- İstek gövdesi saklanmaz (D25): bağlam büyük ve proje verisi içerir; teşhis için cevap ve durum kodu yeterli.
- Groq varsayılan modeli `openai/gpt-oss-120b` (kullanıcının örneğindeki `gpt-oss-20b` ile aynı sınırlar, daha güçlü).
- Gemini anahtar biçimi (`AIza…` / `AQ.…`) kesin olmadığı için ön ekten tanınmaz.

**Bilinen sorunlar**:
- Gerçek Groq anahtarıyla deneme yapılmadı (yalnız sahte anahtarla 401). Kullanıcının Ayarlar'da "Groq satırına taşı"ya
  basıp bir sohbet denemesi gerekiyor.
- Groq ücretsiz katmanında dakikalık token sınırı (dokümanda 8K) bu uygulamanın çok adımlı sohbetleri için dar. 429/413
  alınabilir; Log kayıtları sayfası bunu gösterir (Fikir Havuzu: retry-after, hafif mod).
- gpt-oss paralel araç çağrısı yapmıyor; çok kartlı isteklerde araç turu sınırına (`MaxToolRounds` 8) daha çabuk ulaşılabilir.
- Yazıcı kapanışta kuyrukta kalanları bir kez yazmayı dener; uygulama zorla kapatılırsa son birkaç kayıt kaybolabilir.

**Sıradaki adım**: Kullanıcı Ayarlar'da "Groq satırına taşı"ya basıp sohbeti denemeli; cevap gelmezse Log kayıtları'nda
AI istekleri filtresine bakmalı. Ardından Faz 9 açık maddeleri.

---

## 2026-11-23 (32) — Genel hata taraması: form hataları, snapshot yarışı, alt iş döngüsü, Gemini kotası

Kapsam: Kullanıcı isteği ("projede hatalar var, genel tarama yapıp çöz; kişi ekle / alt iş ekle deyince error yazıyor").
Hata düzeltmesi; aktif faz (Faz 9) dışında PLAN'a ayrı madde. Karar: D36.

- **Yöntem**:
  - Kullanıcının veritabanı salt okunur incelendi (AI kayıtları, öneri kartları).
  - Testler veritabanının kopyasında (`ProjectMindAIDb_Copy`, COPY_ONLY yedekten) ayrı portta (5199) yapıldı. Headless
    Edge ile tüm sayfalar, iki projenin beş sekmesi ve sıfırdan bir projeyle tam elle yönetim akışı denendi.
  - Sohbet gerçek Gemini ile yalnız kopyada denendi.
- **Hata 1 — formlarda "Error"**:
  - `FormActions`/form çağrılarında `Error="Error"` / `Error="_formError"` vardı. Razor'da string parametreye `@`suz
    değer düz metin geçer. Bu yüzden her form (proje, iş, alt iş, kişi) açılır açılmaz kırmızı "Error" gösteriyordu ve
    servisin asıl mesajı hiç görünmüyordu.
  - 6 yerde `@` eklendi. Kullanıcının "error yazıyor" şikâyetinin doğrudan kaynağı buydu.
- **Hata 2 — yeni projede çökme**:
  - Formla proje oluşturulunca durum paneli iki kez üst üste yükleniyordu. İkisi de günün snapshot'ını eklemeye çalışınca
    benzersiz indeks (ProjectId+Date) ihlali oluyor, devre düşüyordu (sarı hata çubuğu). Günün ilk açılışında da olabilir.
  - `ProjectStatusService.UpsertSnapshotAsync` ekleme reddedilirse var olan kaydı günceller.
  - `StatusPanel` aynı veri için ikinci yüklemeyi başlatmaz ve eski sonucu yazmaz. `PlanPanel` eski sonucu yazmaz.
  - `Workspace` oturum ve özeti birlikte atar.
- **Hata 3 — alt işler üzerinden döngü**:
  - Örnek: "Geliştirme → Test" varken "Test → Backend API" (Geliştirme'nin alt işi) kabul ediliyordu. Plan, Durum ve
    What-if üçü birden "Bağımlılıklarda döngü var" hatasına düşüyordu.
  - `DependencyGraph.HasCycleWhenExpanded` planlamanın açılım kuralıyla kontrol eder. `DependencyService` bu bağımlılığı
    ve kendi üst/alt işine bağımlılığı reddeder. `WorkItemService` döngü kuracak taşımayı reddeder.
- **Hata 4 — Gemini "çok yoğun"**:
  - Asıl neden 429 RESOURCE_EXHAUSTED: ücretsiz katmanda model başına günlük 20 istek. Uygulama bunu "çok yoğun, birkaç
    dakika sonra deneyin" diye gösteriyor, 2 kez boşuna tekrar deniyordu.
  - Yedek olarak ücretsiz kotası olmayan `gemini-omni-1.2-flash` seçiliyordu (ordinal sıra).
  - `GeminiChatModel` değişiklikleri:
    - kota hatasını ayırır, tekrar denemez;
    - kotası dolu modeli `retryDelay` boyunca atlar;
    - yedekleri sürüm sırasıyla birer kez dener (omni / `-latest` hariç, lite sonda, 404 dönen bir daha denenmez);
    - hepsi başarısızsa kalan süreyle doğru mesajı verir.
  - Kopyada doğrulandı: kota dolu → 3.8/3.7 yoğun → 2.5 kapalı → `gemini-3.5-flash-lite` cevap verdi ve "örnek kişi ekle"
    kartı geldi. Lite de yoğunken mesaj "kotanız doldu, ~13 saat sonra yenilenir; yedekler de yoğun" oldu.
- **Taramada sorunsuz çıkanlar**:
  - Tüm sayfalar ve sekmeler.
  - İş, alt iş ve kişi ekleme/düzenleme/silme; hücre içi efor ve atama; Bitti → %100; üst işte efor alanı gizli.
  - Bağımlılık ekleme/kaldırma, What-if, sohbet kartını uygulama.
  - Geçersiz girişte uygulama mesajı ("Ad zorunludur.") ve tarayıcı doğrulaması (min/max).
- **Testler (+14)**:
  - Gemini: kota tekrar denenmez ve yedekler sırayla; kota bloğu sonraki çağrıda atlanır; kota mesajı (saat, dakika,
    yedekler yoğun); 429 gövdesi okuma; yedek sırası.
  - Snapshot yarışı: SaveChanges kesicisiyle belirlenimli taklit; düzeltme olmadan kırmızı olduğu görüldü.
  - Açılmış grafikte döngü ve aynı dal (birim); bağımlılık ve taşıma reddi (entegrasyon).
- **Test**: Yalnız bu değişiklikler HEAD üzerinde ayrı bir worktree'de derlendi; aynı klasörde paralel çalışan oturumun
  yarım dosyaları derlemeyi kırıyordu. `dotnet build` 0 uyarı / 0 hata, `dotnet test` 366/366 yeşil. Formlar ve döngü
  mesajları o derlemeyle tarayıcıda doğrulandı.
- **Paket / DB**: yeni paket yok, şema ve migration değişmedi. Yeni ayar: `AI:MaxFallbackModels` (varsayılan 4).

**Varsayımlar**:
- Bir işin kendi üst/alt işine bağımlılığı anlamsız sayıldı ve reddedilir. Var olan kayıtlara dokunulmaz.
- Kota mesajındaki süre Google'ın `retryDelay` değerinden gelir; gelmezse 1 dakika varsayılır.

**Bilinen sorunlar**:
- Gemini ücretsiz katmanda her sohbet mesajı birkaç istek harcar (araç turları). Günlük kota çabuk dolar; kalıcı çözüm
  faturalandırma ya da başka sağlayıcı.
- Taramadaki tanı istekleri de kullanıcının kotasından birkaç istek harcadı.
- Eski verideki olası döngülü bağımlılıklar için hata mesajı hâlâ hangi bağımlılık olduğunu söylemiyor (artık yeni döngü
  oluşamaz).

**Sıradaki adım**: Uygulamayı Visual Studio'da yeniden başlatıp formları denemek; Faz 9 açık maddeleri.

---

## 2026-11-23 (31) — xAI Grok sağlayıcısı ve Ayarlar'da kayıtlı anahtar tablosu

Kapsam: Kullanıcı isteği ("Grok API bağlantısını da ekle; ekli anahtarlar ekrana gelsin, silinmesin, hangileri tanımlı
göreyim"). Aktif faz (Faz 9) dışında olduğu için PLAN'a ayrı madde olarak eklendi. Faz 9 sağlayıcı karşılaştırmasını
(D31) üçüncü sağlayıcıyla genişletir. Karar: D35.

- **Doğrulama (uydurmamak için)**: xAI dokümanı okundu (docs.x.ai: models, chat-completions, function-calling,
  structured-outputs, reasoning, debugging). Bulgular:
  - Chat Completions "değişmeden" destekleniyor (yeni entegrasyonlara Responses öneriliyor).
  - `grok-4.7` önerilen model.
  - Kimlik doğrulama `Authorization: Bearer`.
  - Araç sonucu `role: "tool"` + `tool_call_id` ile gönderiliyor.
  - `response_format.json_schema` + `strict` destekleniyor.
  - `reasoning_effort` (4.7: low/medium/high/xhigh, varsayılan high).
  - Akıl yürütme token'ları `completion_tokens`'a dahil değil (örnekte total = prompt + completion + reasoning).
  - Geçersiz anahtar 401.
- **Infrastructure**:
  - `GrokChatModel` (`HttpClient`, yeni paket yok): araç döngüsü, JSON şemalı çağrı, geçici hatada tekrar deneme,
    Türkçe hata mesajları (401/403/404/400), token okuma.
  - DI'da sağlayıcı seçimi `DependencyInjection.Resolve` ile tek yerde.
  - `EvaluationModelCatalog` bilinen tüm sağlayıcıları dolaşır (Grok dahil).
  - Mock cevabı üç sağlayıcıyı ve "Bunu kullan"ı anar.
- **Application**: `AiOptions`:
  - `GrokProvider`, `Grok` (model `grok-4.7`), `GrokReasoningEffort` (`low`).
  - `ProviderNames`, `For(name)`, `Canonical`, `EnvironmentVariableFor` (`XAI_API_KEY`), `ActiveProvider()`.
  - `ActiveModelLabel` bunlarla sadeleşti.
- **Web**:
  - `Program.cs` anahtar yedeklerini (eski `AI:ApiKey`, ortam değişkeni) üç sağlayıcı için döngüyle uygular.
  - `LocalSettings`: `SetActiveProvider` (yalnız `AI:Provider`), `Mask`, `KeyStatuses`. Anahtarın kaynağı en öncelikli
    yapılandırma kaynağından okunur: dosya adı (`appsettings.Local.json`, `secrets.json`) / ortam değişkeni / eski ayar.
  - **Ayarlar sayfası**:
    - "Kayıtlı API anahtarları" tablosu: sağlayıcı, maskeli anahtar, kaynak, model, durum. Durum "Kullanılıyor",
      **Bunu kullan** ya da **Anahtar ekle** (formda sağlayıcıyı seçip anahtar alanına odaklanır).
    - Anahtar alanının ipucu kayıtlı anahtarın maskeli halini gösterir.
    - Kaydet düğmesi **Kaydet ve kullan** oldu.
    - Grok anahtar bağlantısı eklendi (console.x.ai).
- **Bulunan hata (düzeltildi)**: `LocalSettings.Register` adayları proje klasörü → repo kökü → bin sırasıyla ekliyordu.
  - Sonuç: sonradan eklenen bin klasöründeki **derleme anı kopyası** önceliği alıyordu. Ayarlar sayfasının proje
    klasörüne yazdığı yeni `Provider`/anahtar, yeniden derlenene kadar bu eski kopyanın değeri tarafından eziliyordu.
  - Bu makinede bin kopyası 7 Ekim tarihli ve proje klasöründekiyle aynıydı; sorun ancak Ayarlar'dan değişiklik
    yapılınca ortaya çıkar.
  - Düzeltme: sıra tersine çevrildi, proje klasöründeki dosya en son eklenir.
- **Testler (+17)**:
  - `GrokChatModelTests` (13): araç turu, istek biçimi ve geri gönderilen mesajlar; araç hatası ve bozuk argüman; boş
    `reasoning_effort` gönderilmez; strict JSON şeması; boş JSON cevabı; tekrar deneme ve kalıcı yoğunluk; 5 HTTP hata
    mesajı; token okuma; değerlendirme kataloğu.
  - `LocalSettingsTests` (+4): bir sağlayıcıyı kaydetmek diğer anahtarları korur ve `SetActiveProvider` yalnız seçimi
    değiştirir; proje klasörü bin kopyasına üstün gelir; anahtar tablosu (maskeli, kaynak, seçim); anahtarsız seçili
    sağlayıcı aktif değildir.
- **Test**: `dotnet build` 0 uyarı / 0 hata, `dotnet test` 352/352 yeşil (ayrı `--artifacts-path`).
  - Uygulama 5201'de açıldı, Ayarlar headless Edge ile denendi (masaüstü ve 390 px). Tablo gerçek dosyadaki Gemini
    anahtarını maskeli ve "Kullanılıyor" gösterdi; Claude ve Grok "Tanımlı değil".
  - Ayrı bir geçici klasörde (sahte Grok anahtarı, `--contentRoot`) **Bunu kullan** denendi. Bin kopyası "Gemini" derken
    Grok'a geçti; dosyada yalnız `Provider` değişti.
  - **Anahtar ekle** Claude'u seçip anahtar alanına odaklandı. Konsolda/logda hata yok.
  - Gerçek ayar dosyası değiştirilmedi.
- **Paket / DB**: yeni paket yok, şema ve migration değişmedi.

**Varsayımlar**:
- "Ekrana gelsin" = maskeli gösterim (ilk/son 4 karakter + uzunluk). Tam anahtar tarayıcıya gönderilmez (CLAUDE.md §3).
- "Silinmesin" = bir sağlayıcıyı kaydetmek/seçmek diğer anahtarları silmez. Bu yüzden anahtar kaldırma düğmesi eklenmedi
  (Fikir Havuzu).
- Grok için Chat Completions seçildi (Responses API yerine): mevcut sohbet modeline birebir uyuyor ve hâlâ destekleniyor.
- `reasoning_effort` = `low`: Claude'daki `ClaudeEffort` = `low` ile aynı maliyet tercihi. Bu parametreyi desteklemeyen
  bir Grok modeli seçilirse `AI:GrokReasoningEffort` boş bırakılmalı.
- Eski `AI:ApiKey` artık yalnız seçili sağlayıcıya uygulanır. Önceden Provider Gemini değilse (ör. "Mock") Claude'a
  yazılıyordu.

**Bilinen sorunlar**:
- Gerçek Grok API'si çağrılmadı (anahtar yok); istek/cevap biçimi dokümana göre sahte HTTP ile test edildi. İlk gerçek
  sohbette bir araç kartı ve bir AI yorumu denenmeli.
- 404'te yedek model aranmaz; Ayarlar'dan model adı değiştirilir.
- Telefon genişliğinde (390 px) kenar çubuğu tüm sayfalarda alanı daraltıyor (önceden var; tablo kendi alanında kayar).

**Sıradaki adım**: Kullanıcı Grok anahtarını Ayarlar'a girip sohbette ve Durum yorumunda denemeli; Faz 9 açık maddeleri.

---

## 2026-11-23 (30) — AI yorumu geçmişi ve "Son yorumu göster"

Kapsam: Kullanıcı isteği ("butona basınca önceki son yorum gelsin, geçmiş tutulsun, tekrar basınca yeni yorum alsın");
aktif faz (Faz 9) dışında, PLAN'a ayrı madde. Karar: D34 (D25'i genişletir).

- **Önceki durum**: Kart açılınca yalnız girdisi (durum verisi) birebir aynı olan son yorum gösteriliyordu. Durum her gün
  yeniden hesaplandığı için çoğu zaman hiçbir yorum görünmüyordu ve her basış yeni bir LLM çağrısıydı. Eski yorumlar
  `AiAnalysisLog`'da duruyordu ama arayüzde yoktu.
- **Application**: `ProjectCommentService.GetProjectCommentHistoryAsync` / `GetScenarioCommentHistoryAsync`. Başarılı
  kayıtları okur (ölçüm koşuları hariç, en yeni önce, en fazla 20) ve LLM çağırmaz. `AnalysisCommentResult.IsStale`:
  girdi özeti bugünkünden farklı. `Find…` metotları aynı eşlemeyi (`FromLog`) kullanır.
- **Arayüz**:
  - `AiCommentCard` geçmiş parametresi alır.
    - Buton: kayıt var ama ekranda yorum yoksa **Son yorumu göster**; yorum ekrandayken **Yeni yorum al**.
    - "Yorum geçmişi (N)" açılır listesi (tarih · model · güncel/eski veri · özet).
    - Eski yorumda uyarı.
    - Puan, gösterilen yorumun kaydına yazılır.
  - `StatusPanel` ve `WhatIfPanel` açılışta ve her yeni yorumdan sonra geçmişi yükler.
  - `app.css`: geçmiş listesi stili (uzun özet tek satırda "…" ile kesilir).
- **Testler (+3)**: sıra ve "eski" işareti (şemasız ve ölçüm koşusu kaydı hariç, LLM çağrısı yok), 20 kayıt sınırı,
  farklı senaryo karşılaştırmasında eski işareti.
- **Test**: `dotnet build` 0 uyarı / 0 hata, `dotnet test` 335/335 yeşil (ayrı `--artifacts-path`; VS uygulaması çıktıyı
  kilitliyor). Yeni derleme 5199 portunda açılıp `/chat/2` Durum sekmesinde headless Edge ile denendi:
  - Güncel yorum kendiliğinden açıldı ve buton "Yeni yorum al" oldu.
  - Geçmişte 3 yorum listelendi.
  - Eski yorum "Göster" ile uyarısıyla açıldı.
  - Özet taşması bulunup düzeltildi.
  - Yeni yorum üretilmedi (LLM çağrısı yapılmadı).
- **Paket / DB**: yeni paket yok, şema ve migration değişmedi.

**Varsayımlar**:
- "Son yorum" = projenin o türdeki en yeni başarılı yorumu. Sağlayıcıdan bağımsızdır; model adı satırda yazar.
- Senaryo yorumunda farklı bir karşılaştırmanın yorumu da "eski" olarak listelenir.

**Bilinen sorunlar**: "Son yorumu göster" yolu (ekranda güncel yorum yokken) tarayıcıda denenmedi; denenen projede en yeni
yorum güncel veriye aitti. Mantığı basit, servis tarafı testli.

**Sıradaki adım**: Uygulamayı yeniden başlatıp kartı denemek; Faz 9 açık maddeleri.

---

## 2026-11-15 (29) — Elle yönetim: proje, iş, kişi ve bağımlılık formları

Kapsam: Kullanıcı isteği ("yalnız AI değil elle de yönetim olsun"); aktif faz (Faz 9) dışında, kullanıcı onayıyla PLAN'a
ayrı madde. Karar: D33 (D17'yi genişletir).

- **İnceleme sonucu (önceki durum)**: Elle yalnız İşler tablosunda ad, efor, yüzde ve atanan düzenlenebiliyordu. Proje,
  iş ekleme/silme, işin diğer alanları, kişiler ve bağımlılıklar yalnız sohbetten (AI kartları) yönetiliyordu. Servislerin
  hepsi (Create/Update/Delete) hazır ve test edilmişti; eksik olan arayüzdü.
- **Arayüz**:
  - `Modal` (Esc / ×; arka plana tıklamak kapatmaz).
  - `Forms/ProjectForm`, `WorkItemForm`, `PersonForm`, `FormActions` (Blazor `EditForm`; doğrulama ve servis hataları
    pencerede).
  - `WorkPanel`: İşler + Bağımlılıklar ProjectPanel'den olduğu gibi taşındı. Eklenenler:
    - **+ İş ekle**
    - Satırda **Düzenle / + Alt iş / Sil**
    - Bağımlılık ekleme satırı ve **Kaldır**
  - `TeamPanel`: **+ Kişi ekle**; satırda **Düzenle / Sil**.
  - `ProjectPanel`: başlıkta **Düzenle**, boş ekranda **Projeyi elle oluştur**. `SessionId` parametresini Workspace geçirir.
- **İş formu**:
  - Genel alanlar: ad, açıklama, faz, tek beceri, öncelik, üst iş. Üst iş listesinde işin kendisi ve alt işleri yok.
  - Yaprak işte ek alanlar: efor, durum, %, harcanan saat ve atananlar (elle durum girişi). "Bitti" seçilince % 100 olur.
  - Üst işte efor ve ilerleme alt işlerden hesaplandığı için bu alanlar gösterilmez ve doğrulanmaz.
- **Silme onayı**:
  - İş: `PreviewDeleteAsync` ile metin değişir: siliniyor ya da baseline'daki ilerleme yüzünden İptal'e alınıyor (D27).
  - Kişi: atandığı iş sayısı söylenir.
- **Application**:
  - `ChatService.SaveProjectAsync`: sohbet bağlı değilse proje oluşturup bağlar, bağlıysa günceller; başlık proje adı olur.
  - `AiActionService`: sohbet bu arada bağlandıysa create_project kartı uygulanınca "Bu sohbet zaten bir projeye bağlı."
    hatası verir (ikinci proje ve yetim proje oluşmaz).
  - `RequestValidation`: DataAnnotations, gizli alan atlama.
  - DTO `Range`/`StringLength`/`Required` kurallarına Türkçe mesajlar.
- **Testler (+7)**:
  - Proje formu: oluşturup bağlama, aynı projeyi güncelleme ve başlık; olmayan sohbet ve geçersiz tarihte bağlamama.
  - Elle oluşturmadan sonra bekleyen create_project kartının hata vermesi.
  - Bağımlılığın yalnız kendi projesinde silinmesi (bu yol önceden test edilmiyordu).
  - `RequestValidation`: Türkçe mesajlar, üst işte gizli alanın atlanması, para birimi ve kapasite.
- **Test**: `dotnet build` 0 uyarı / 0 hata, `dotnet test` 332/332 yeşil. Kullanıcının Visual Studio'da açık uygulaması Web
  çıktısını kilitlediği için derleme ayrı `--artifacts-path` ile yapıldı. Bu derlemeyle uygulama 5199 portunda açıldı:
  ana sayfa, `/settings`, `/chat/1` ve `app.css` 200 döndü; yeni stiller yüklendi.
- **Paket**: yeni paket yok (yerleşik `EditForm`, `InputSelect`, `InputNumber`, `InputDate`).

**Varsayımlar**:
- Elle yapılan değişiklikler AI önerisi olmadığından loglanmaz ve kabul oranına girmez.
- Elle oluşturulan projenin varsayılanları: bugün başlar, 3 ay sürer (form içinde değiştirilebilir), tipi "Diğer".
- Planlanan tarihler formda yok; "Planı uygula" yazar, mevcut değerler korunur.

**Bilinen sorunlar**: Formlar tarayıcıda elle tıklanarak denenmedi (oturumda tarayıcı aracı yok, sayfalar ön render
edilmediği için HTTP ile bileşen çıktısı görülemiyor). Derleme ve servis testleri temiz. Kullanıcıya tıklama listesi verildi.

**Sıradaki adım**: Uygulamayı yeniden başlatıp formları denemek (liste PROGRESS 29 / oturum raporu); Faz 9 açık maddeleri.

---

## 2026-11-15 (28) — Çoklu atama düzeltmesi: son gün paylaşımı, görünmeyen üye, kılavuz

Kapsam: Kullanıcı isteği (kayıt 27'nin bilinen sorunları); aktif faz (Faz 9) dışında, PLAN'a ayrı madde. Karar: D32 güncellendi.

- **Sorun**: Ekipte her gün kişiler id sırasıyla boş kapasitesi kadar iş alıyordu. İşin son günü kalanı ilk kişi bitirdiği
  için kısa işte (ör. 8 s, iki kişi × 8 s/gün) ikinci kişi hiç saat almıyordu. Saat alamayan üye (başka işlerle dolu ya da
  kapasitesi 0) ayrıca plan satırından düşüyordu; atama veride kaldığı hâlde Gantt'ta görünmüyordu.
- **Planlayıcı (`ResourceScheduler`)**: Günlük paylaşım tek yardımcıda (`DayShares`). Toplam boş kapasite kalan işi
  karşılamıyorsa herkes boş kapasitesi kadar alır; karşılıyorsa kalan saat boş kapasiteyle orantılı bölünür, yuvarlama farkı
  son kişiye yazılır (toplam = efor). Başlangıç ve bitiş günleri değişmez; yalnız son günün kişi başı dağılımı değişir. Tek
  kişide sonuç eskisiyle birebir aynı.
- **Görünürlük**: Sabit ekipte `AssigneeIds`/`Allocations` girdideki tüm atananları içerir, saat alamayan üye 0 saatle.
  İşin süresi boyunca boş saati olmayan üye için yeni uyarı: "… işin planlandığı günlerde başka işlerle dolu; iş onsuz
  planlandı (önceliği veya atamayı gözden geçirin)." Gantt ipucunda bu üye "(katılamadı)" ile görünür. Ekipte kimse
  çalışamıyorsa iş eskisi gibi kişisiz (`AssigneeIds` boş, sağlık skorunda kişisiz).
- **Kılavuz** (Claude Docs belgesi): iş bilgileri paragrafı (birden çok kişi), İşler sekmesine "Atanan hücresinden kişi
  seçimi" maddesi, planlama kurallarına "Birlikte çalışma" maddesi (orantılı paylaşım, ipucu, katılamadı uyarısı), "Planı
  uygula" adımı (yalnız kimse atanmamış işler doldurulur, atamalar korunur).
- **Testler**: +2 (kısa ekip işinin aynı gün paylaşımı: 8 s → 4/4 s ve 6 s, 8:4 boş → 4/2 s; tamamen dolu üyenin 0 saatle
  görünmesi ve uyarı). Güncellenen 2: meşgul üye testi (İş 2'de Kişi 1 2 s, Kişi 2 10 s; İş 3 gün 1–2), kapasitesi 0 olan
  üye artık 0 saatle ekipte.
- **Test**: `dotnet build` 0 uyarı/0 hata, `dotnet test` 325/325 yeşil (demo belirlenimliliği ve RQ1 değişmeden).

**Varsayımlar**: Son günde kişiler, o gün boş saatleriyle orantılı çalışır (herkes işin bittiği ana kadar kendi
uygunluğu oranında katkı verir). Tamamen dolu üye için işi geciktirip onu beklemek yerine iş diğerleriyle bitirilir;
proje yöneticisi uyarıdan önceliği veya atamayı değiştirebilir.

**Bilinen sorunlar**: Kişi seçim kutusu ve "katılamadı" ipucu tarayıcıda elle denenmedi (oturumda tarayıcı aracı yok);
bileşenler derleniyor, hesap birim testleriyle doğrulandı.

**Sıradaki adım**: Kişi seçimini ve Gantt ipucunu tarayıcıda denemek; Faz 9 açık maddeleri.

---

## 2026-11-15 (27) — Bir işe birden çok kişi atama (birlikte çalışma)

Kapsam: Kullanıcı isteği; aktif faz (Faz 9) dışında, kullanıcı onayıyla PLAN'a ayrı madde olarak eklendi. Karar: D32.

- **İnceleme sonucu (önceki durum)**: İşe yalnız tek kişi atanabiliyordu (`WorkItem.AssigneeId`). Atama yalnız sohbet
  kartlarından (`assigneeName`) ve "Planı uygula"nın boş işlere kişi yazmasıyla yapılıyordu; İşler tablosu yalnız gösteriyordu.
- **Veri**: `WorkItemAssignment` ara tablosu (iş, kişi; bileşik PK; iş → Cascade, kişi → NO ACTION). Migration
  `AddWorkItemAssignments`: tablo oluşturulur → mevcut atamalar kopyalanır → `AssigneeId` kolonu silinir; Down tersini yapar
  (en küçük id'li atanan). Yerel `ProjectMindAIDb`'de uygulandı: 22 atamalı işin 22'si kopyalandı; Down → Up gidiş-dönüşü de
  22/22 doğrulandı.
- **Servisler**: `WorkItemRequest/Response.AssigneeIds`; `WorkItemService` atama kümesini eşitler ve tüm kişilerin projeye ait
  olduğunu doğrular; kişi silinince yalnız onun atamaları, proje silinmeden önce projenin atamaları (ayrı kayıtla) silinir;
  `ProjectOverview.PersonNames`.
- **Planlayıcı (`ResourceScheduler`)**: `PlanActivity.FixedAssigneeIds`, `ScheduledActivity.AssigneeIds` + `Allocations`
  (kişi başı saat). Sabit ekipte havuzlu günlük yerleştirme (kişi id sırasıyla boş kapasite); otomatik atama yine tek kişi.
  Doluluk ve maliyet ayrılan saatlerden. Ondalık kapasitede ε'dan küçük kalan son çalışana yazılır (kişi saatleri toplamı = efor).
- **Planı kullananlar**: `ScheduleService.ApplyAsync` boş işe planın kişisini ekler, ekibi korur; baseline ücreti saat ağırlıklı
  (`ScheduleService.HourlyRate`); what-if'te kişi çıkarılınca yalnız o kişi ekipten düşer; sağlık skorunda "kişisiz" =
  atanansız.
- **AI**: `assigneeNames` (dizi) her iki iş aracında; güncellemede tam liste; eski `assigneeName` bekleyen kartlar için
  okunur (`AssigneeRequest.Names`). Kart metni "atanan: Ali, Ayşe" / "yok (atama kaldırılır)". Bağlam ve `preview_schedule`
  çıktısında `assignees` listesi. İstem `chat-v10`.
- **Arayüz**: İşler tablosunda yaprak işin "Atanan" hücresine tıklayınca kişi seçim kutusu (checkbox, "(beceri yok)" notu,
  Kaydet/Vazgeç, Esc); Gantt ipucunda birlikte çalışanlar kişi başı saatle.
- **Testler (+10)**: birlikte çalışma (32 s, 2 × 8 s/gün → 2 gün, 16/16 s, maliyet 4800), farklı kapasite (8 + 4 s/gün →
  16/8 s), meşgul üyenin boşalınca katılması (4/8 s), beceri/kapasite uyarıları, kapasitesiz ekip, otomatik tek kişi; what-if
  ekipten kişi çıkarma; servis (tekrar atma, yabancı kişi reddi, kişi/proje silme, boş liste); plan uygulama (ekip korunur,
  baseline ücreti 150); AI kartları (iki kişi, temizleme, eski tek kişilik kart).
- **Test**: `dotnet build` 0 uyarı/0 hata, `dotnet test` 323/323 yeşil (eski 313 testin beklenen değerleri değişmeden geçti —
  demo belirlenimliliği ve RQ1 dahil). Uygulama yerelde açıldı (ana sayfa ve Ayarlar 200).

**Varsayımlar**: Birlikte çalışanlar arasında iletişim yükü yok; aynı gün içinde kişiler id sırasıyla iş alır (sonuç
belirlenimli); ekibin hiç saat ayıramayan üyesi o işin plan satırında atanan olarak görünmez (verideki atama korunur).

**Bilinen sorunlar**: Kişi seçim kutusu tarayıcıda elle tıklanarak denenmedi (oturumda tarayıcı aracı yoktu); bileşen derleniyor
ve kayıt yolu servis testleriyle doğrulandı. Kullanım kılavuzu belgesi henüz tek kişilik atamayı anlatıyor.

**Sıradaki adım**: Kişi seçimini tarayıcıda denemek; kılavuzun atama paragrafını güncellemek; Faz 9 açık maddeleri.

---

## 2026-11-14 (26) — Build onarımı: Pkcs güvenlik açığı + LocalSettings test izolasyonu

Kapsam: Faz dışı bakım; kod değişmeden kırılan build'in onarımı. Yeni özellik yok.

- **Sorun 1 — `dotnet build` başarısız (NU1902/NU1903)**: NuGet'te yeni yayımlanan iki bildirim (GHSA-846f-f764-76mx yüksek,
  GHSA-2fmv-rv2c-59x7 orta; .NET DoS) `System.Security.Cryptography.Pkcs` ≤ 9.0.20 ve 10.0.0–10.0.12'yi kapsıyor. Zincir:
  `Microsoft.EntityFrameworkCore.SqlServer 10.0.12 → Microsoft.Data.SqlClient 6.1.6 → Pkcs 9.0.11`. `TreatWarningsAsErrors`
  audit uyarılarını hataya çeviriyor.
- **Çözüm**: `ProjectMind.Infrastructure.csproj`'a `System.Security.Cryptography.Pkcs 10.0.15` doğrudan referansı (geçişli
  bağımlılık sabitlemesi; Web ve Tests en yakın sürüm kuralıyla bunu alır). **Neden yeni paket**: paket zaten geçişli olarak
  vardı, yalnız sürümü yükseltildi. Alternatif EF Core/SqlClient yükseltmesi daha geniş bir değişiklik; uyarıyı susturmak
  (`NoWarn`/`NuGetAudit=false`) açığı gizler. `dotnet list package --vulnerable --include-transitive`: 5 projede de açık yok.
- **Sorun 2 — 3 `LocalSettingsTests` testi kırmızı** (yalnız Ayarlar'dan anahtar kaydedilmiş makinede): Web SDK
  `appsettings.Local.json`'u bin klasörüne kopyalıyor, Tests projesi Web'e referans verdiği için dosya test bin'ine de
  geliyor; `LocalSettings` adaylarındaki `AppContext.BaseDirectory` bu gerçek dosyayı okuyordu.
- **Çözüm**: `LocalSettings.Register/Inspect`'e isteğe bağlı `binDirectory` parametresi (verilmezse `AppContext.BaseDirectory`;
  `Program.cs` değişmedi). Testler geçici klasördeki boş bir `bin` yolunu verir.
- **Test**: `dotnet build` 0 uyarı/0 hata, `dotnet test` 313/313 yeşil.

**Bilinen sorunlar**: Kişisel `appsettings.Local.json` (gerçek anahtar) hâlâ `tests/ProjectMind.Tests/bin/` altına kopyalanıyor
(git dışı, yalnız yerel). SqlClient yamalı Pkcs'i getiren sürüme geçildiğinde sabitleme kaldırılabilir.

**Sıradaki adım**: Faz 9 açık maddeleri (kullanıcı testi, gerçek anahtarlarla ölçüm).

---

## 2026-10-24 (25) — Faz 9/10 hazırlık: test protokolü, ölçüm rehberi, demo senaryosu

Kapsam: Faz 9'un açık iki maddesi (kullanıcı testi, gerçek anahtarlarla ölçüm) için uygulanmaya hazır belgeler; Faz 10
için demo videosu senaryosu (aktif faz Faz 9; Faz 10 belgesi kullanıcının açık isteğiyle hazırlandı). **Kod değişmedi.**

- **`docs/evaluation/KULLANICI_TESTI.md`**: amaç (RQ3, RQ4, SUS), katılımcı profili, kurulum kontrol listesi (temiz test
  veritabanı — ayrı `Initial Catalog` ya da drop/update; ⚙ Ayarlar'da Gemini anahtarı; her katılımcı öncesi demo sohbetinde
  **Projeyi sil** → **Demo projesini oluştur**), moderatör metni, onam metni (uygulamadaki `ConsentText` + KVKK'ya uygun
  sözlü ek bilgi, P01… kodları, eşleşme listesi yok), gerçek arayüz adlarıyla 5 görev (Durum okuma, sohbet sorusu, What-if
  +1 Backend ve P80, "Eksik iş var mı?" kartlarını tek tek, "AI yorumu üret" + "Bu açıklama anlaşılır mıydı?"), hedef süre
  ve başarı ölçütleri, gözlem formu, `/evaluation/survey` anketi, CSV dışa aktarma listesi, betimsel analiz planı (SUS
  ort. vs 68 ve Bangor sıfatları, toplu kararlar hariç kaynağa göre kabul oranı, Likert dağılımları; n < 10'da çıkarımsal
  iddia yok), geçerlilik tehditleri.
- **`docs/evaluation/OLCUM_REHBERI.md`**: iki anahtarın Ayarlar'a girilmesi (son kaydedilen aktif olur), `/evaluation`'da
  sağlayıcı karşılaştırması (eval-v1) ve recall deneyi (recall-v1, ikinci sağlayıcı için sağlayıcı değiştirme), `/experiments`'ta
  tek ve çok tohumlu RQ1; her biri için indirilecek CSV adı, kaba süre/maliyet tahmini (tahmin olarak etiketli; maliyet
  token kolonlarından hesaplanır), rapordaki önerilen yeri ve doldurulacak kayıt tablosu.
- **`docs/presentation/DEMO_VIDEO_SENARYOSU.md`**: 11 sahnelik ≈ 7:45 dk senaryo (zaman, ekran, eylem, Türkçe anlatım),
  çekim öncesi hazırlık ve kurgu notları; anlatımdaki sayılar `[…]` yer tutucusu (ekranda görülen değerle doldurulur).
- **PLAN.md**: Faz 9 açık maddelerinin altına "[x] Kullanıcı testi protokolü hazırlandı" ve "[x] Ölçüm rehberi hazırlandı",
  Faz 10'un altına "[x] Demo videosu senaryosu hazırlandı" alt satırları; ana maddeler (test, ölçüm, video) **işaretlenmedi**.
  Kod Yapısı'na `docs/evaluation`, `docs/presentation` eklendi.
- **Test**: kod değişmediği hâlde doğrulama için `dotnet build` 0 hata, `dotnet test` 313/313 yeşil.

**Varsayımlar**: Görev sırası What-if → Eksik iş olarak değiştirildi (kart kabulü projeye iş ekler; her katılımcı what-if'i
aynı planla çalıştırsın). Hedef süreler (3–5 dk/görev) tahmindir, pilot oturumla ayarlanmalı. Görev sonrası tek soru (SEQ,
1–7) gözlem formunda kâğıt üzerinde tutulur (uygulamada alan yok; ilgili madde Fikir Havuzu'nda: anket formunda görev süresi/başarı alanları). Katılımcı ↔ kayıt eşlemesi yalnız
oturum saatleriyle yapılabilir (kayıtlar katılımcı kodu taşımaz). Süre/maliyet notları ölçülmedi.

**Bilinen sorunlar**: Belgeler arayüz kodundan hazırlandı; arayüz SQL Server ile tarayıcıda bu oturumda açılıp adım adım
denenmedi — pilot oturumda etiketler ve süreler doğrulanmalı. Demo değerleri tarihe göre üretildiği için belgelerde sabit sayı
yok; moderatör/çekimci değerleri o gün ekrandan not eder. Proje silinse de kart kararları, what-if ve AI kayıtları kalır;
temiz test verisi için ayrı veritabanı önerildi.

**Sıradaki adım**: Kullanıcı: (1) OLCUM_REHBERI'ne göre gerçek anahtarlarla ölçümler + CSV; (2) 1 pilot katılımcı, protokol
düzeltmesi; (3) 5–10 katılımcıyla test, CSV'ler; (4) Faz 10 rapor bölümleri ve demo videosu çekimi.

---

## 2026-10-10 (24) — Ekip turu 5b: ölçüm koşucuları

Kapsam: `docs/team/ANALIZ.md` → "Tur 5b — ölçüm koşucuları" (ANALIZ madde 6 koşucu kısmı, madde 4 çok tohumlu kısım,
TEST_PAZAR RQ1/RQ4 önerileri). Karar D31.

- **LLM sağlayıcı karşılaştırma koşucusu** (`Evaluation/ProviderComparisonService.cs`, `EvaluationTaskSet.cs` (eval-v1),
  `ProviderComparisonStats.cs`, `EvaluationRunContext.cs`, `IEvaluationModelCatalog` + `Infrastructure/Ai/EvaluationModelCatalog.cs`):
  8 görev (proje yorumu, iki senaryolu yorum, hibrit eksik iş, 5 sohbet sorusu: get_project_status ×2, preview_schedule,
  check_missing_work, simulate_what_if) demo projesinde anahtarı olan her sağlayıcıyla n kez (varsayılan 3). Her görev kendi DI
  kapsamında gerçek servislerle; kapsamlı bağlam sağlayıcıyı seçer ve AI kayıtlarını/kartları/what-if kaydını koşuya etiketler.
  Kartlar uygulanmaz, otomatik reddedilir; koşu sohbetleri silinir. Rapor: sağlayıcı × görev (tümü + görev başına) hata oranı,
  şema geçerlilik, doğrulanamayan sayı payı ve cevap başına sayısı, süre ort. ± SS, token ortalamaları, beklenen araç oranı;
  CSV. `/evaluation` sayfasında `ProviderComparisonPanel` (sağlayıcı listesi + atlananlar, tekrar sayısı, maliyet uyarısı,
  arka planda çalışma, ilerleme, İptal, koşu seçimi).
- **Token kullanımı**: `ChatUsage` (`ChatTurnResult`/`ChatJsonResult` isteğe bağlı alan); Gemini `usageMetadata`
  (`GeminiChatModel.ReadUsage`), Claude `Usage`; araç turları toplanır; sohbet, yorum ve eksik iş kayıtlarına yazılır.
- **Ölçüm verisi ayrımı**: koşu kayıtları RQ4 kabul oranından (Deneyler + Değerlendirme + öneri CSV), yorum özetinden, yorum
  önbelleğinden, kart kaynağı için son LLM önerisi eşleşmesinden ve RQ3 özetinden hariç; AI kaydı CSV'sine 5 kolon eklendi
  (`input_tokens, output_tokens, evaluation_run_id, evaluation_provider, evaluation_task`).
- **RQ4 tohumlanmış eksik iş deneyi** (`MissingWorkRecall.cs`, `MissingWorkRecallService.cs`, `RecallExperimentPanel`): 4 şablon
  işi + 4 projeye özgü iş bellekte çıkarılır (tohum 11), kural-yalnız (deterministik) ve hibrit (ayarlı model, 3 tekrar; Mock'ta
  atlanır; `MissingWorkService.CheckHybridForItemsAsync`) recall/precision; CSV. Demo üzerinde kural-yalnız: şablon recall 1,
  özgü recall 0 (tanım gereği), toplam 0,5.
- **RQ1 erken uyarı** (`Ml/EarlyWarning.cs`, `DelayExperiment`): her yöntem için yakalanan geciken proje payı, ilk işaret noktası,
  uyarı süresi (hafta), kalan süre payı, yanlış alarm payı; Deneyler sayfasında tablo ve deney CSV'sinde bölüm.
- **Çok tohumlu analiz** (`Ml/MultiSeedExperiment.cs`, `IDelayPredictor.RunMultiSeedAsync`): N tohum (varsayılan 5), F1/AUC/doğruluk
  ve erken uyarı ölçütlerinin ortalama ± SS; "Seçilen ML" satırı; üretim modeli değişmez; arka planda, iptal edilebilir; CSV.
- **DB**: yeni migration `20261010204738_AddEvaluationRuns` (`EvaluationRuns` tablosu; `AiAnalysisLogs` 5, `AiActions` 1 nullable
  kolon + indeksler). Eski migration'lar değişmedi; `has-pending-model-changes` → "No changes".
- **Testler 313/313** (297'den +16): `MeasurementMathTests` (erken uyarı elle örnek: yakalanan 2/3, ilk işaret %37,5, uyarı 10 hafta,
  yanlış alarm 1/2; çok tohumlu ort./SS: F1 0,6/0,7/0,8 → 0,7 ± 0,1, seçilen ML 0,6667 ± 0,152753, NaN AUC atlanır; recall/precision
  elle örnek: kural 1/4 recall, precision 1; hibrit 3/4, precision 0,75; seçim deterministik ve tek karşılık kuralı; sağlayıcı
  istatistikleri elle örnek; Gemini usage), `MeasurementRunnerTests` (iki sahte sağlayıcı + Mock: 51 kaydın hepsi etiketli, A'da
  token 100/20, B'de null, B yorum şema 2/3, hata 3/24, A beklenen araç 12/15; kartlar reddedildi ve iş eklenmedi; kabul oranı ve
  RQ3/RQ4 özetleri değişmedi; anahtarsız sağlayıcıda koşu yok; iptal → Cancelled; recall Mock ve hibrit), `MlTests` (gerçek
  ML.NET ile 2 tohum, model kaydedilmez; tek deneyde erken uyarı), `WebSmokeTests`. `dotnet build` 0 uyarı.

**Sentetik sonuçlar** (varsayılan ayarlar: 400 proje, %70/%30 proje bazlı ayrım, eşik 0,5, tolerans %10):
- Tek tohum (42), test setinde 71 geciken / 49 zamanında proje: EVM gecikmeyi %60,6'sında yakaladı (ilk işaret ort. %41,9,
  uyarı süresi 10,6 hafta, yanlış alarm %4,1); seçilen ML (LogisticRegression) %94,4 (ilk işaret %28,7, 10,3 hafta, yanlış alarm %53,1).
- 5 tohum (42–46), tüm kontrol noktaları: F1 EVM 0,665 ± 0,058 vs seçilen ML 0,873 ± 0,027; AUC EVM 0,891 ± 0,027 vs seçilen ML
  0,902 ± 0,018. %25 noktasında F1 EVM 0,607 ± 0,058 vs ML 0,844 ± 0,046. Erken uyarı: yakalanan pay EVM 0,646 ± 0,042 vs ML
  0,971 ± 0,022; uyarı süresi EVM 11,0 ± 1,1 hafta vs ML 10,3 ± 0,5 hafta (EVM'nin yakaladıkları zaten ağır gecikmeli projeler;
  ML daha erken noktada işaretler: ilk işaret %37,1 ± 3,2 vs %28,2 ± 0,6); yanlış alarm EVM 0,055 ± 0,026 vs ML 0,445 ± 0,056.
  Seçilen sınıflandırıcı tohuma göre değişti (LR ×3, FastForest ×2). Yorum: ML daha çok ve daha erken yakalıyor ama 0,5 eşiğinde
  çok yanlış alarm veriyor; AUC farkı küçük — fark büyük ölçüde eşik/kalibrasyondan geliyor. Sentetik veri döngüselliği sınırlılıktır.

**Varsayımlar**: Erken uyarı yalnız üreticinin %25/%50/%75 noktalarında ölçülür (ara hafta yok; haftalık nokta Fikir Havuzu'nda).
Uyarı süresi yalnız yakalanan projelerin ortalamasıdır (yakalama payıyla birlikte okunmalı). Recall deneyinde "şablon işi" =
bir şablonun projedeki tek karşılığı; şablonu başka işlerce de kapsanan işler seçilmez. LLM önerisinin eşleşmesi temkinlidir
(ad benzerliği veya şablon anahtar kelimesi); precision alt sınırdır. Gemini çıkış token'ı düşünce token'larını içerir; Claude
önbellek token'ları ayrı tutulmaz. Koşucu demo projesinin bugünkü durumunu ve snapshot'ını günceller (durum sekmesini açmakla aynı).
Sağlayıcı karşılaştırması seçili sağlayıcıdan bağımsız olarak anahtarı girilmiş her sağlayıcıyı çalıştırır.

**Bilinen sorunlar**: Gerçek anahtarlarla koşu yapılmadı (kullanıcı adımı; maliyetli) — sağlayıcı ve hibrit recall sonuçları
henüz yok. Arayüz SQL Server olmadan tarayıcıda etkileşimli denenmedi (derleme, DI ve sayfa smoke testi var). Koşu sırasında
kullanıcı demo projesinin sohbetini açarsa koşunun geçici sohbet oturumu kısa süre en son oturum olarak görünebilir (koşu sonunda
silinir). Çok tohumlu rapor ve recall raporu yalnız bellekte (Fikir Havuzu: kalıcı saklama); sağlayıcı koşusu DB'de kalıcı.
Duyarlılık analizi ve RQ4 hakem etiketlemesi yapılmadı (Fikir Havuzu).

**Sıradaki adım**: Kullanıcı Gemini ve Claude anahtarlarıyla `/evaluation`'da sağlayıcı karşılaştırmasını ve hibrit recall
deneyini çalıştırıp CSV'leri almalı; ardından 5–10 kişilik kullanıcı testi (SUS) ve Faz 10 rapor.

---

## 2026-10-10 (23) — Ekip turu 5a: değerlendirme altyapısı

Kapsam: `docs/team/ANALIZ.md` → "Tur 5a — değerlendirme altyapısı" maddeleri 1–5 (ANALIZ madde 5, 7, 8; madde 6'nın koşucu
kısmı ve Tur 5b yapılmadı). Karar D30.

- **Değerlendirme sayfası** (`Application/Evaluation/EvaluationService.cs`, `Pages/Evaluation.razor`, `/evaluation`, sol menüde
  "📊 Değerlendirme"): RQ1 (proje başına snapshot sayısı, ML tahminli gün sayısı, son SPI(t)/ML olasılığı/EVM ve ML bitişi),
  RQ2 (son deneyin özellik önemi), RQ3 (what-if çalıştırma sayıları + RQ3 Likert), RQ4 (kaynağa göre kabul oranı, yorum kartı
  şema/NumberGuard/anlaşılırlık özeti + RQ4 Likert), SUS (n, ortalama, SS, min/maks, Bangor sıfatı, 68 karşılaştırması,
  katılımcı listesi + onaylı silme). Bileşenler yalnız `AppScope` ile servis çağırır; hesap `DescriptiveStats`, `LikertSummary`,
  `SusScore`'da.
- **CSV dışa aktarımları** (6 dosya; `Csv.cs`: RFC 4180, CRLF, InvariantCulture, ISO tarih, UTC zaman, UTF-8 BOM; mevcut
  `pmDownload` JS fonksiyonu): `rq1-evm-ml-zaman-serisi` (`project_id,project,date,baseline_id,percent_complete,spi,spi_t,cpi,
  health_score,evm_forecast,ml_probability,ml_forecast`), `rq2-ozellik-onemi`, `rq3-whatif-calistirmalari` (senaryo başına satır),
  `rq4-oneri-kabul` (kaynak × araç × durum × toplu), `rq4-ai-kayitlari` (AiAnalysisLog; yorum metni, hata metni, girdi özeti yok),
  `anket-sus-likert` (katılımcı başına satır).
- **Anket** (`SurveyQuestionnaire`, `SurveyService`, `Pages/Survey.razor` `/evaluation/survey`, `Shared/SurveyItems.razor`):
  onam metni + onay kutusu, katılımcı kodu `P` + 2–3 rakam (ad/e-posta girilemez), 10 SUS maddesi + RQ3_1/RQ3_2 (what-if karar
  desteği/güven) + RQ4_1/RQ4_2 (AI açıklaması anlaşılır / eksik iş önerisi yararlı), 5'li ölçek. Eksik/aralık dışı/bilinmeyen
  madde, onaysız gönderim, geçersiz kod ve tekrar eden kod Türkçe hatayla reddedilir. SUS puanı kayıtla saklanır; sonuç
  katılımcıya gösterilmez (yalnız "kaydedildi").
- **What-if çalıştırma kaydı** (`WhatIfRunLog`, `WhatIfService`): her başarılı karşılaştırma `Panel` ya da `AiTool`
  (`simulate_what_if`, `ReadOnlyToolHandler`) kaynağıyla yazılır; senaryo başına değişiklik tanımı (ör.
  `AddPerson count=1 skills=Backend weeklyHours=40`), plan/P50/P80 bitiş, hedef, olasılık, P80 farkı; süre ms, tur, tohum.
  Hatalı karşılaştırma kaydedilmez.
- **"Bu açıklama anlaşılır mıydı?"** (`AiCommentCard.razor`, `ProjectCommentService.RateAsync`): Evet/Hayır, ardından isteğe
  bağlı 1–5 puan; yorumu üreten `AiAnalysisLog` satırına (`Helpful`, `ClarityRating`, `RatedAt`) yazılır. Önbellekten açılan
  yorum aynı kaydı ve önceki puanı gösterir. Yalnız başarılı yorum puanlanır; Mock modda (yorum yok) butonlar görünmez.
- **DB**: yeni migration `20261010202836_AddEvaluationSurveyAndRunLogs` (tablolar `SurveyResponses`, `SurveyAnswers`,
  `WhatIfRunLogs`; `AiAnalysisLogs`'a 3 nullable sütun). Eski migration'lar değişmedi; `has-pending-model-changes` → "No changes".
- **Testler 297/297** (263'ten +34): `EvaluationMathTests` (SUS 50 / 100 / 0, elle hesaplanan 75 ve 37,5, eksik/aralık dışı
  reddi, 12 Bangor sınırı, örneklem SS 1..5 → 1,5811 ve 75/37,5 → 26,5165, Likert dağılımı ve katılma payı, CSV kaçışı + BOM,
  anket yapısı ve kod doğrulama); `EvaluationServiceTests` (anket kaydı ve reddi, özet: 3 katılımcıda ortalama 54,1667 / SS
  19,0941 / "Fena değil (OK)", Likert RQ3 ve silme; what-if kaydındaki P50/P80/olasılık dönen karşılaştırmayla aynı; AI aracı
  kaynağı; hatalı karşılaştırma kaydedilmez; elle kurulmuş DB'de özetin her RQ sayısı; 6 CSV'nin başlığı, satır sayısı ve
  tr-TR kültüründe bile nokta ondalık; dosya adı); `ProjectCommentServiceTests` (puan kayda yazılır, ikinci puan üzerine yazar,
  önbellekte görünür, 1–5 dışı ve başarısız/sohbet kaydı reddi, Mock'ta LogId yok); `WebSmokeTests` (servisler DI'dan çözülür,
  `/evaluation` ve `/evaluation/survey` 200). `dotnet build` 0 uyarı.

**Varsayımlar**: SUS Türkçe metinleri için yayımlanmış bir çevirinin kelimesi kelimesine metnine güvenilir biçimde erişemedim;
maddeler Brooke (1996) orijinaline sadık kendi çevirimizdir (olumlu/olumsuz madde sırası korunur). Raporda "Türkçe uyarlama,
geçerlik çalışması yapılmamıştır" diye yazılmalı; istenirse yayımlanmış Türkçe SUS (ör. Demirkol ve Şeneler, 2018) metniyle
değiştirilir (`SurveyQuestionnaire.Version` artırılarak). Bangor sıfatı için eşik = sıfatın makaledeki ortalama puanı (puan o
ortalamaya ulaştıysa sıfat verilir; yaygın sınıflama). Ölçek etiketleri 1 "Kesinlikle katılmıyorum" … 5 "Kesinlikle katılıyorum".
Katılımcı kodu başına tek cevap (tekrar test gerekiyorsa yeni kod). What-if kaydı proje silinse de kalır (AiAnalysisLog gibi).
Anlaşılırlık puanı yalnız Evet/Hayır seçildikten sonra verilebilir. CSV'de ayırıcı virgül (Excel Türkçe yerel ayarında "Veri →
Metinden" ile açılır; R/Python doğrudan okur).

**Bilinen sorunlar**: Arayüz SQL Server olmadan tarayıcıda etkileşimli olarak denenmedi (derleme, DI ve sayfa yanıtı smoke testi
var). RQ2 özellik önemi yalnız bu uygulama oturumunda deney çalıştırıldıysa vardır (rapor bellekte; Fikir Havuzu'nda kalıcı
saklama). What-if'te yöneticinin "seçtiği" senaryo kaydedilmez (yalnız çalıştırmalar). Geliştirici/deneme kullanımı ile
katılımcı kullanımı kayıtlarda ayrılmaz (Tur 5b'deki `EvaluationRunId` / katılımcı oturumu ile ele alınmalı). Hoffman açıklama
memnuniyeti ölçeği ve görev süreleri eklenmedi (Fikir Havuzu).

**Sıradaki adım**: Tur 5b — sağlayıcı karşılaştırma koşucusu (`eval-v1`, `EvaluationRunId`, token kullanımı), tohumlanmış eksik
iş (kural vs hibrit recall) deneyi, RQ1 erken uyarı süresi ve çok tohumlu deney (ortalama ± SS); ardından 5–10 kişilik kullanıcı testi.

---

## 2026-10-08 (22) — Ekip turu 4b: demo projesi

Kapsam: `docs/team/ANALIZ.md` → "Tur 4b — demo" (ANALIZ madde 3 demo + madde 4'ün snapshot kısmı). Çok tohumlu deney,
değerlendirme sayfası ve CSV'ler sonraki turlara kaldı.

- **Demo projesi** (`Application/Demo/DemoScenario.cs`, `DemoProjectSeeder.cs`; karar D29): "Mobile Banking Modernization",
  gerçek servislerin (ProjectService, PersonService, WorkItemService, DependencyService, `ScheduleService.ApplyAsync`,
  `ProjectStatusService.GetAsync`) geriye alınmış saatle (`DemoClock : TimeProvider`, yeni paket yok) yeniden oynatılmasıyla
  üretilir. Proje bu haftanın pazartesisinden 9 hafta önce başlar; ilk gün plan uygulanır ve baseline alınır; her cuma
  (bugünden önce) ve bugün ilerleme girilir (StatusUpdate) ve durum hesaplanır (günlük snapshot + ML tahmini).
  - Ekip 6 kişi (Elif Kaya, Murat Demir, Zeynep Arslan, Can Yıldız, Selin Aydın, Burak Şahin; 950–1.400 TRY/saat).
  - 35 iş (8 üst iş + 24 baseline yaprak işi + 3 sonradan eklenen), 30 bağımlılık; baseline 2.024 saat / 2.534.800 TRY,
    planlanan bitiş 25.12.2026 (bugün 08.10.2026 için), hedef 08.01.2027, bütçe 2.900.000 TRY.
  - Hikâye: hafta 4'te QR ile ödeme + sadakat ekranı eklenir (kapsam +%10,6, uyarı eşiği aşılır), hafta 5'ten itibaren
    "Kart işlemleri ve çekirdek bankacılık bağlantısı" bloke, hafta 6'da "Akıllı saat (Apple Watch) eklentisi" iptal
    (kapsam dışı). CI/CD, UAT ve dokümantasyon bilerek yok → kural katmanı tam bu 3 işi bulur.
  - İlerleme: baseline penceresi × ekip hızı (0,9 ± %5, tohum 2026); öncülü bitmeyen iş ilerlemez; harcanan saat =
    kazanılan × 1,05–1,20. 08.10.2026 için son durum: **SPI(t) 0,88**, SPI 0,81, CPI 0,90, **%41,4** tamamlandı,
    sağlık **88,3 → "Dikkat"** (kritik uyarılar: hedef tarih riski — EVM tahmini 15.01.2027, planlanan bitişi geçmiş işler),
    EAC maliyet ≈ 2,72 milyon TRY; 10 snapshot; işler: 7 bitti, 8 devam (3 eklenen iş %50), 1 bloke, 1 iptal, 18 başlamadı (8 üst iş dahil).
  - LLM çağrılmaz; Mock modda çalışır. Aynı adlı proje varsa ikinci kopya açılmaz (Türkçe hata + "Demo projesini aç" bağlantısı).
  - Sohbet başlığı "Demo · Mobile Banking Modernization" (projeye bağlı; sohbet mesajı yok).
- **Ana sayfa** (`Home.razor`, `app.css`): "Demo projesini oluştur" butonu → `AppScope` ile seeder → sohbete gider.
- **Snapshot'ta ML tahmini** (`ProjectSnapshot`, `Configurations`, `ProjectStatusService`): `DelayProbability` (decimal(5,4)) ve
  `MlForecastFinish` (date). EVM tahmini bitiş zaten `ForecastFinish`. Tahmin artık snapshot yazımından **önce** hesaplanır;
  hız penceresi bugünden önceki snapshot'ları kullanır (eskiden bugünün snapshot'ı da okunuyordu ama pencere ≤ bugün−14 gün
  olduğu için sonuç değişmez). Rapor geçmişi yine bugünün noktasını içerir.
- **DB**: yeni migration `20261008174258_AddSnapshotDelayPrediction` (iki nullable sütun). Eski migration'lar değişmedi;
  `has-pending-model-changes` → "No changes".
- **Testler 263/263** (249'dan +14): `DemoSeederTests` — hikâye entegrasyon testi (tek baseline, 10 snapshot aynı baseline ve
  ML olasılığıyla, 1 bloke + 1 iptal, kapsam büyümesi > 0 ve descope > 0, SPI(t) 0,85–0,90, bloke ve kapsam uyarısı, kural
  katmanı tam olarak `ci-cd, uat, documentation`), determinizm + ikinci oluşturmanın reddi, 3 farklı gün (pzt/cuma/cmt),
  `DemoProgress.PercentAt` 7 elle hesaplanmış vaka, `ActualHours` 4 vaka; durum servisi testinde snapshot'ın EVM/ML tahmin
  alanları; DI smoke testi. `FakeDelayPredictor`'a isteğe bağlı `Finish` eklendi (varsayılan null, eski davranış).
  `dotnet build` 0 uyarı.

**Varsayımlar**: `CreatedAt`/`UpdatedAt` gerçek saati kullanır (`AppDbContext`); baseline ve kayıtların oluşturulma zamanı
"bugün" görünür (StatusUpdate ve snapshot tarihleri doğru, geçmiş). Durum girişleri cuma 18:00, proje kurulumu pazartesi 09:00
(yerel saat). Hafta sonu açılırsa bu haftanın cuması da girilir (11 snapshot). Demo senaryosu kod içinde sabit (şablon kataloğu
gibi sürümlü veri). Üst işlerin tahmini eforu alt işlerinin toplamıdır. Baseline sonrası eklenen işler haftada %10 ilerler.

**Bilinen sorunlar**: Arayüz SQL Server olmadan tarayıcıda çalıştırılmadı (yalnız derleme + DI smoke testi). Uygulamada model
dosyası yoksa ilk demo oluşturma ML modelini eğitir (birkaç saniye). Demo sohbeti projeyle silinmeden tekrar oluşturulamaz.
ML olasılığı demo için gösterimdir, doğrulama değildir (model sentetik veriyle eğitildi, D21). Haftalık ilerleme girişi
StatusUpdate'leri `WorkItemService` üzerinden yazar; AiAction kaydı oluşmaz (öneri kartı kullanılmadı, RQ4 verisini kirletmez).

**Sıradaki adım**: Değerlendirme sayfası ve RQ CSV'leri (snapshot zaman çizelgesi `date,spi,spi_t,evm_forecast,ml_probability,
ml_forecast`), çok tohumlu deney, SUS/Likert formu, what-if kaydı + "anlaşılır mı?", sağlayıcı karşılaştırma koşucusu.

---

## 2026-10-08 (21) — Ekip turu 4a: hata düzeltmeleri

Kapsam: `docs/team/ANALIZ.md` → "Tur 4a — hatalar" (H1–H6), kanıtlar TEST_PAZAR Q1, Q2, Q5, Q6, Q8, Q10, Q12 ve ANALIZ madde 1–2.
Tur 4b (demo) başlatılmadı.

- **H1 — Biten projede SPI(t)** (`EarnedValue.cs`, `ProjectStatusService.cs`): `EvmProgress.CompletedOn` eklendi. EV ≥ BAC olunca
  AT, kalan işlerin en geç tamamlanma gününde donar (SPI(t) = PD / gerçek süre, tahmini bitiş = tamamlanma günü). Tamamlanma günü
  `StatusUpdate` geçmişinden: son kesintisiz Bitti/%100 dizisinin ilk günü (`EarnedValue.CompletedOn`; Bitti işe sonradan saat
  girilmesi günü değiştirmez). Snapshot'a doğru `SpiTime` yazılır.
- **H2 — Silme → iptal** (`WorkItemService.DeleteAsync/PreviewDeleteAsync`, `AiActionService`, `AiTools`): son baseline'da olup
  kendisinin/alt işinin ilerlemesi veya harcanan saati olan iş silinmez; bitmemiş işler İptal'e çevrilir (Bitti işler kalır,
  hepsi bitmişse Türkçe hata → kart oluşmaz). Kart metni: "İşi iptal et (silinmez): B · baseline'da ve ilerlemesi/harcaması var;
  …", sonuç "İş iptal edildi (… silinmedi; kapsam dışı sayılır)." İlerlemesi olmayan iş yine silinir; baseline'da olup projede
  olmayan iş `ProjectStatusService`'te iptal gibi kapsam dışı sayılır (`DescopedHours`, kapsam büyümesi de buna göre). Karar D27.
- **H3 — NumberGuard** (`NumberGuard.cs`): kanıttaki virgüllü sayı Türkçe ondalık ("0,87" artık 87 değil), "[" ile başlayan
  virgüllü dizi JSON listesi (`[8,16,24]` → 8, 16, 24; eskiden 81624 oluyordu), "1.250.000"/"250.000" hem JSON hem Türkçe okunur.
  "bin/milyon/milyar" çarpanları cevapta ve kanıtta tanınır; "1,2 milyon" ↔ 1.200.000, "1,3 milyon" ↔ 1.250.000 (birime yuvarlama);
  çarpanlı sayı ≤ 10 muafiyetine girmez ("2 milyon" kontrol edilir). D23 testleri yeşil.
- **H4 — RQ4 veri bütünlüğü** (`AiAction`, `Configurations`, `ChatService`, `AiActionService`, `Experiments.razor`, migration):
  geçmiş temizlenince yalnız bekleyen kartlar silinir, karara bağlananlar kalır (`ChatMessageId = null`); sohbet silinince
  `ChatSessionId = null` (FK `SET NULL`). `ApplyAllPendingAsync` kartları `DecidedInBulk = true` işaretler. `SourceAcceptance`:
  `AppliedInBulk` + `IndividualAcceptanceRate`; Deneyler tablosunda "Toplu uygulanan" ve "Kabul oranı (tek tek)" sütunları. Karar D28.
- **H5 — Hibrit tekrar eleme** (`HybridMissingWork`, `LlmMissingWorkSchema`, `MissingWorkService`, `ChatService`,
  `ReadOnlyToolHandler`): tek anlamlı kelimelik ad yalnız tam eşitlikte eler ("Test" ≠ "Güvenlik testi", "API" ≠ "API
  dokümantasyonu"); kök eşleşmesinde ek en çok 4 harf ("veri" ≠ "veritabanı", "test" ~ "testleri"). Üst sınırı aşan öneri
  `DroppedSuggestion(DuplicateOf = null, OverLimit)` olarak kayda girer. 10'dan fazla madde cevabı geçersiz kılmaz: ilk 10 okunur,
  kesilen sayı `Truncated` (kayıtta `SchemaValid = false`). Kısayol cevabı: "Tekrar sayılıp elenen AI önerileri (n): X (≈ Y)" ve
  "Üst sınır nedeniyle gösterilmeyen AI önerisi: n (…)"; araç çıktısında `aiLayer.droppedAsDuplicate / notShownOverLimit /
  truncatedCount`; `ResultJson`'a `truncated`.
- **H6** — `IChatModel.ProviderKey` ("Gemini/model", "Claude/model", "mock"); yorum önbelleği özeti
  `tür | prompt sürümü | sağlayıcı/model | girdi`. BAC = 0 (tüm kapsam iptal) iken SPI/SPI(t)/CPI/EAC null → Durum kartında "—".
- **DB**: yeni migration `20261008172727_PreserveAiActionsAndBulkDecision` (AiActions.ChatSessionId nullable + FK SET NULL,
  `DecidedInBulk bit not null default 0`). Eski migration'lar değişmedi; `has-pending-model-changes` → "No changes".
- **Testler 249/249** (213'ten +36): EVM birim 5 (zamanında bitiş → 1, 2 gün geç → 5/7 = 0,71 ve sabit kalır, iptalli bitiş → 1,
  tamamlanma günü, BAC = 0 → CPI null), durum entegrasyonu 3 (AT donar + snapshot, silme kartı → iptal + AC korunur, silinen
  baseline işi kapsam dışı), NumberGuard 17 (Türkçe kanıt 7 + 2 negatif, çarpan 6 + 3 negatif), kabul oranı 1 (2 tek + 1 red +
  3 toplu → 5/6 ve 2/3) + entegrasyon 1 (temizle/sil sonrası sayılar aynı, toplu bayrak), hibrit 8 yeni ad vakası + kesme + cevap
  metni, önbellek sağlayıcı 1. `dotnet build` 0 uyarı.
- **Bilerek değişen test beklentileri**: `IsSameWork("Test", "Güvenlik testi")` true → false (H5 kuralı); Filter testinde üst sınır
  önerisi artık `Dropped`'ta; "çok madde → geçersiz" testi "kesilir" testine dönüştü; "87 bin TL" artık "87 bin" olarak işaretlenir
  (çarpan okunuyor, değer yine doğrulanamıyor); geçmiş temizleme / proje+sohbet silme testleri artık karara bağlanmış kartların
  kaldığını doğruluyor (H4).

**Varsayımlar**: "İlerleme/harcama var" = %tamamlanma > 0, harcanan saat > 0 veya Bitti (yalnız son baseline'daki işler için).
İptal edilen alt ağaçta Bitti işler korunur (iptal EV'yi silerdi). Tamamlanma günü plan başlangıcından önceyse tutarsız kayıt
sayılıp durum günü kullanılır. Kanıtta tek gruplu "1.500" hem 1,5 hem 1500 kabul edilir (biraz gevşek, Türkçe metin kanıtı için
gerekli). Kök eki sınırı 4 harf seçildi (Q6 ≤ 3 önermişti; Türkçe çoğul+iyelik "leri" kaçmasın). Gemini'nin otomatik yedek modele
geçmesi önbellek anahtarını değiştirmez (ayarlı model esas).

**Bilinen sorunlar**: NumberGuard yön kelimeleri (geride/ileride, erken/geç) ve ≤ 10 tam sayılar (gün/kişi birimi) bu turda yok
(TEST_PAZAR Q3/Q4). Migration SQL Server'da çalıştırılmadı (yalnız SQLite testleri); FK `SET NULL` ChatSessions → AiActions tek
basamaklı yol (ChatMessages → AiActions NO ACTION) olduğu için çoklu cascade hatası beklenmiyor. Sohbetsiz kalan kartlar bir
projeye bağlanamıyor (AiAction'da ProjectId yok). Kapsam tamamen iptalken ayrı "bilgi" uyarısı yok (Fikir Havuzu). Q8'deki büyüklük
harf duyarlılığı ve "(M)" gösterimi bu turda değişmedi. Arayüz değişikliği (Deneyler sütunları) SQL Server olmadan tarayıcıda
görülemedi; bileşen derleniyor.

**Sıradaki adım**: Tur 4b — demo projesi "Mobile Banking Modernization" (ANALIZ madde 3) ve snapshot'a ML olasılığı/tahmini
(madde 4, migration).

---

## 2026-10-08 (20) — Ekip turu 3: hibrit eksik iş önerisi

Kapsam: `docs/team/ANALIZ.md` → "Lider kararları ve Tur 3 kapsamı": madde 6 (lider kararları 1–5 aynen). Ollama bu turda yok.

- **LLM katmanı** (`Application/MissingWork`): `MissingWorkService.CheckHybridAsync` önce kural katmanını (şablonlar) çalıştırır,
  AI bağlıysa `IChatModel.CompleteJsonAsync` ile şablonların kapsamadığı ek işleri ister. Girdi yalnız özet JSON: proje adı/tipi/
  açıklaması, mevcut iş adları (+faz, en fazla `MaxContextWorkItems`), kural önerileri, kapsanan şablon adları. Prompt
  `ChatPrompts.MissingWorkSystem`, sürüm `missing-work-v1`. Şema + C# doğrulayıcı `LlmMissingWorkSchema` (ad, faz, tek beceri,
  gerekçe, büyüklük S/M/L; enum'lar ve `additionalProperties=false`); üst yapı bozuksa LLM önerisi yok, tek madde bozuksa
  (saat gibi ek alan, bilinmeyen faz/beceri/büyüklük, boş ad) yalnız o düşer.
- **Sayı yok**: saat `MissingWork:SizeHours` ayarından (S 8 / M 24 / L 80, `MissingWorkOptions.HoursFor`). Ad/gerekçedeki sayılar
  NumberGuard ile girdiye karşı kontrol edilir; doğrulanamayan varsa cevapta işaretlenir ve kayda yazılır.
- **Tekrar eleme** (`HybridMissingWork.Filter` / `IsSameWork`): `MissingWorkDetector.Normalize` ile sadeleştirilmiş ad eşitliği veya
  kısa adın tüm anlamlı kelimelerinin uzun adda (aynen ya da ≥4 harfli ortak kökle, "test" ~ "testi"; "ve/ile/için" yok sayılır)
  geçmesi. Mevcut işler, kural önerileri ve LLM'in kendi tekrarları elenir; en fazla `MaxLlmSuggestions` (5).
- **Kaynak etiketi C#'ta**: "Eksik iş var mı?" kısayolu artık sohbet modeline gitmez; `ChatService.CheckMissingWorkAsync` kartları
  doğrudan oluşturur — önce şablon işleri + bağımlılıkları (`Source = Rule`), sonra LLM ek işleri (`Source = Llm`); cevap metni
  veriden üretilir (şablon listesi, LLM ad/gerekçe, plana etkisi). Sohbet modelinin kartlarında (`check_missing_work` aracı
  artık hibrit: `missing` [source rule] + `aiSuggestions` [source llm] + `aiLayer`) `AiActionService.ProposeAsync` kaynağı
  `HybridMissingWork.ResolveSource` ile belirler: ad kural önerisine eşit → Rule, projenin son başarılı LLM katmanı kaydındaki
  öneriye eşit → Llm, şablonun önerdiği bağımlılık → Rule, diğer tüm sohbet kartları → User. Kartta "Şablon"/"AI" rozeti.
- **Mock modu**: yalnız kural katmanı; cevapta "AI ek önerileri için ⚙ Ayarlar'dan API anahtarı ekleyin…" notu. LLM hatası /
  zaman aşımı / şema dışı cevapta kural sonucu yine döner (Türkçe not).
- **Denetim**: her LLM çağrısı `AiAnalysisLog` (`Kind = MissingWork`; model, prompt sürümü, bağlam uzunluğu, şema geçerli mi,
  sonuç, süre, doğrulanamayan sayılar, `ResultJson` = kalan + elenen öneriler).
- **Ölçüm**: `AiActionService.GetAcceptanceBySourceAsync` + `SourceAcceptance.Compute`; Deneyler sayfasında kaynağa göre tablo
  (toplam, uygulandı, reddedildi, hata, bekliyor, kabul oranı = Uygulandı / (Uygulandı + Reddedildi)).
- **Sohbet prompt'u** `chat-v9`: "kendi tahminine göre eksik iş uydurma" kuralı hibrit araca göre güncellendi (adı değiştirmeden
  öner, kaynak iddiasında bulunma, aiLayer.note'u ilet).
- **DB**: migration yok. `AiAnalysisKind.MissingWork` metin olarak saklanıyor (nvarchar(30)); `dotnet ef migrations
  has-pending-model-changes` → "No changes have been made to the model since the last migration". Karar: D26.
- Testler **213/213** (+38; 175'ten): birim 30 (ad benzerliği 8, büyüklük → saat, eleme + üst sınır, kaynak belirleme, şema geçerli/
  üst yapı geçersiz 6/çok madde/madde düşürme 9/sağlayıcı şeması, kabul oranı elle örnek 3/(3+1)=0,75 ve 1/(1+1)=0,5), entegrasyon 7
  (kısayol: kural + LLM kartları, KVKK M → 24 s, Ödeme S → 8 s, tekrarlar düşer, kayıt; Mock; model hatası; şema dışı; etkiye LLM
  saatleri dahil; sohbet aracı kaynak etiketleri [model "llm" iddia etse de User]; kabul oranı), DI/ayar çözümleme 1.
  `ChatOnlyModel.CompleteJsonAsync` artık `ChatModelException` atıyor (hibrit katman kural sonucuna düşsün). `dotnet build` 0 uyarı.

**Varsayımlar**: Kural adıyla eşleşen kart, kullanıcı aynı işi kendisi istese de `Rule` sayılır (lider kararı 3: ad eşleşmesi).
Sohbet kartlarında eşleşme yalnız sadeleştirilmiş ad eşitliğidir (model adı değiştirirse `User`). LLM ekleri plana etkide ardılsız
eklenir. LLM önerisinin gerekçesi, kart uygulanırsa işin açıklaması olur. Kabul oranında "Hata" (uygulanmak istenip başarısız) ve
bekleyen kartlar paydaya girmez. Kısayol LLM sohbet turu açmaz; yalnız JSON çağrısı yapar (daha ucuz).

**Bilinen sorunlar**: Arayüz (kısayol, rozet, Deneyler tablosu) SQL Server olmadan bu ortamda tarayıcıda görülemedi; bileşenler
derleniyor, servis katmanı testli. Gemini/Claude'un bu şemadaki `enum` alanlarını kabul ettiği gerçek API ile denenmedi; reddederse
kullanıcı kural önerilerini ve Türkçe notu görür, kayıt `ModelError` olur. Ad benzerliği temkinlidir: tek kelimelik mevcut iş
("Test") benzer LLM önerilerini ("Güvenlik testi") de eler. NumberGuard yuvarlama sınırı (Tur 1) aynen geçerli.

**Sıradaki adım**: Faz 9 — demo projesi ("Mobile Banking Modernization"), RQ1–RQ4 ölçümleri (kaynağa göre kabul oranı dahil),
sağlayıcı karşılaştırması (gerekirse opsiyonel Ollama); gerçek anahtarla hibrit eksik işin elle denenmesi.

---

## 2026-10-08 (19) — Ekip turu 2: AI analiz yorumları

Kapsam: `docs/team/ANALIZ.md` → "Lider kararları ve Tur 2 kapsamı": madde 3, 4, 5, 7 (lider kararları 1, 2, 4, 5 aynen).

- **Madde 3 — JSON şemalı model çağrısı**: `IChatModel`'e `IsConfigured` ve `CompleteJsonAsync(ChatJsonRequest)` eklendi.
  Gemini: araçsız istek, `generationConfig.responseMimeType = application/json` + `responseJsonSchema`; düşünce parçaları atlanır;
  model kapatılmış/yoğun yedeği sohbetle ortak (`SendWithFallbackAsync`'e çıkarıldı, davranış aynı). Claude: SDK 12.53.0'ın
  yapılandırılmış çıktısı `OutputConfig.Format = JsonOutputFormat { Schema }` (derlenerek doğrulandı; serileştirmede
  `"type":"json_schema"` testle kontrol edildi); hata çevirisi `CreateAsync`'e çıkarıldı. Mock: `IsConfigured = false`.
  Şema + C# doğrulayıcı: `Application/Ai/AnalysisCommentSchema.cs` (`summary`, `keyFindings[]`, `recommendedActions[]`,
  `caveats[]`; ek alan, eksik alan, metin olmayan madde, aşırı uzunluk/madde sayısı → geçersiz).
- **Madde 4/5 — Yorum kartları**: `Application/Ai/ProjectCommentService.cs` (proje + senaryo yorumu). Girdi
  `AnalysisPayloads` (get_project_status / simulate_what_if yükleri buraya taşındı → tek kaynak; durum yüküne `currency` eklendi;
  senaryo yorumu tüm karşılaştırmayı [mevcut + en fazla 4 senaryo] alır). Prompt'lar `ChatPrompts.ProjectCommentSystem` /
  `ScenarioCommentSystem`, sürüm `comment-v1`. Yorumdaki her sayı NumberGuard ile **yalnız bu girdiye** karşı kontrol edilir;
  doğrulanamayanlar kartta listelenir. Arayüz: ortak `Shared/AiCommentCard.razor` (yalnız gösterim), Durum sekmesinde uyarıların
  üstünde, What-if sekmesinde karşılaştırma tablosunun altında; "AI yorumu üret / Yeniden üret" butonu. Mock modda yalnız
  "AI bağlı değil — ⚙ Ayarlar'dan anahtar ekleyin" uyarısı. Şema dışı cevapta Türkçe hata, yorum gösterilmez.
- **Madde 7 — Audit**: yeni `AiAnalysisLog` tablosu (tür, proje/sohbet/mesaj id, prompt sürümü, model, çağrılan araçlar,
  bağlam karakter uzunluğu, doğrulanamayan sayı adedi + listesi, şema geçerli mi, sonuç, hata, süre ms, girdi özeti, yorum JSON'u).
  Her sohbet turu (`ChatService`) ve her yorum üretimi kaydedilir. Önbellek: aynı proje + tür + girdi özeti (SHA-256; prompt sürümü
  dahil) için son başarılı yorum, panel açılınca LLM çağrılmadan gösterilir.
- **DB**: tek migration `20261008074127_AddAiAnalysisLogAndActionSource` — `AiActions.Source` (nvarchar(20), mevcut kayıtlar
  `Unknown`) + `AiAnalysisLogs` tablosu (index: ProjectId, Kind, InputHash). Karar: D25.
- Testler **175/175** (+25; 150'den): şema doğrulayıcı (11), Gemini JSON çağrısı (3: istek gövdesi, boş aday, yedek model),
  Claude çıktı biçimi (1), proje yorumu (7: sayılar girdiden → temiz; uydurma "137" işaretlenir; önbellek; Mock; şema dışı; model hatası),
  senaryo yorumu (1: 2 senaryo, P80 farkı + olasılık girdiyle aynı, uydurma sayı işaretlenir), sohbet audit (1: araçlar, NumberGuard
  sayısı = kayıt, hata sonucu), DI çözümleme (1). `dotnet build` 0 uyarı / 0 hata.

**Varsayımlar**: `AiAction.Source` bu turda yalnız alan olarak eklendi; sohbetten gelen öneriler `Unknown` kalır (kural/LLM
ayrımı madde 6'da, hibrit eksik işte yapılacak). Audit kayıtları proje/sohbet silinince silinmez (yabancı anahtar yok; araştırma
ölçümü kaybolmasın). Durum yorumu girdisi `statusDate` içerdiğinden önbellek her gün yenilenir. Kart, panelin yüklediği durum
raporunu yorumlar (yeniden hesaplamaz, snapshot yazmaz). Yorum şemasında madde sınırı 8 (prompt 5 ister); sınırı aşan cevap geçersiz.

**Bilinen sorunlar**: Arayüz SQL Server olmadan bu ortamda çalıştırılıp tarayıcıda görülemedi; bileşenler derleniyor ve servis
katmanı testli, kartın görünümü ilk yerel çalıştırmada kontrol edilmeli. Gemini `responseJsonSchema` ve Claude structured output
gerçek API'yle denenmedi (testler gerçek API çağırmaz); sağlayıcı şemayı reddederse kullanıcı Türkçe hata görür, kayıt `ModelError`
olur. NumberGuard yuvarlama sınırı (Tur 1 bilinen sorunu) aynen geçerli.

**Sıradaki adım**: Ekip turu 3 — madde 6 (hibrit eksik iş: LLM katmanı, `Source = Rule/Llm`), madde 8 (opsiyonel Ollama);
gerçek anahtarla yorum kartlarının elle denenmesi.

---

## 2026-10-08 (18) — Ekip turu 1: hata düzeltmeleri

Kapsam: `docs/team/ANALIZ.md` → "Lider birleştirmesi (Tur 1)" T1–T6 ([hata]). Faz 8 yorum kartları Tur 2'de.

- **T1 NumberGuard sayı aklama**: `ChatService` kanıtına artık yalnız bu turun mesajı (+ bağlam), önceki **kullanıcı**
  mesajları ve bu turun araç sonuçları giriyor; önceki asistan cevapları (uyarı satırı dahil) girmiyor. Test: 1. turda
  işaretlenen "137" 2. turda da işaretleniyor; kullanıcının önceki mesajındaki sayı kabul ediliyor.
- **T2 NumberGuard kuralları** (`Ai/NumberGuard.cs` yeniden düzenlendi): ×100/÷100 yalnız "%"/"yüzde" bitişikken;
  "5.12.2026", "05.12.2026", "5 Aralık 2026", "5 Aralık" (yılsız: gün+ay), ISO tarihler gün bazında; kanıttaki tarihlerin
  yılı bilinen sayı; saat ("14:30") atlanır; geçersiz tarih (31.02.2027) ve ayrıştırılamayan sayı benzeri ifade ("12,5,75")
  işaretlenir. Mevcut 5 InlineData + 2 test değişmeden yeşil.
- **T3 EVM iptal**: `EvmProgress.IsCancelled`; iptal edilen baseline işi BAC ve PV eğrisinden düşülür, `EvmResult.DescopedHours`
  olarak raporlanır (`get_project_status` → `evm.descopedHours`), harcanan saati AC'de kalır. Kapsam büyümesi de iptal düşülmüş
  baseline'a göre. Elle doğrulanan testler: B (24 s) iptal + A bitti → BAC 16, SPI 1, %100; hepsi iptal → BAC 0, hata yok;
  servis testi: hedef tarih riski uyarısı çıkmıyor.
- **T4 LLM zaman aşımı**: Gemini'de `HttpClient.Timeout` (TaskCanceledException, `ct` iptal değilken) →
  `ChatModelException("AI servisi zamanında cevap vermedi…")`; model listesi alınamazsa yedek arama `null` döner. Claude'da
  `HttpRequestException` ve zaman aşımı da çevriliyor. `ChatService` ek güvenlik ağı: çevrilmemiş zaman aşımı/bağlantı
  hatası da kullanıcıya dostça asistan mesajı olarak kaydedilir (sayfa çökmez). Ortak metinler `ChatModelMessages`.
  Testler: 50 ms zaman aşımlı gerçek `HttpClient` + cevap vermeyen handler; kullanıcı iptali zaman aşımı sayılmıyor;
  sohbet servisi seviyesinde TaskCanceledException.
- **T5 What-if doğrulama**: kişi ekle → haftalık saat 0 < h ≤ 168 (`ScenarioApplier.MaxWeeklyHours`), saatlik maliyet ≥ 0;
  kapasite değiştir → aynı üst sınır. `ResourceScheduler`: kapasitesi 0 olan sabit atanmış kişide ayrı uyarı
  ("'X' işine atanan Y kişisinin kapasitesi 0; iş kişisiz planlandı"), yanlış "becerisine sahip kişi yok" uyarısı verilmiyor.
- **T6 Yeniden baseline** (şema değişmedi): `ScheduleService.ApplyAsync` Bitti işlerin mevcut plan tarihlerini değiştirmiyor;
  başlamış işin daha erken plan başlangıcı korunuyor. Baseline'da başlamış/bitmiş işin tam eforu iki satıra ayrılıyor:
  kazanılmış kısım plan başlangıcından önce (eski tarihleriyle, en geç önceki iş günü), kalan kısım yeni pencerede.
  `EarnedValue` AC'yi iş başına bir kez sayıyor (satırlar gruplanıyor). Elle doğrulanan test: A 16 s bitti, B 40 s %50,
  9 Kasım'da yeniden plan → PV 42,67 / EV 36 / AC 36 / SPI 0,84 (eski hesap PV 29,33 → SPI 1,23); plan aynen uygulanınca
  11 Kasım'da SPI = SPI(t) = 1. Mevcut "Apply…baseline" testi 3 → 4 satır olarak güncellendi (DB %50 işi ikiye ayrıldı).
- Kararlar: D23 (NumberGuard kanıt/eşleşme), D24 (iptal = descope, yeniden baseline'da kazanılmış/kalan ayrımı).
- PLAN Fikir Havuzu'na 9 satır eklendi (lider listesi + analist fikir havuzu).
- Testler **150/150** (+35 vaka; 115'ten). `dotnet build` 0 uyarı / 0 hata. DB şeması / migration değişikliği yok.

**Varsayımlar**: İptal edilen işe harcanan saat gerçekleşmiş maliyettir (AC'de kalır, CPI'ı düşürür). Yeniden baseline
gününde (gün 0) SPI'ın 1'in biraz altında görünmesi doğaldır: durum günü o günün planlanan işini de içerir (ilk baseline'daki
davranışla aynı). Yılsız "15 Aralık" kanıttaki herhangi bir yılın aynı gün/ayıyla eşleşir. Ay adı eşleşmesi küçük/büyük harf
duyarsızdır ama "ARALIK" gibi büyük Türkçe "I" içeren yazımlar tanınmaz (nadir).

**Bilinen sorunlar**: NumberGuard yuvarlamayı hâlâ sınırsız kabul ediyor (0,8723 → "0,9"); "en fazla 1 basamak kayıp"
önerisi (TEST_PAZAR P2) meşru 2 basamaklı yuvarlamaları da reddedeceği için uygulanmadı — Faz 9'da etiketli cevap setiyle
ölçülüp karar verilmeli. Modelin kendi araç girdisi hâlâ kanıt sayılıyor (ANALIZ teknik borç; yorum kartlarında kanıt
sayılmamalı). Eski (bu düzeltmeden önce kaydedilmiş) baseline'lar yeniden hesaplanmaz; yarım iş içeren eski baseline'da
SPI yine yüksek görünür — yeniden baseline alınmalı. What-if performansı (P7) ve Brooks mentorluk yükünün beceriden bağımsız
olması (P9 ikinci yarı) bu turda ele alınmadı.

**Sıradaki adım**: Ekip turu 2 — Faz 8: JSON şemalı model çağrısı (`IChatModel` genişletmesi), proje yorumu ve senaryo
yorumu kartları (NumberGuard ile), ardından hibrit eksik iş ve analiz audit'i.

---

## 2026-10-07 (17) — Faz 7: What-if (senaryo, Monte Carlo, Brooks etkisi)

- `Planning/ResourceScheduler`: `PlanResource`'a gün bazlı kapasite pencereleri (`CapacityWindow`, çarpımsal). Pencere
  verilmezse davranış aynı (mevcut testler değişmeden geçti). `ScheduleService.BuildInputAsync` what-if için plan girdisi verir.
- `Application/WhatIf`: `ScenarioApplier` (kişi ekle [sayı, beceri, kapasite, katılım tarihi] / çıkar [sabit atamaları
  serbest kalır], kapasite değiştir, iş çıkar [alt işleriyle; öncüller ardıllara aktarılır], hedef tarih değiştir; Brooks
  pencereleri), `MonteCarlo` (üçgen dağılım ters CDF, SplitMix64 ile (tohum, tur, iş) bazlı belirlenimci sayılar, en yakın sıra
  yüzdeliği, bitiş CDF'i), `WhatIfService` (mevcut plan + en fazla 4 senaryo, P80 farkı). Ayarlar: `WhatIf` bölümü (D22).
- AI: salt okunur `simulate_what_if` aracı (düz alanlar: eklenecek kişi sayısı/beceri/kapasite/katılım, çıkarılacak kişi,
  kapasite değişimi, çıkarılacak iş, yeni hedef; adlar id'ye çevrilir). `ReadOnlyToolHandler.ExecuteAsync` artık araç
  girdisini de alıyor. Prompt chat-v8.
- Arayüz: proje panelinde **What-if** sekmesi: senaryo kartları (değişiklik ekle/sil), karşılaştırma tablosu (plan/P50/P80
  bitiş, hedef, hedefe yetişme olasılığı ikon+metin, P80 maliyet, P80 farkı), bitiş olasılığı eğrisi (seri renkleri sabit
  sırada; 5 renk doğrulayıcıdan geçti, kontrast uyarısı tablo görünümüyle karşılanıyor), hedef çizgisi, üzerine gelince değerler.
- Testler 115/115 (+10): kapasite pencereleri, Brooks (tek kişi + iki 80 s iş: yeni kişi ilk 4 haftada bitişi hızlandırmıyor
  — 20 gün; ısınmasız 10 gün), geç katılım, bağımlılık zinciri korunarak iş çıkarma, kişi çıkarma/kapasite/hedef, üçgen
  dağılım ve yüzdelik elle değerleri, belirsizliksiz Monte Carlo = deterministik plan, tekrarlanabilirlik ve P50 ≤ P80 ≤ P90,
  servis (kapsam azaltma ve süre uzatma), AI aracının ad çözümü ve bilinmeyen kişi hatası.
- Görsel kontrol (Playwright, SQLite kopya): iki senaryo (+1 backend; iş çıkar + hedef uzat), tablo, eğri, tooltip; konsol hatası yok.
  Küçük demo projesinde +1 kişi P80'i 2 iş günü geciktirdi (ısınma süresi proje süresinden uzun — Brooks etkisi).

**Varsayımlar**: Bir iş tek kişiye atanır (bölünmez); bu yüzden kişi eklemek sadece paralel işler varsa hızlandırır.
Belirsizlik yalnızca kalan eforda (bağımlılık/kişi değişikliği rastgele değil). Yeni kişinin saatlik maliyeti verilmezse ekip
ortalaması. Katılım tarihi verilmezse plan başlangıcı.

**Bilinen sorunlar**: Grafikte hedef çizgisi mevcut planın hedefidir; senaryoya özel hedef tabloda gösterilir.
Senaryolar kaydedilmiyor (sayfadan çıkınca kaybolur) — fikir havuzunda.

**Sıradaki adım**: Faz 8 — AI analiz yorumları: proje ve senaryo yorumu (EVM/ML/Monte Carlo sonuçlarını açıklayan, JSON
şemalı ve sayı doğrulamalı yorum kartı), eksik iş önerisinin LLM katmanı (hibrit), analiz cevapları için audit.

---

## 2026-10-07 (16) — Faz 6: Veri ve ML (gecikme tahmini, EVM ile karşılaştırma)

- Yeni paketler: `Microsoft.ML` 5.0.0 ve `Microsoft.ML.FastTree` 5.0.0 (Infrastructure). Gerekçe: D7 kararı ML'in uygulama
  içinde ML.NET ile yapılmasını öngörüyor; LogisticRegression/FastTree/FastForest elle yazmak hem riskli hem gereksiz.
  FastTree ayrı pakette olduğu için ikisi birden gerekli.
- `Application/Ml`: `SyntheticProjectGenerator` (haftalık ayrık simülasyon; gizli: ekip verimliliği, tahmin iyimserliği,
  kapsam oynaklığı, engel oranı; gürültü: izin/kullanılabilirlik, devir, raporlama; "%90 sendromu": ilerleme tahmini efora göre
  raporlanır, gerçek büyüklük ilerledikçe ortaya çıkar), `DelayFeatures`, `ClassificationMetrics` (doğruluk, kesinlik,
  duyarlılık, F1, AUC, MAE), `DelayExperiment` (proje bazlı ayrım, EVM kuralı ve ML aynı test satırlarında, kontrol noktası
  bazında; permütasyon önemi), `DelayFeatureBuilder` (gerçek projeden aynı özellikler; son 2 hafta hızı snapshot'lardan),
  `DelayPredictionService` (tekil; kayıtlı modeli yükler, yoksa eğitir).
- `Infrastructure/Ml`: `MlNetDelayLearner` (LbfgsLogisticRegression + normalizasyon, FastTree, FastForest + Platt kalibrasyonu,
  FastTree regresyonu), `FileDelayModelStore` (`App_Data/models`: classifier.zip, regressor.zip, model.json; veri sürümü
  değişirse yeniden eğitilir). `.gitignore`'a `App_Data/` eklendi.
- Arayüz: Durum sekmesinde **Gecikme olasılığı (ML)** kartı (olasılık, risk ikon+metin, ML ve EVM tahmini bitiş, hedef,
  model ve test AUC; eğitim aralığı dışında uyarı). Yeni **Deneyler (ML)** sayfası: yeniden eğit, sonuç tablosu
  (★ en iyi F1), özellik önemi çubukları, CSV indir. AI `get_project_status` cevabına `mlDelayPrediction` eklendi.
- İlk sonuçlar (400 proje, tohum 42, test 120 proje / 358 satır, geciken oranı %63,2):
  EVM F1 0,525 / 0,551 / 0,697 (%25/%50/%75), kesinliği yüksek (0,93–1,00) ama duyarlılığı düşük (0,37–0,54) — gecikmeyi geç
  fark ediyor. ML F1 0,77 / 0,86 / 0,87; tümünde LogisticRegression F1 0,830, AUC 0,877 (EVM AUC 0,852). Süre MAE: ML 0,191,
  EVM 0,264. En önemli göstergeler: CPI, tamamlanma, kapsam büyümesi (RQ1, RQ2 için ilk kanıt — sentetik veri sınırlılığı raporda
  belirtilmeli).
- Testler 105/105: metriklerin elle hesabı, üretecin tohumla tekrarlanabilirliği ve kontrol noktaları, gizli değişkenin
  sonuca etkisi, proje bazlı ayrımda çakışma olmaması, permütasyon öneminin kullanılan özelliği bulması, özellik oluşturucunun
  2 haftalık penceresi, ML.NET deneyinin şanstan iyi olması ve modelin kaydet/yükle sonrası aynı tahmini vermesi, durum
  servisinin tahmin servisine doğru özellikleri göndermesi.
- Görsel kontrol (Playwright, SQLite kopya): Durum kartı ve Deneyler sayfası, CSV indirme; konsol hatası yok.

**Varsayımlar**: Bloke payı gerçek projede "bloke işlerin kalan efor payı", simülasyonda "engellerle kaybolan kapasite payı"
olarak ölçülür (yakın anlam). Snapshot geçmişi 14 günden kısaysa son hız = SPI. Model ilk kullanımda eğitildiği için ilk Durum
açılışı birkaç saniye sürebilir. Eşikler: risk Orta ≥ %40, Yüksek ≥ %60 (`DelayPrediction` sabitleri); deney ayarları `Ml` bölümü.

**Bilinen sorunlar**: Model sentetik veriyle eğitildi; gerçek projelerde kalibrasyon doğrulanmadı. Küçük demo projelerinde
(ör. 4 haftalık) süre oranı tahmini uç değerlere gidebilir.

**Sıradaki adım**: Faz 7 — What-if (kişi ekle/çıkar, iş çıkar, kapasite/deadline), Monte Carlo P50/P80, Brooks etkisi.

---

## 2026-10-07 (15) — Faz 5: Takip ve analiz (EVM, AHP sağlık skoru, risk, S-eğrisi)

- `StatusUpdates` (her durum/%/saat değişikliği) ve `ProjectSnapshots` (proje × gün tekil) tabloları — migration
  `AddStatusHistoryAndSnapshots`. Faz 6 ML veri seti bu iki tablodan beslenecek.
- `Analytics/EarnedValue`: efor bazlı EVM + Earned Schedule (PV eğrisi işleri iş günlerine eşit yayar; ES doğrusal ara değer;
  tahmini bitiş = PD / SPI(t)); para birimi değerleri saat × saatlik maliyet. Baseline artık tam eforu saklar (D19).
- `Analytics/Ahp`: kuvvet yöntemiyle özvektör, λmax, CI, CR (Saaty RI). Varsayılan 5×5 matris tutarlı (CR ≈ 0,003).
- `ProjectHealth` (D20), `RiskRules`, `ProjectStatusService` (EVM + sağlık + uyarılar + günlük snapshot).
- AI: `get_project_status` salt okunur aracı; prompt chat-v6. `NumberGuard`: cevaptaki sayılar bağlam/araç sonuçlarıyla
  karşılaştırılır (Türkçe/ISO tarih, binlik/ondalık, yuvarlama, yüzde dönüşümü; ≤10 tam sayı ve WBS kodları serbest);
  bulunmayanlar cevap altında işaretlenir (D18). CLAUDE.md kuralı buna göre güncellendi.
- Arayüz: proje panelinde ilk sekme **Durum**: sağlık kartı (skor, seviye ikon+metin, AHP ağırlıklı bileşenler, CR),
  EVM kartları (SPI(t), CPI, tamamlanma, tahmini bitiş, EAC saat ve maliyet), uyarılar, S-eğrisi (PV/EV/AC, dataviz referans
  paletinin ilk üç rengi, 2px çizgi, açıklama + uç etiketleri, bugün çizgisi, üzerine gelince değerler; "Tablo olarak göster").
- Testler 98/98: EVM ve ES elle hesaplanan senaryo (PV 24, EV 22, AC 24, SPI(t) 0,92, tahmin 9 Kasım), proje bitince SPI'nin
  1'e dönüp SPI(t)'nin gecikmeyi göstermesi, AHP Saaty örneği (0,637/0,258/0,105, CR 0,033), tutarsız matris, sağlık/risk
  kuralları, NumberGuard, DB entegrasyonu (geçmiş kaydı, EVM, günlük tek snapshot).
- Görsel kontrol: test veritabanına geçmiş snapshot'lar eklenerek Durum sekmesi Playwright ile incelendi; bulunan sorunlar
  (kritik uyarıyla "İyi" görünmesi, ondalık biçimi, başlık odak çerçevesi) düzeltildi.

**Sıradaki adım**: Faz 6 — sentetik proje üreteci, haftalık snapshot veri seti, ML.NET gecikme modeli ve EVM ile karşılaştırma.

---

## 2026-10-07 (14) — Faz 4: Otomatik planlama (CPM + kaynak kısıtlı çizelge + baseline)

- `Planning/`: `WorkCalendar` (Pzt–Cum), `CriticalPath` (ileri/geri geçiş, bolluk, kritik yol, döngü tespiti),
  `ResourceScheduler` (seri çizelgeleme: öncülü bitenler arasından en küçük CPM-LS, eşitlikte öncelik; gereken beceriye sahip
  ve işi en erken bitirecek kişiye günlük kapasite aşılmadan), `ScheduleService` (DB'den girdi, önizleme, uygula, baseline).
- Girdi kuralları: sadece yaprak işler planlanır; üst işe verilen bağımlılık alt işlerine açılır; kalan efor =
  tahmini × (1 − %tamamlanma), "Bitti" = 0; iptal edilenler dışarıda; plan başlangıcı = max(proje başlangıcı, bugün).
- Varsayımlar (gün hassasiyeti): bağımlı iş, öncülü bittiği günün ertesi iş günü başlar; bir kişi aynı gün birden fazla
  bağımsız işe kalan kapasitesiyle çalışabilir; günlük kapasite = haftalık / 5; uygun kişi yoksa iş, günde HoursPerDay saatle
  kişisiz planlanır ve uyarı verilir; elle atanmış kişi korunur (beceri uymuyorsa uyarı).
- Yeni tablolar (migration `AddBaselines`): `Baselines`, `BaselineItems` (iş silinse de değişmeyen dondurulmuş plan).
- AI: `preview_schedule` (salt okunur; bitiş, sapma, kritik yol, doluluk, maliyet, uyarılar — sayılar koddan) ve
  `apply_schedule` (kart). Eksik iş kontrolü artık "eklenirse bitiş N iş günü uzar, +X saat, +Y maliyet" bilgisini de verir.
  Prompt chat-v5.
- Arayüz: proje paneli sekmeli (İşler · Plan (Gantt) · Ekip). Plan: özet kartlar, uyarılar, Gantt (kritik kırmızı, bolluklu mavi,
  kişisiz çizgili, üst iş siyah), kişi doluluk tablosu, "Planı uygula ve baseline kaydet".
- Testler 77/77: CPM ders kitabı örneği (elle hesap), çizelgeleme senaryoları (paralel kişi, yarı zamanlı kapasite, kritik öncelik,
  eksik beceri, sabit atama, maliyet/doluluk, hafta sonu), DB entegrasyonu (üst iş bağımlılığı açılımı, kalan efor, uygula + baseline,
  eksik iş etkisi, chat kartı). Arayüz Playwright ile denendi.

**Sıradaki adım**: Faz 5 — durum girişi geçmişi (StatusUpdate), snapshot, EVM (PV baseline'dan), sağlık skoru, risk uyarıları.

---

## 2026-10-07 (13) — Faz 3: Eksik iş kontrolü

Proje sahibi: "fazın sonraki adımlarına geç; proje değiştiyse gidişata göre sormadan yapıyı değiştir."
- Uyarlama: Plandaki TaskTemplate DB tablosu yerine kodda sürümlü katalog (`WorkTemplateCatalog`, templates-v1, 19 şablon,
  proje tipine göre filtre). Gerekçe: kullanıcı verisi değil sabit bilgi; test edilebilir, migration gerektirmez.
- `MissingWorkDetector`: Türkçe sadeleştirme (ı→i, ş→s…), çok kelimeli anahtar = alt metin, kısa (≤3) = tam kelime,
  diğerleri = kelime başı eşleşme. Eksik işler için "hangi mevcut işten önce bitmeli" önerisi (şablon `Before`).
- `check_missing_work` salt okunur AI aracı (`ReadOnlyToolHandler`): sonuç modele JSON döner, kart oluşturmaz; model eksikleri
  add_work_item / add_dependency kartlarıyla önerir (prompt chat-v4). Chat'te "Eksik iş var mı?" kısayolu.
- Gemini: parametresiz araçta şema gönderilmez (Gemini özelliksiz nesne şemasını kabul etmiyor).
- AI'a giden JSON artık Türkçe karakterleri kaçışlamıyor (okunaklı, daha az token).
- Değerlendirme (RQ4): eksiksiz web planından birer iş çıkarma → 15/15 doğru tespit, 0 yanlış pozitif (precision = recall = 1.0).
  Bu test sayesinde "SQL Server kurulumu"nun sunucu kurulumunu yanlışlıkla karşılaması bulunup düzeltildi.
- Varsayım: Kart kaynağı (kural mı serbest öneri mi) ayrıca etiketlenmiyor; şablon adlarıyla eşleştirilerek analiz edilebilir.
- Testler 63/63.

---

## 2026-10-07 (12) — Gemini yoğunluk (503) dayanıklılığı

Proje sahibinin lokal denemesi: anahtar çalışıyor (istek Google'a ulaştı), ancak `gemini-3.5-flash` 503 "high demand" döndü.
- Geçici hatalarda (503/429/500/504) artan beklemeyle tekrar deneme: `AI:RetryCount` (2), `AI:RetryDelayMs` (1500 → 3000).
- Hâlâ yoğunsa o tur için başka uygun Gemini modeline geçilir (önce tam "flash", yoksa "lite"); kalıcı değildir.
- Hiçbiri olmazsa Türkçe "Gemini şu an çok yoğun, birkaç dakika sonra tekrar deneyin" mesajı.
- Testler 54/54 (tekrar deneme başarısı, yoğunlukta model değişimi, alternatif yoksa mesaj).

---

## 2026-10-07 (11) — WBS numaraları, aç/kapat, sayfada düzenleme

Proje sahibi isteği: id yerine 4.1 gibi numaralar, +/− ile daraltma, sayfa az yer kaplasın, saat ve metinler sayfadan düzenlensin.
- `WorkItemTree` her satıra WBS kodu üretir (1, 1.2, 1.2.1; aynı seviyede oluşturulma sırası). Test eklendi.
- AI bağlamında her işin `wbs` alanı; kullanıcı "4.1'i güncelle" diyebilir (prompt chat-v3).
- İş tablosu: kompakt; Faz sütunu kaldırıldı (satır ipucunda); üst işlerde +/−; varsayılan kapalı; "Tümünü aç/kapat".
- Satır içi düzenleme: iş adı (tüm işler), efor saati ve % (sadece yaprak işler; üst işler alt işlerden hesaplanır).
  Enter kaydeder, Esc vazgeçer, odak çıkınca da kaydeder; mevcut WorkItemService iş kurallarından geçer, hata satır üstünde gösterilir.
- Varsayım: Sayfadan düzenleme proje yöneticisinin doğrudan veri girişidir, AI önerisi olmadığından kart/onay gerekmez.
- Testler 51/51; Playwright: kapalı→açık görünüm, 1.2.1 eforu 40→60 → üst toplamlar 76/100, toplam 132 saat.

---

## 2026-10-07 (10) — Alt işler (WBS hiyerarşisi)

Proje sahibi isteği: işlere alt iş eklenebilsin.
- `WorkItem.ParentId` (kendine referans, NO ACTION) + migration `AddWorkItemParent`.
- Kurallar: üst iş aynı projede olmalı; bir iş kendisinin/alt işinin altına taşınamaz (döngü yok); üst iş silinince alt ağaç ve
  bağımlılıkları silinir; proje silinirken üst-alt bağları önce koparılır.
- `WorkItemTree` (test edilen hesap): ağaç sırası ve derinlik; üst iş eforu = yaprak işlerin toplamı, ilerleme = efora göre
  ağırlıklı ortalama; proje toplam eforu sadece yapraklardan (çift sayım yok).
- AI: `add_work_item` / `update_work_item` için `parentName`; toplu uygulamada üst işler önce; bağlamda her işin `parent`'ı;
  prompt sürümü chat-v2.
- Arayüz: işler tablosu ağaç görünümünde (girinti, üst işler kalın, toplanan efor/ilerleme).
- Varsayım: üst işin kendi efor/ilerleme alanı gösterimde ve toplamlarda kullanılmaz (alt işlerden hesaplanır).
  İleride otomatik planlama (Faz 4) sadece yaprak işleri çizelgeleyecek.
- Testler 51/51; ağaç görünümü Playwright ile denendi (Backend 80 = 24 + 56, toplam 112 saat).

---

## 2026-10-07 (9) — Ayarlar sayfası (API anahtarı arayüzden)

Teşhis: proje sahibinin makinesinde `appsettings.Local.json` hiç yoktu. Dosyayı elle oluşturmak yerine:
- `/settings` sayfası: sağlayıcı, API anahtarı (şifre alanı), model; "Kaydet" → proje klasöründe appsettings.Local.json yazılır
  (diğer ayarlar korunur). Dosya açılışta yoksa da izlenir; değişiklik **yeniden başlatmadan** geçerli olur.
- AI ayarları her kapsamda güncel değerden okunur (`IOptionsMonitor` → scoped `AiOptions`); chat başlığı da canlı güncellenir.
- Mock cevabı ve geçersiz anahtar mesajı Ayarlar sayfasına yönlendirir; sayfada teşhis metni görünür.
- Doğrulama: Playwright ile ayar kaydı → etiket "Mock" → "Gemini · gemini-3.5-flash" (yeniden başlatmadan). Sahte anahtarla
  gerçek Gemini API'ye istek gitti, 400 API_KEY_INVALID → Türkçe "anahtar geçersiz" mesajı (istek biçimi API tarafından kabul edildi).
- Testler 43/43.

---

## 2026-10-07 (8) — Anahtar teşhisi, hızlı yükleme, sohbet silme

Proje sahibi: "Mock mod yazıyor", "geçmiş geç geliyor", "sohbeti silebilmeliyim".
- `LocalSettings`: appsettings.Local.json proje klasörü, repo kökü ve bin klasöründe aranır; bulunamazsa beklenen tam yol,
  ".txt" uzantısı kalmışsa uyarı, JSON hatası varsa hata mesajı. Mock cevabında ve açılış logunda teşhis + maskeli anahtar durumu.
- Hız: açılışta EF ısınma sorgusu; mesajlar ve öneriler paralel yüklenir; sohbet paneli projeyi beklemeden açılır;
  yüklenirken "yükleniyor" göstergesi.
- Sohbet silme: taslak sohbette "Sohbeti sil"; projeye bağlı sohbette "Geçmişi temizle" (proje kalır) ve "Projeyi sil"
  (proje + sohbet). Onay penceresi var.
- Varsayım: projeye bağlı sohbet, proje silinmeden tamamen silinemez (proje listede görünmez kalırdı).
- Not: Silinen sohbetin AI öneri kayıtları da silinir (kabul oranı ölçümünden düşer).
- Testler 41/41; arayüz Playwright ile denendi (Mock teşhis mesajı, sohbet silme → ana sayfa, kenar çubuğu güncellendi).

---

## 2026-10-07 (7) — Gemini "çalışmıyor" düzeltmeleri

Proje sahibi anahtarı ekledi ama chat çalışmadı (hata mesajı/commit repoya ulaşmadı; olası nedenler kodda sağlamlaştırıldı).
- `gemini-2.5-flash` Google tarafından kapatılıyor (16.10.2026; birçok kullanıcıda temmuzdan beri 404). Varsayılan `gemini-3.5-flash`.
- Model 404 dönerse ListModels ile generateContent destekleyen en yeni "flash" modeli bulunup ona geçilir (lite/önizleme/görüntü/ses hariç).
- Eski anahtar yapısı (`"AI": { "ApiKey": "..." }`) da okunur; anahtar baştaki/sondaki boşluklardan temizlenir.
- Chat başlığında ve açılış logunda etkin sağlayıcı/model görünür ("Mock (API anahtarı okunamadı)" teşhis için).
- Testler 34/34 (yedek modele geçiş testi eklendi).

---

## 2026-10-07 (6) — Geliştirmede otomatik migration

- Lokal çalıştırmada `Invalid object name 'ChatSessions'` hatası: yeni migration veritabanına uygulanmamıştı.
- Development ortamında uygulama açılışta bekleyen migration'ları uyguluyor (`Database.MigrateAsync`). Production'da kapalı.

---

## 2026-10-07 (5) — Gemini sağlayıcısı (varsayılan)

**Karar (proje sahibi isteği)**: Şimdilik AI sağlayıcısı Gemini; anahtar appsettings'ten okunur (D8 güncellendi).

**Yapılanlar**
- `GeminiChatModel`: generateContent REST API, function calling döngüsü; modelin içeriği (thoughtSignature dahil) aynen geri eklenir,
  "thought" parçaları cevaba girmez; hata kodlarına göre Türkçe mesaj (geçersiz anahtar, model yok, limit).
- `AiOptions` sağlayıcı başına: `AI:Provider`, `AI:Gemini:{Model,ApiKey}`, `AI:Claude:{Model,ApiKey}`, `AI:ClaudeEffort`.
- Anahtar için git'e girmeyen `appsettings.Local.json` (örnek: `appsettings.Local.example.json`); ortam değişkeni `GEMINI_API_KEY` de olur.
- Testler: 33/33 (Gemini döngüsü sahte HTTP cevaplarıyla: araç çağrısı → functionResponse, imza korunması, hata mesajı).

**Paketler (gerekçe)**: `Microsoft.Extensions.Http` (typed HttpClient / IHttpClientFactory; Gemini için resmi .NET SDK yerine
birkaç uç noktalık REST çağrısı yeterli, ek SDK bağımlılığı eklenmedi).

**Varsayımlar**
- Varsayılan model `gemini-2.5-flash` (ücretsiz katmanda kullanılabilir olduğu varsayıldı). Google model adını değiştirirse
  `AI:Gemini:Model` ayarından güncellenir; model bulunamazsa uygulama bunu açıkça söyler.

**Bilinen sorunlar / sınırlar**
- Gerçek Gemini API bu ortamda çağrılmadı (anahtar yok); lokal makinede denenmeli.

**Sıradaki adım**: Faz 3 — eksik iş kontrolü.

---

## 2026-10-07 (4) — Chat odaklı arayüz: Blazor Server + Claude (Faz 2.5)

**Karar değişikliği (proje sahibi isteği)**: Her şey sohbetten yönetilsin; arayüz Blazor Server, AI sağlayıcısı Claude
(D3, D6, D8 güncellendi, D17 eklendi). Tasarım şimdilik sade; profesyonel tasarım sonraki ayrı adım.

**Yapılanlar**
- MVC projesi kaldırıldı, `ProjectMind.Web` Blazor Server olarak yeniden kuruldu (ön-render kapalı).
- Ekranlar: `/` karşılama · `/chat/new` · `/chat/{id}` (sol: proje paneli, sağ: AI chat) · `/projects/{id}` (projenin sohbetini açar).
  Kenar çubuğunda tüm sohbetler (proje adıyla).
- Yeni tablolar (migration `AddChatAndAiActions`): `ChatSessions`, `ChatMessages`, `AiActions`.
- Application: `AiTools` (8 araç + JSON şema), `AiActionService` (öner → uygula/reddet, toplu uygulamada mantıklı sıra),
  `ProjectContextBuilder`, `ChatPrompts` (chat-v1), `ChatService` (sohbet turu + kayıt), `ProjectOverviewService`, `Format`.
- Infrastructure: `ClaudeChatModel` (Anthropic C# SDK, araç döngüsü, thinking bloklarının korunması, refusal ve hata türlerine
  göre Türkçe mesaj), `NotConfiguredChatModel` (anahtar yoksa).
- Testler: 30/30 (birim 13, servis 13, sohbet 3, web duman 1). Arayüz geçici SQLite kopyasında Playwright ile denendi:
  sohbet → 5 öneri kartı → hepsini uygula → proje paneli ve kenar çubuğu güncellendi, konsol hatası yok.

**Paketler (gerekçe)**: `Anthropic` 12.53.0 (resmi C# SDK; Claude'u elle HTTP ile çağırmak yerine). MVC'nin Bootstrap/jQuery dosyaları kaldırıldı.

**Varsayımlar**
- AI, kullanıcı efor vermezse tahmini saat önerebilir (öneri kartında görünür, kullanıcı onaylar); prompt bunu "tahmin" diye belirtmesini ister.
  Süre/maliyet/risk hesaplamaz.
- "Cevaptaki her sayı bağlamda olmalı" doğrulayıcısı analiz cevapları (Faz 8) için eklenecek; bu fazda AI sadece veri girişi öneriyor
  ve kart metinleri modelden değil veriden üretiliyor.
- Kişi/iş eşleştirmesi ada göre (SQL Server'da büyük/küçük harf duyarsız).
- Önceki sohbet turlarından sadece metin geçmişi gönderilir (son 20 mesaj); araç blokları tur içinde tutulur.
- Sunucu taraflı refusal fallback etkin değil (SDK'da "default" biçimi doğrulanamadı); refusal durumunda kullanıcıya mesaj gösterilir.

**Bilinen sorunlar / sınırlar**
- Gerçek Claude API bu ortamda çağrılmadı (anahtar yok). Lokal makinede anahtar girilip denenmeli.
- Manuel düzenleme formları kaldırıldı; düzeltmeler sohbetten yapılıyor.

**Sıradaki adım**: Faz 3 — eksik iş kontrolü (`check_missing_work` aracı, kural tabanlı şablon).

---

## 2026-10-07 (3) — Lokal SQL Server bağlantısı

- Development bağlantısı proje sahibinin lokal SQL Server'ına çevrildi: `Data Source=.;Initial Catalog=ProjectMindAIDb;Integrated Security=True;Encrypt=False`
  (`.` = makinedeki varsayılan instance; makine adı repoya yazılmadı). Docker opsiyonel kaldı (D4 güncellendi).
- Varsayım: SQL Server varsayılan instance (named instance değil) — verilen bağlantıda instance adı yoktu.
- Sıradaki adım değişmedi: Faz 3.

---

## 2026-10-07 (2) — Faz 2: tek MVC web uygulamasına geçiş

**Karar değişikliği (proje sahibi isteği)**: Ayrı Web API + React yerine tek ASP.NET Core MVC uygulaması;
ML de Python yerine ML.NET ile uygulama içinde (D3, D5, D6, D7 güncellendi).

**Yapılanlar**
- `ProjectMind.Api` kaldırıldı, `ProjectMind.Web` (MVC + Razor + Bootstrap 5) eklendi. Application servisleri aynen kullanılıyor.
- Sayfalar: `/projects` (liste), `/projects/new`, `/projects/{id}` (detay: işler + bağımlılıklar + kişiler),
  `/projects/{id}/edit`, `/projects/{id}/people/new|{id}/edit`, `/projects/{id}/work-items/new|{id}/edit`, silme formları
- İstek DTO'ları form bağlamaya uygun sınıflara çevrildi, Türkçe `Display` etiketleri; enum'lara Türkçe görünen adlar
- Kişi becerileri çoklu checkbox → flags enum'a birleştiriliyor
- NotFoundException → 404 sayfası; iş kuralı hataları formda gösteriliyor
- Testler: 20/20 (birim 10, servis 6, web form 4 — gerçek form gönderimi + antiforgery)
- Bootstrap/jQuery şablonundan sadece kullanılan min dosyalar tutuldu (9.5 MB → 0.5 MB)

**Varsayımlar**
- Form sayıları kültürden bağımsız (nokta ondalık) bağlanır; gösterim Türkçe biçimle (`Display` yardımcısı).
- Migration değişmedi (`has-pending-model-changes`: değişiklik yok).

**Bilinen sorunlar / sınırlar**
- Uygulama bu ortamda SQL Server olmadığı için tarayıcıda çalıştırılmadı; sayfalar testlerde SQLite ile render ediliyor.
  Lokal makinede `docker compose up -d` + `dotnet ef database update` + `dotnet run` ile doğrulanmalı.

**Sıradaki adım**: Faz 3 — eksik iş önerisi (TaskTemplate + kural tabanlı eşleştirme + Kabul/Reddet).

---

## 2026-10-07 — Faz 0 + Faz 1 tamamlandı

**Yapılanlar**
- Kural dosyaları: `CLAUDE.md`, `docs/PLAN.md`, `docs/DECISIONS.md`, `docs/PROGRESS.md`
- .NET 10 solution: Domain / Application / Infrastructure / Api / Tests
- Entity'ler: Project, Person, WorkItem, WorkItemDependency (+ enum'lar: ProjectType, ProjectStatus, Skill[Flags], WorkPhase, Priority, WorkItemStatus)
- EF Core 10 + SQL Server, `InitialCreate` migration, `docker-compose.yml` (SQL Server 2022)
- CRUD API:
  - `GET/POST /api/projects`, `GET/PUT/DELETE /api/projects/{id}`
  - `GET/POST /api/projects/{projectId}/people`, `GET/PUT/DELETE .../people/{id}`
  - `GET/POST /api/projects/{projectId}/work-items`, `GET/PUT/DELETE .../work-items/{id}`
  - `GET/POST /api/projects/{projectId}/dependencies`, `DELETE .../dependencies/{id}`
- İş kuralları: bitiş ≥ başlangıç; kişi en az 1 beceri; iş tek beceri; atanan kişi aynı projeden; Done ⇒ %100;
  bağımlılık: kendine yok, tekrar yok, döngü yok (DFS)
- Global hata yönetimi (ProblemDetails: 404 / 400 / 500), OpenAPI + Scalar UI (`/scalar`, sadece Development)
- Testler: 15/15 geçti (birim: döngü tespiti, beceri kuralları; entegrasyon: uçtan uca API akışı, SQLite in-memory)

**Paketler (gerekçe)**: EF Core SqlServer (D4), EF Design (migration), Scalar.AspNetCore (OpenAPI arayüzü — .NET 10 şablonunda Swagger UI yok),
Mvc.Testing + EF Sqlite (sadece testlerde, gerçek SQL Server olmadan API testi).

**Varsayımlar**
- Kişi birden fazla beceriye sahip olabilir (flags enum); bir iş tek beceri gerektirir.
- Kişi silinince işleri silinmez, ataması boşaltılır.
- `WorkItem` üzerindeki durum/% alanları şimdilik doğrudan güncellenir; geçmiş kaydı (StatusUpdate) Faz 5'te gelecek.
- `appsettings.Development.json` içindeki SQL şifresi sadece lokal docker içindir (gerçek sır değildir).

**Bilinen sorunlar / sınırlar**
- Entegrasyon testleri SQLite ile çalışıyor; migration'ın gerçek SQL Server'da uygulanması lokal makinede doğrulanmalı
  (`docker compose up -d` → `dotnet ef database update ...`).

**Sıradaki adım**: Faz 2 — React + TS + Vite iskeleti, proje / iş / kişi ekranları.

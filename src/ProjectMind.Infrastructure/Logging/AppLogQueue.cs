using System.Threading.Channels;
using Microsoft.Extensions.Options;
using ProjectMind.Domain.Entities;

namespace ProjectMind.Infrastructure.Logging;

/// <summary>
/// Log kayıtları için bellek içi kuyruk (D37). Yazan taraf (log sağlayıcısı, AI HTTP kaydedicisi) beklemez; kayıtları
/// arka plandaki yazıcı toplu olarak veritabanına yazar. Kuyruk dolarsa en eski kayıt düşer.
/// </summary>
public sealed class AppLogQueue
{
    // Yazıcının kendi akışında (veritabanına yazarken) oluşan loglar kuyruğa girmez: aksi halde EF Core'un hata logu
    // yeni bir kayıt, o da yeni bir hata üretip döngüye girebilir.
    private static readonly AsyncLocal<bool> Suppressed = new();

    private readonly Channel<AppLog> _channel;
    private readonly IOptionsMonitor<AppLogOptions> _options;

    public AppLogQueue(IOptionsMonitor<AppLogOptions> options)
    {
        _options = options;
        _channel = Channel.CreateBounded<AppLog>(new BoundedChannelOptions(Math.Max(1, options.CurrentValue.QueueCapacity))
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
    }

    public bool Enabled => _options.CurrentValue.Enabled;

    public ChannelReader<AppLog> Reader => _channel.Reader;

    /// <summary>Bu akışta (çağıran async metot ve altındakiler) kayıt alınmıyor mu?</summary>
    public static bool IsSuppressed => Suppressed.Value;

    /// <summary>
    /// Çağıran async metodun akışında kayıt almayı kapatır. AsyncLocal değişikliği çağıranın çağıranına geri yayılmaz;
    /// yalnız yazıcı kullanır.
    /// </summary>
    public static void SuppressInCurrentFlow() => Suppressed.Value = true;

    /// <summary>Kaydı kuyruğa ekler (uzun alanlar kesilir). Kapalıysa ya da bu akışta bastırılmışsa yok sayılır.</summary>
    public void Write(AppLog entry)
    {
        if (!Enabled || IsSuppressed)
            return;

        entry.Source = Truncate(entry.Source, AppLog.SourceMaxLength)!;
        entry.Message = Truncate(entry.Message, AppLog.MessageMaxLength)!;
        entry.Provider = Truncate(entry.Provider, AppLog.ProviderMaxLength);
        entry.Model = Truncate(entry.Model, AppLog.ModelMaxLength);
        entry.Detail = Truncate(entry.Detail, Math.Max(1, _options.CurrentValue.MaxDetailLength));
        _channel.Writer.TryWrite(entry);
    }

    /// <summary>Metni en fazla <paramref name="max"/> karaktere keser; kesildiyse sonuna toplam uzunluğu yazar.</summary>
    public static string? Truncate(string? text, int max)
    {
        if (text is null || text.Length <= max)
            return text;
        var note = $" … (kesildi, toplam {text.Length} karakter)";
        return note.Length >= max ? text[..max] : text[..(max - note.Length)] + note;
    }
}

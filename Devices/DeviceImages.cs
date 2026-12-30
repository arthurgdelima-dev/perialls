using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Perialls;

// Fotos dos aparelhos:
//   1) Primeiro a foto OFICIAL: a lista drivers/fotos.json (baixada com o índice de drivers) liga o código
//      USB à foto do site da marca. Ela é montada lendo os sites oficiais (veja tools/fotos/LEIA.md).
//   2) Segundo caso, só para quem não está na lista e só com uma chave do serper.dev (settings.json
//      "serperKey" ou PERIALLS_SERPER_KEY): busca "marca modelo png" no Google Imagens e aceita a
//      primeira imagem com fundo transparente, de pelo menos 300 px e formato de produto.
//      Uma busca sem resultado só é repetida depois de 7 dias, para não gastar a cota.
//   3) Sem foto: fica o ícone.
// Toda foto é baixada uma vez, centralizada em 512x512 e guardada no cache. Depois, sem internet.
// As imagens ficam só no PC: %LocalAppData%\Perialls\fotos (Linux: ~/.local/share/Perialls/fotos).
public static class DeviceImages
{
    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Perialls");
    private static readonly string Folder = Path.Combine(DataFolder, "fotos");

    private const int Size = 512;
    private const int MinSide = 64;
    private const int MinSearchSide = 300;
    private const int CandidatesPerSearch = 4;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromDays(7);
    private const string SerperUrl = "https://google.serper.dev/images";

    // Nomes que o sistema dá quando não sabe o que o aparelho é: buscar isso só traria imagem errada.
    private static readonly Regex GenericName = new(
        @"^(HID|USB)\b|Input Device|Composite Device|USB Receiver|Wireless Receiver|XInput|Keyboard Device|Mouse Device",
        RegexOptions.IgnoreCase);

    private static string FailedFile => Path.Combine(Folder, "buscas-sem-foto.json");
    private const int MaxDownloadBytes = 8 * 1024 * 1024;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static DeviceImages()
    {
        // As fotos antigas vinham de busca no Bing/DuckDuckGo e podiam ser de outro aparelho: saem.
        try
        {
            var old = Path.Combine(DataFolder, "imagens");
            if (Directory.Exists(old))
                Directory.Delete(old, recursive: true);
        }
        catch
        {
            // fica para a próxima
        }
    }

    // A foto oficial deste aparelho na lista, ou null.
    public static PhotoEntry? Find(DeviceInfo device) =>
        device.HardwareIds.Select(id => DriverCatalog.Photos.GetValueOrDefault(id)).FirstOrDefault(p => p != null);

    // A foto já salva no cache, ou null. Só lê o disco.
    public static IImage? FromCache(DeviceInfo device)
    {
        var path = Find(device) is { } photo ? CachePath(photo.Url) : SearchCachePath(device);
        try
        {
            return File.Exists(path) ? new Bitmap(path) : null;
        }
        catch
        {
            return null; // arquivo estragado: baixa de novo
        }
    }

    // Baixa a foto oficial e salva no cache. Null se o aparelho não está na lista ou o download falhou.
    public static async Task<IImage?> DownloadAsync(DeviceInfo device, CancellationToken cancel)
    {
        try
        {
            if (Find(device) is { } photo)
                return await GetAsync(photo.Url, false, cancel) is { } png ? await SaveAsync(CachePath(photo.Url), png, cancel) : null;
            return await SearchAsync(device, cancel);
        }
        catch
        {
            return null; // sem internet, site fora do ar...
        }
    }

    // Segundo caso: Google Imagens pelo serper.dev. Só com chave e só para quem não está na lista.
    private static async Task<IImage?> SearchAsync(DeviceInfo device, CancellationToken cancel)
    {
        if (SerperKey() is not { } key || SearchTerm(device) is not { } term)
            return null;
        var failed = ReadFailed();
        if (failed.TryGetValue(device.Key, out var when) && DateTime.UtcNow - when < RetryAfter)
            return null;

        foreach (var url in (await SerperAsync(Http, key, term, cancel)).Take(CandidatesPerSearch))
        {
            if (await GetAsync(url, true, cancel) is { } png)
                return await SaveAsync(SearchCachePath(device), png, cancel);
        }
        failed[device.Key] = DateTime.UtcNow;
        WriteFailed(failed);
        return null;
    }

    private static string? SerperKey() =>
        Environment.GetEnvironmentVariable("PERIALLS_SERPER_KEY") is { Length: > 0 } env ? env
        : UserSettings.Current.SerperKey is { Length: > 0 } saved ? saved.Trim()
        : null;

    // Os endereços das imagens que o Google achou, na ordem. JPG nunca tem fundo transparente: nem entra.
    internal static List<string> ParseSerper(string json)
    {
        var images = JsonNode.Parse(json)?["images"]?.AsArray() ?? [];
        return images
            .Select(i => i?["imageUrl"]?.GetValue<string>())
            .OfType<string>()
            .Where(u => u.StartsWith("https://") && !Regex.IsMatch(u, @"\.(jpe?g|gif)(\?|$)", RegexOptions.IgnoreCase))
            .ToList();
    }

    // Chave errada ou cota no fim é erro (exceção), não "busca sem foto": senão o app só tentaria de novo em 7 dias.
    internal static async Task<List<string>> SerperAsync(HttpClient http, string key, string term, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, SerperUrl)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { q = term, num = 20 }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-API-KEY", key);
        using var response = await http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        return ParseSerper(await response.Content.ReadAsStringAsync(cancel));
    }

    // Só vale buscar quem tem um nome de produto: aparelhos com código USB ou Bluetooth.
    // O nome usado é o mais específico que temos: o modelo que o driver informa ou o nome do aparelho.
    public static string? SearchTerm(DeviceInfo device)
    {
        if (device.HardwareIds.Count == 0 && !device.IsBluetooth)
            return null;

        var name = device.Driver is { } driver && device.HardwareIds.Select(id => driver.Models.GetValueOrDefault(id)).FirstOrDefault(m => m != null) is { } model
            ? $"{driver.Name} {model}"
            : device.OriginalName;
        name = Regex.Replace(name.Replace('/', ' '), @"\s+", " ").Trim();

        // Sem a marca na frente, os nomes genéricos sobram ("Logitech USB Receiver" → "USB Receiver").
        var withoutBrand = name.Contains(' ') ? name[(name.IndexOf(' ') + 1)..] : name;
        if (name.Length < 4 || GenericName.IsMatch(name) || GenericName.IsMatch(withoutBrand))
            return null;
        return name + " png";
    }

    private static async Task<byte[]?> GetAsync(string url, bool fromSearch, CancellationToken cancel)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxDownloadBytes)
            return null;
        var data = await response.Content.ReadAsByteArrayAsync(cancel);
        return data.Length <= MaxDownloadBytes ? Prepare(data, fromSearch) : null;
    }

    private static async Task<IImage> SaveAsync(string path, byte[] png, CancellationToken cancel)
    {
        Directory.CreateDirectory(Folder);
        await File.WriteAllBytesAsync(path, png, cancel);
        return new Bitmap(path);
    }

    private static Dictionary<string, DateTime> ReadFailed()
    {
        try
        {
            return File.Exists(FailedFile)
                ? JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(FailedFile)) ?? []
                : [];
        }
        catch
        {
            return [];
        }
    }

    private static void WriteFailed(Dictionary<string, DateTime> failed)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FailedFile, JsonSerializer.Serialize(failed));
        }
        catch
        {
            // sem salvar, só tenta de novo mais cedo
        }
    }

    // Confere que é uma imagem de verdade e devolve um PNG de 512x512, com a foto centralizada sem esticar
    // (teclados são largos, mouses são altos). Null se não for imagem.
    // Fotos da busca passam pelos filtros da busca antiga: não dá para confiar no buscador.
    public static byte[]? Prepare(byte[] data, bool fromSearch = false)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data)); // null se não for imagem
        using var source = codec == null ? null : SKBitmap.Decode(codec);
        if (source == null || Math.Min(source.Width, source.Height) < MinSide)
            return null;
        if (fromSearch && (Math.Max(source.Width, source.Height) < MinSearchSide
            || !IsProductShape(source.Width, source.Height) || !HasTransparentBackground(source)))
            return null;

        var scale = (float)Size / Math.Max(source.Width, source.Height);
        var (w, h) = (source.Width * scale, source.Height * scale);
        using var target = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            canvas.DrawBitmap(source, SKRect.Create((Size - w) / 2, (Size - h) / 2, w, h), paint);
        }
        using var image = SKImage.FromBitmap(target);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    // Quase quadrada (mouse, fone) ou até 3x mais larga (teclado). Banners e tiras ficam de fora.
    private static bool IsProductShape(int width, int height) =>
        (double)Math.Max(width, height) / Math.Min(width, height) <= 3;

    // Fundo transparente: quase toda a borda transparente e algum conteúdo de verdade no meio.
    private static bool HasTransparentBackground(SKBitmap bitmap)
    {
        int border = 0, clearBorder = 0;
        for (int i = 0; i < 64; i++)
        {
            int x = i * (bitmap.Width - 1) / 63, y = i * (bitmap.Height - 1) / 63;
            foreach (var (px, py) in new[] { (x, 0), (x, bitmap.Height - 1), (0, y), (bitmap.Width - 1, y) })
            {
                border++;
                if (bitmap.GetPixel(px, py).Alpha < 20)
                    clearBorder++;
            }
        }

        int inside = 0, solid = 0;
        for (int y = bitmap.Height / 4; y < bitmap.Height * 3 / 4; y += Math.Max(1, bitmap.Height / 40))
        {
            for (int x = bitmap.Width / 4; x < bitmap.Width * 3 / 4; x += Math.Max(1, bitmap.Width / 40))
            {
                inside++;
                if (bitmap.GetPixel(x, y).Alpha > 200)
                    solid++;
            }
        }

        return clearBorder >= border * 0.9 && solid >= inside * 0.1;
    }

    // Foto da busca: um arquivo por aparelho (código USB). Some quando o aparelho entra na lista oficial.
    private static string SearchCachePath(DeviceInfo device)
    {
        var key = device.Key;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
        return Path.Combine(Folder, $"busca-{hash}.png");
    }

    // Um arquivo por foto. Se a lista trocar a foto de um aparelho, o nome muda e ela é baixada de novo.
    private static string CachePath(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16].ToLowerInvariant();
        var name = Regex.Replace(Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath), @"[^A-Za-z0-9]+", "-").Trim('-');
        return Path.Combine(Folder, $"{name[..Math.Min(name.Length, 30)]}-{hash}.png");
    }
}

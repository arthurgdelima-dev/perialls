using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Perialls;

// Fotos dos aparelhos: só a foto OFICIAL do modelo certo, nunca um palpite.
//   1) A lista drivers/fotos.json (baixada com o índice de drivers) liga o código USB à foto do site da
//      marca. Ela é montada lendo os sites oficiais (veja tools/fotos/LEIA.md).
//   2) A foto é baixada uma vez, centralizada em 512x512 e guardada no cache. Depois, sem internet.
//   3) Aparelho fora da lista: fica o ícone. Não existe busca por nome.
// As imagens ficam só no PC: %LocalAppData%\Perialls\fotos (Linux: ~/.local/share/Perialls/fotos).
public static class DeviceImages
{
    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Perialls");
    private static readonly string Folder = Path.Combine(DataFolder, "fotos");

    private const int Size = 512;
    private const int MinSide = 64;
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
        if (Find(device) is not { } photo)
            return null;
        var path = CachePath(photo.Url);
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
        if (Find(device) is not { } photo)
            return null;
        try
        {
            using var response = await Http.GetAsync(photo.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxDownloadBytes)
                return null;
            var data = await response.Content.ReadAsByteArrayAsync(cancel);
            if (data.Length > MaxDownloadBytes || Prepare(data) is not { } png)
                return null;

            Directory.CreateDirectory(Folder);
            var path = CachePath(photo.Url);
            await File.WriteAllBytesAsync(path, png, cancel);
            return new Bitmap(path);
        }
        catch
        {
            return null; // sem internet, site fora do ar...
        }
    }

    // Confere que é uma imagem de verdade e devolve um PNG de 512x512, com a foto centralizada sem esticar
    // (teclados são largos, mouses são altos). Null se não for imagem.
    public static byte[]? Prepare(byte[] data)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data)); // null se não for imagem
        using var source = codec == null ? null : SKBitmap.Decode(codec);
        if (source == null || Math.Min(source.Width, source.Height) < MinSide)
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

    // Um arquivo por foto. Se a lista trocar a foto de um aparelho, o nome muda e ela é baixada de novo.
    private static string CachePath(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16].ToLowerInvariant();
        var name = Regex.Replace(Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath), @"[^A-Za-z0-9]+", "-").Trim('-');
        return Path.Combine(Folder, $"{name[..Math.Min(name.Length, 30)]}-{hash}.png");
    }
}

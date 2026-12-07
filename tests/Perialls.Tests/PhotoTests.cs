using System.Text;
using SkiaSharp;

namespace Perialls.Tests;

// Fotos oficiais: a lista drivers/fotos.json e o preparo da imagem. Nada aqui baixa da internet.
public class PhotoTests
{
    private static readonly string RepoFile = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "drivers", "fotos.json");

    [Fact]
    public void TheRepositoryListIsValid()
    {
        var data = File.ReadAllBytes(RepoFile);
        var photos = DriverCatalog.ParsePhotos(data);
        Assert.NotNull(photos);
        Assert.True(photos!.Count > 300, $"{photos.Count} fotos");
        // Nada foi descartado pelas regras do app: todo código e endereço do arquivo é aceito.
        var raw = System.Text.Json.JsonDocument.Parse(data).RootElement.GetProperty("devices");
        Assert.Equal(raw.EnumerateObject().Count(), photos.Count);
        Assert.All(photos.Values, p => Assert.False(string.IsNullOrWhiteSpace(p.Name)));
    }

    [Fact]
    public void BadEntriesAreIgnored()
    {
        var json = """
        {"devices": {
          "VID_373B&PID_10B0": {"name": "Certo", "url": "https://exemplo.com/a.webp"},
          "VID_373B&PID_10B1": {"name": "Sem https", "url": "http://exemplo.com/a.webp"},
          "373B:10B2": {"name": "Código errado", "url": "https://exemplo.com/a.webp"},
          "VID_373B&PID_10B3": {"name": "Arquivo local", "url": "file:///etc/passwd"}
        }}
        """;
        var photos = DriverCatalog.ParsePhotos(Encoding.UTF8.GetBytes(json))!;
        Assert.Equal(["VID_373B&PID_10B0"], photos.Keys.ToArray());
        Assert.Null(DriverCatalog.ParsePhotos(Encoding.UTF8.GetBytes("não é json")));
    }

    [Fact]
    public void WidePhotoIsCenteredWithoutStretching()
    {
        // Um "teclado" de 300x100, vermelho e opaco.
        using var bitmap = new SKBitmap(300, 100);
        bitmap.Erase(SKColors.Red);
        using var image = SKImage.FromBitmap(bitmap);
        var png = DeviceImages.Prepare(image.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        Assert.NotNull(png);

        using var result = SKBitmap.Decode(png);
        Assert.Equal(512, result.Width);
        Assert.Equal(512, result.Height);
        Assert.Equal(0, result.GetPixel(256, 10).Alpha);   // em cima: transparente
        Assert.Equal(255, result.GetPixel(256, 256).Alpha); // no meio: a foto
        Assert.Equal(SKColors.Red, result.GetPixel(256, 256));
    }

    [Fact]
    public void NotAnImageIsRefused()
    {
        Assert.Null(DeviceImages.Prepare(Encoding.UTF8.GetBytes("<html>erro</html>")));
    }
}

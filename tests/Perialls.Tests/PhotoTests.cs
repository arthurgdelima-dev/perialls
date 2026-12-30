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

// Segundo caso: busca no serper.dev. Nada aqui chama a internet.
public class SerperTests
{
    private sealed class Reply(System.Net.HttpStatusCode code) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent("{}") });
    }

    // Chave errada ou cota no fim não pode virar "busca sem foto" (que só se repete em 7 dias).
    [Theory]
    [InlineData(System.Net.HttpStatusCode.Forbidden)]
    [InlineData(System.Net.HttpStatusCode.TooManyRequests)]
    public async Task ARefusedSearchIsAnErrorNotAnEmptyResult(System.Net.HttpStatusCode code)
    {
        using var http = new HttpClient(new Reply(code));
        await Assert.ThrowsAsync<HttpRequestException>(() => DeviceImages.SerperAsync(http, "chave", "mouse", default));
    }

    [Fact]
    public async Task AnAnswerWithoutImagesIsEmpty()
    {
        using var http = new HttpClient(new Reply(System.Net.HttpStatusCode.OK));
        Assert.Empty(await DeviceImages.SerperAsync(http, "chave", "mouse", default));
    }

    [Fact]
    public void ReadsImageAddressesAndSkipsJpg()
    {
        var json = """
        {"images":[
          {"imageUrl":"https://loja.com/fun60.png"},
          {"imageUrl":"https://loja.com/fun60.jpg"},
          {"imageUrl":"http://loja.com/sem-https.png"},
          {"imageUrl":"https://cdn.com/x.webp?w=800"},
          {"title":"sem endereço"}
        ]}
        """;
        Assert.Equal(["https://loja.com/fun60.png", "https://cdn.com/x.webp?w=800"], DeviceImages.ParseSerper(json));
        Assert.Empty(DeviceImages.ParseSerper("{}"));
    }

    [Fact]
    public void SearchPhotosNeedTransparentBackground()
    {
        // Foto de loja: fundo branco opaco. Serve como foto oficial, mas não vinda da busca.
        using var opaque = new SKBitmap(400, 400);
        opaque.Erase(SKColors.White);
        var data = SKImage.FromBitmap(opaque).Encode(SKEncodedImageFormat.Png, 100).ToArray();
        Assert.NotNull(DeviceImages.Prepare(data));
        Assert.Null(DeviceImages.Prepare(data, fromSearch: true));

        // Produto no meio, borda transparente: passa.
        using var product = new SKBitmap(new SKImageInfo(600, 400, SKColorType.Rgba8888, SKAlphaType.Premul));
        product.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(product))
            canvas.DrawRect(150, 100, 300, 200, new SKPaint { Color = SKColors.Black });
        Assert.NotNull(DeviceImages.Prepare(SKImage.FromBitmap(product).Encode(SKEncodedImageFormat.Png, 100).ToArray(), fromSearch: true));
    }

    [Fact]
    public void GenericNamesAreNotSearched()
    {
        var receiver = new DeviceInfo { OriginalName = "Logitech USB Receiver" };
        receiver.HardwareIds.Add("VID_046D&PID_C547");
        Assert.Null(DeviceImages.SearchTerm(receiver));

        var mouse = new DeviceInfo { OriginalName = "PRO X SUPERLIGHT" };
        mouse.HardwareIds.Add("VID_046D&PID_C094");
        Assert.Equal("PRO X SUPERLIGHT png", DeviceImages.SearchTerm(mouse));
    }
}

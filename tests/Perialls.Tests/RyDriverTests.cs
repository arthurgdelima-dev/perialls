namespace Perialls.Tests;

// drivers/ry5088-teclados.json: gerado lendo o site da MonsGeek. Confere que ele passa nas regras e
// monta o mesmo pacote que o FUN60 PRO (testado no aparelho) recebe do site oficial.
public class RyDriverTests
{
    private static Driver Load()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "drivers", "ry5088-teclados.json")))
            dir = dir.Parent;
        var data = File.ReadAllBytes(Path.Combine(dir!.FullName, "drivers", "ry5088-teclados.json"));
        var driver = Driver.Load(data, isLocal: false, out var error);
        Assert.True(driver != null, error);
        return driver!;
    }

    [Fact]
    public void BuildsTheSamePacketAsTheOfficialSite()
    {
        var driver = Load();
        var color = driver.Controls.Single(c => c.Key == "color");
        var values = new Dictionary<string, int>(driver.InitialValues) { ["r"] = 255, ["g"] = 0, ["b"] = 0, ["speed"] = 4 };

        // Da captura em docs/protocolo-monsgeek.md: estático, brilho 4, vermelho.
        var packet = driver.Build(color, values);
        Assert.Equal(new byte[] { 0x07, 0x01, 0x04, 0x04, 0x08, 0xFF, 0x00, 0x00, 0xE8 }, packet.Take(9).ToArray());
        Assert.Equal(64, packet.Length);
    }

    [Fact]
    public void LeavesTheBuiltInAkkoAlone()
    {
        Assert.DoesNotContain(MonsGeekKeyboard.HardwareId, Load().HardwareIds);
    }
}

// Mouses RY (CH585) e os modelos que dividem o código USB: gerados lendo o site da MonsGeek.
public class RyMouseAndModelTests
{
    private static Driver Load(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "drivers", file)))
            dir = dir.Parent;
        var driver = Driver.Load(File.ReadAllBytes(Path.Combine(dir!.FullName, "drivers", file)), isLocal: false, out var error);
        Assert.True(driver != null, error);
        return driver!;
    }

    [Theory]
    [InlineData("ry-mouses-8k.json")]
    [InlineData("ry-mouses.json")]
    [InlineData("ry-mouses-basico.json")]
    public void MouseDriversLoad(string file) => Assert.NotEmpty(Load(file).Controls);

    [Fact]
    public void DpiPacketMatchesTheSiteLayout()
    {
        var driver = Load("ry-mouses.json");
        var dpi = driver.Controls.Single(c => c.Key == "dpi");
        var packet = driver.Build(dpi, new Dictionary<string, int>(driver.InitialValues) { ["dpi"] = 1 });

        Assert.Equal(0x10, packet[0]);          // Set_设置SENSORDPI参数
        Assert.Equal(1, packet[2]);             // nível atual: 800 DPI
        Assert.Equal(5, packet[3]);             // 5 níveis
        Assert.Equal(800, packet[10] | packet[11] << 8);   // x do nível 1
        Assert.Equal(800, packet[26] | packet[27] << 8);   // y do nível 1
        Assert.Equal((byte)(0xFF - packet.Take(7).Sum(b => b)), packet[7]); // checksum Bit7, no meio do pacote
    }

    [Fact]
    public void PollingRateUsesTheSiteCodes()
    {
        var driver = Load("ry-mouses-8k.json");
        var rate = driver.Controls.Single(c => c.Key == "pollingRate");
        Assert.Equal(129, rate.Options.Single(o => o.Label == "8000 Hz").Sets["pollingRate"]);
        Assert.Equal(1, rate.Options.Single(o => o.Label == "1000 Hz").Sets["pollingRate"]);
    }

    [Fact]
    public void OnlyTheCommandsWeReadCanReachTheseDevices()
    {
        // 0x0E é o "reset do mouse" na mesma família: recusado mesmo sem estar na lista do fabricante.
        var json = """
        { "name": "x", "devices": [ { "vid": "0x391D", "pid": "0x1004" } ],
          "interface": { "usagePage": "0xFFFF", "usage": "0x02", "reportId": 0, "reportLength": 64, "type": "feature" },
          "controls": { "effect": { "bytes": "0E {effect}", "options": { "a": 1, "b": 2 } } } }
        """;
        Assert.Null(Driver.Load(System.Text.Encoding.UTF8.GetBytes(json), isLocal: true, out var error));
        Assert.Contains("0E", error);
    }

    [Fact]
    public void SharedUsbCodesNeedTheModelId()
    {
        var driver = Load("ry5088-teclados-modelo.json");
        string[] fun60UltraCode = ["VID_3151&PID_5029"];
        Assert.True(driver.NeedsModelId(fun60UltraCode));
        Assert.False(driver.Accepts(fun60UltraCode, null));       // não respondeu: não usa
        Assert.False(driver.Accepts(fun60UltraCode, 99999));      // outro modelo: não usa
        var accepted = driver.ModelIds["VID_3151&PID_5029"].First();
        Assert.True(driver.Accepts(fun60UltraCode, accepted));
        // Código de um modelo só: vale sem perguntar.
        Assert.True(Load("ry5088-teclados.json").Accepts(["VID_3151&PID_502F"], null));
    }

    private static string Folder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "drivers", "index.json")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "drivers");
    }

    // A v1.4.0 só lê "drivers" e ignora "modelIds": um driver que precisa conferir o modelo não pode estar lá.
    [Fact]
    public void OldVersionsAreNotOfferedDriversThatNeedTheModel()
    {
        var index = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(Path.Combine(Folder(), "index.json")))!;
        var files = index["drivers"]!.AsArray().Select(d => d!["file"]!.GetValue<string>()).ToList();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.Empty(Load(f).ModelIds));
    }

    [Fact]
    public void IndexListsEveryDriverWithTheRightHashAndDevices()
    {
        var index = DriverCatalog.ParseIndex(File.ReadAllBytes(Path.Combine(Folder(), "index.json")), out var error);
        Assert.True(index != null, error);
        Assert.Equal(5, index!.Drivers.Count);
        Assert.All(index.Drivers, e =>
        {
            Assert.True(DriverCatalog.HashMatches(File.ReadAllBytes(Path.Combine(Folder(), e.File)), e.Sha256), e.File);
            Assert.Equal(e.Devices.Order(), Load(e.File).HardwareIds.Order());
        });
        // "(experimental)" no nome e o aviso no cartão andam juntos.
        Assert.All(index.Drivers, e => Assert.Equal(e.Name.Contains("(experimental)"), e.Experimental));
        // Nenhum código em dois drivers.
        Assert.Equal(index.Drivers.Sum(e => e.Devices.Count), index.Drivers.SelectMany(e => e.Devices).Distinct().Count());
    }
}

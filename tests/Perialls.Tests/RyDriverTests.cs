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

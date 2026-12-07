using System.Text.Json.Nodes;
using static Perialls.DriverCreator;

namespace Perialls.Tests;

// "Criar driver": dos pacotes gravados ao driver JSON, sem aparelho de verdade.
public class DriverCreatorTests
{
    private const string Id = "VID_1234&PID_ABCD";

    private static Packet Feature(params byte[] data) => new(true, 0, data);

    private static Sample ColorSample(byte r, byte g, byte b, params Packet[] packets) =>
        new($"#{r:X2}{g:X2}{b:X2}", packets.ToList()) { Color = (r, g, b) };

    private static JsonNode Create(params Recording[] recordings)
    {
        var result = DriverCreator.Create(new Input("Teste", [Id], 0xFF00, 0x01, recordings.ToList()));
        return JsonNode.Parse(result.Json)!;
    }

    private static byte Sum(params byte[] data) => (byte)(0xFF - data.Sum(b => b));

    [Fact]
    public void FindsTheColorBytesAndTheSaveCommand()
    {
        var save = Feature(0x09, 0x01);
        var json = Create(new Recording("color",
        [
            ColorSample(255, 0, 0, Feature(0x07, 0x00, 0xFF, 0x00, 0x00, 0x00, 0x00), save),
            ColorSample(0, 255, 0, Feature(0x07, 0x00, 0x00, 0xFF, 0x00, 0x00, 0x00), save),
            ColorSample(0, 0, 255, Feature(0x07, 0x00, 0x00, 0x00, 0xFF, 0x00, 0x00), save),
        ]));

        Assert.Equal("07 00 {r} {g} {b}", json["controls"]!["color"]!["bytes"]!.GetValue<string>());
        Assert.Equal("09 01", json["save"]!["bytes"]!.GetValue<string>());
        Assert.Equal("feature", json["interface"]!["type"]!.GetValue<string>());
        Assert.Equal(7, json["interface"]!["reportLength"]!.GetValue<int>());
        Assert.Equal("0x1234", json["devices"]![0]!["vid"]!.GetValue<string>());
    }

    [Fact]
    public void TurnsEachChangingByteIntoAnOption()
    {
        var json = Create(new Recording("effect",
        [
            new("Estático", [Feature(0x08, 0x01, 0x00)]),
            new("Respiração", [Feature(0x08, 0x02, 0x00)]),
            new("Onda", [Feature(0x08, 0x03, 0x01)]),
        ]));

        var control = json["controls"]!["effect"]!;
        Assert.Equal("08 {effect} {effect2}", control["bytes"]!.GetValue<string>());
        Assert.Equal(3, control["options"]!["Onda"]!["effect"]!.GetValue<int>());
        Assert.Equal(1, control["options"]!["Onda"]!["effect2"]!.GetValue<int>());
    }

    [Fact]
    public void SingleByteOptionsStayAsPlainNumbers()
    {
        var json = Create(new Recording("pollingRate",
        [
            new("1000 Hz", [Feature(0x0A, 0x03)]),
            new("500 Hz", [Feature(0x0A, 0x02)]),
        ]));
        Assert.Equal(3, json["controls"]!["pollingRate"]!["options"]!["1000 Hz"]!.GetValue<int>());
    }

    [Fact]
    public void FindsTheChecksum()
    {
        byte[] P(byte v) { var d = new byte[] { 0x05, v, 0x00, 0x00 }; d[3] = Sum(d[0], d[1], d[2]); return d; }
        var json = Create(new Recording("brightness",
        [
            new("1", [Feature(P(1))]),
            new("2", [Feature(P(2))]),
            new("3", [Feature(P(3))]),
        ]));

        Assert.Equal("ff-minus-sum", json["checksum"]!.GetValue<string>());
        Assert.Equal(3, json["controls"]!["brightness"]!["checksumAt"]!.GetValue<int>());
        Assert.Equal("05 {brightness}", json["controls"]!["brightness"]!["bytes"]!.GetValue<string>());
    }

    [Fact]
    public void CountsARepeatedPacketOnce()
    {
        var json = Create(new Recording("speed",
        [
            new("Lento", [Feature(0x06, 0x01), Feature(0x06, 0x01)]),
            new("Rápido", [Feature(0x06, 0x04)]),
        ]));
        Assert.Equal("06 {speed}", json["controls"]!["speed"]!["bytes"]!.GetValue<string>());
    }

    [Fact]
    public void RefusesWhenNothingChanged()
    {
        var ex = Assert.Throws<DriverException>(() => Create(new Recording("effect",
        [
            new("A", [Feature(0x08, 0x01)]),
            new("B", [Feature(0x08, 0x01)]),
        ])));
        Assert.Contains("nada mudou", ex.Message);
    }

    [Fact]
    public void RefusesWhenTheCommandByteChanges()
    {
        Assert.Throws<DriverException>(() => Create(new Recording("effect",
        [
            new("A", [Feature(0x08, 0x01)]),
            new("B", [Feature(0x09, 0x01)]),
        ])));
    }

    [Fact]
    public void RefusesAColorThatDoesNotFollowTheChannels()
    {
        Assert.Throws<DriverException>(() => Create(new Recording("color",
        [
            ColorSample(255, 0, 0, Feature(0x07, 0x64, 0x00, 0x00)),
            ColorSample(0, 255, 0, Feature(0x07, 0x00, 0x64, 0x00)),
            ColorSample(0, 0, 255, Feature(0x07, 0x00, 0x00, 0x64)),
        ])));
    }

    [Fact]
    public void BlockedCommandsStillApply()
    {
        // 0x01 é proibido para a Akko/MonsGeek (VID 3151): o driver gerado não passa.
        var ex = Assert.Throws<DriverException>(() => DriverCreator.Create(new Input("Akko", ["VID_3151&PID_1111"], 0xFF00, null,
        [
            new Recording("effect", [new("A", [Feature(0x01, 0x01)]), new("B", [Feature(0x01, 0x02)])]),
        ])));
        Assert.Contains("01", ex.Message);
    }

    [Fact]
    public void ReadsTheSpyLog()
    {
        var log = """
        [
          {"acao":"cor-vermelho","tipo":"ENVIA feature","reportId":0,"bytes":"07 ff 00 00"},
          {"acao":"cor-vermelho","tipo":"RECEBE feature","reportId":0,"bytes":"07 ff 00 00"},
          {"acao":"hz-1000","tipo":"ENVIA output","reportId":2,"bytes":"0a 03"}
        ]
        """;
        var packets = DriverCreator.ReadSpyLog(log);
        Assert.Equal(2, packets.Count);
        Assert.Equal("cor-vermelho", packets[0].Action);
        Assert.True(packets[0].Packet.Feature);
        Assert.Equal(new byte[] { 0x07, 0xFF, 0x00, 0x00 }, packets[0].Packet.Data);
        Assert.False(packets[1].Packet.Feature);
        Assert.Equal(2, packets[1].Packet.ReportId);
    }
}

public class DriverCreatorSharedTests
{
    private static DriverCreator.Packet P(params byte[] d) => new(true, 0, d);

    [Fact]
    public void ControlsOnTheSameCommandShareTheirBytes()
    {
        // Cor e brilho no mesmo comando 0x07: na gravação da cor o brilho estava em 3.
        var result = DriverCreator.Create(new DriverCreator.Input("Teste", ["VID_1234&PID_ABCD"], 0xFF00, null,
        [
            new("color",
            [
                new("vermelho", [P(0x07, 0x03, 0xFF, 0x00, 0x00)]) { Color = (255, 0, 0) },
                new("verde", [P(0x07, 0x03, 0x00, 0xFF, 0x00)]) { Color = (0, 255, 0) },
                new("azul", [P(0x07, 0x03, 0x00, 0x00, 0xFF)]) { Color = (0, 0, 255) },
            ]),
            new("brightness",
            [
                new("1", [P(0x07, 0x01, 0xFF, 0xFF, 0xFF)]),
                new("3", [P(0x07, 0x03, 0xFF, 0xFF, 0xFF)]),
                new("4", [P(0x07, 0x04, 0xFF, 0xFF, 0xFF)]),
            ]),
        ]));
        var json = System.Text.Json.Nodes.JsonNode.Parse(result.Json)!;
        Assert.Equal("07 {brightness} {r} {g} {b}", json["controls"]!["color"]!["bytes"]!.GetValue<string>());
        Assert.Equal("07 {brightness} {r} {g} {b}", json["controls"]!["brightness"]!["bytes"]!.GetValue<string>());
        Assert.Equal("3", json["controls"]!["brightness"]!["default"]!.GetValue<string>());
    }
}

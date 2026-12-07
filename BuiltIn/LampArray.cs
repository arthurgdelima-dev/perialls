using HidSharp;
using HidSharp.Reports;

namespace Perialls;

// RGB pelo padrão HID LampArray (página 0x59 "Lighting and Illumination"), o mesmo que o Windows usa na
// Iluminação Dinâmica. Vale para qualquer marca que siga o padrão: sem driver JSON e sem OpenRGB.
//
// A busca só LÊ: confere se o aparelho fala o padrão e quantas luzes ele tem.
// Ao mudar a cor, o app manda só dois comandos do padrão: "o app controla as luzes" (AutonomousMode = 0)
// e "todas as luzes nesta cor" (LampRangeUpdate). O padrão não tem comando de gravar: ao desconectar ou
// reiniciar o PC, o aparelho volta às luzes dele, e o app só lembra a cor no settings.json.
public static class LampArray
{
    private const uint Page = 0x59u << 16;
    private const uint LampCount = Page | 0x03;
    private const uint BoundingBoxWidth = Page | 0x04;
    private const uint Red = Page | 0x51, Green = Page | 0x52, Blue = Page | 0x53, Intensity = Page | 0x54;
    private const uint UpdateFlags = Page | 0x55;
    private const uint LampIdStart = Page | 0x61, LampIdEnd = Page | 0x62;
    private const uint AutonomousMode = Page | 0x71;

    // Uma interface HID que fala o padrão, e quantas luzes ela tem.
    public sealed record Target(int Vid, int Pid, string Path, int LampCount);

    // Os três relatórios que o app usa: atributos (ler), cor em faixa e controle (escrever).
    public sealed record Reports(Report Attributes, Report Range, Report Control);

    public static Reports? FindReports(ReportDescriptor descriptor)
    {
        Report? Find(uint usage) =>
            descriptor.FeatureReports.FirstOrDefault(r => r.DataItems.Any(i => i.Usages.ContainsValue(usage)));
        return Find(BoundingBoxWidth) is { } attributes && Find(LampIdStart) is { } range && Find(AutonomousMode) is { } control
            ? new Reports(attributes, range, control)
            : null;
    }

    // Procura, entre as interfaces HID do aparelho, uma que fale LampArray. Só lê.
    public static Target? Probe(IEnumerable<string> hardwareIds)
    {
        foreach (var id in hardwareIds)
        {
            if (!TryParseId(id, out var vid, out var pid))
                continue;
            foreach (var hid in DeviceList.Local.GetHidDevices(vid, pid))
            {
                Reports? reports;
                try { reports = FindReports(hid.GetReportDescriptor()); }
                catch { continue; }
                if (reports == null || !hid.TryOpen(out HidStream stream))
                    continue;

                using (stream)
                {
                    try
                    {
                        var buffer = new byte[Math.Max(reports.Attributes.Length, hid.GetMaxFeatureReportLength())];
                        buffer[0] = reports.Attributes.ReportID;
                        stream.GetFeature(buffer);
                        var count = ReadLampCount(reports.Attributes, buffer);
                        if (count > 0)
                            return new Target(vid, pid, hid.DevicePath, count);
                    }
                    catch
                    {
                        // Não respondeu: tenta a próxima interface.
                    }
                }
            }
        }
        return null;
    }

    // Pinta todas as luzes com a mesma cor. Preto apaga.
    public static void SetColor(Target target, byte r, byte g, byte b)
    {
        var hid = DeviceList.Local.GetHidDevices(target.Vid, target.Pid).FirstOrDefault(d => d.DevicePath == target.Path)
            ?? throw new InvalidOperationException(Lang.T("error.lampArrayGone"));
        var reports = FindReports(hid.GetReportDescriptor())
            ?? throw new InvalidOperationException(Lang.T("error.lampArrayGone"));
        if (!hid.TryOpen(out HidStream stream))
            throw new InvalidOperationException(OperatingSystem.IsLinux()
                ? Lang.T("error.noPermissionLinux")
                : Lang.T("error.lampArrayBusy"));

        var length = hid.GetMaxFeatureReportLength();
        using (stream)
        {
            try
            {
                stream.SetFeature(BuildControl(reports.Control, length));
                stream.SetFeature(BuildRange(reports.Range, target.LampCount, r, g, b, length));
            }
            catch (IOException) when (OperatingSystem.IsWindows())
            {
                // No Windows, a Iluminação Dinâmica pode estar segurando as luzes do aparelho.
                throw new InvalidOperationException(Lang.T("error.lampArrayBusy"));
            }
        }
    }

    // "O app controla as luzes": sem isso o aparelho ignora as cores e segue com o efeito dele.
    public static byte[] BuildControl(Report control, int length = 0) =>
        Build(control, new() { [AutonomousMode] = 0 }, length);

    // Todas as luzes (0 até a última) na mesma cor, com intensidade máxima. Flags = 1: "atualização completa".
    public static byte[] BuildRange(Report range, int lampCount, byte r, byte g, byte b, int length = 0)
    {
        uint Scale(uint usage, byte value) => (uint)Math.Round(value * (double)Max(range, usage, 255) / 255);
        return Build(range, new()
        {
            [UpdateFlags] = 1,
            [LampIdStart] = 0,
            [LampIdEnd] = (uint)Math.Max(lampCount - 1, 0),
            [Red] = Scale(Red, r),
            [Green] = Scale(Green, g),
            [Blue] = Scale(Blue, b),
            [Intensity] = Max(range, Intensity, 255),
        }, length);
    }

    public static int ReadLampCount(Report attributes, byte[] buffer)
    {
        var count = 0;
        attributes.Read(buffer, 0, (buf, bitOffset, item, _) =>
        {
            for (var e = 0; e < item.ElementCount; e++)
                if (UsageOf(item, e) == LampCount)
                    count = (int)item.ReadRaw(buf, bitOffset, e);
        });
        return count;
    }

    // Monta um relatório: cada campo recebe o valor da sua "usage"; o resto fica zero.
    private static byte[] Build(Report report, Dictionary<uint, uint> values, int length)
    {
        var buffer = new byte[Math.Max(report.Length, length)];
        report.Write(buffer, 0, (buf, bitOffset, item, _) =>
        {
            if (item.IsConstant)
                return;
            for (var e = 0; e < item.ElementCount; e++)
                if (values.TryGetValue(UsageOf(item, e), out var value))
                    item.WriteRaw(buf, bitOffset, e, item.LogicalMaximum > 0 ? Math.Min(value, (uint)item.LogicalMaximum) : value);
        });
        buffer[0] = report.ReportID;
        return buffer;
    }

    // O maior valor que um campo aceita (ex.: 255 para cores de 8 bits).
    private static uint Max(Report report, uint usage, uint fallback)
    {
        foreach (var item in report.DataItems)
            for (var e = 0; e < item.ElementCount; e++)
                if (UsageOf(item, e) == usage && item.LogicalMaximum > 0)
                    return (uint)item.LogicalMaximum;
        return fallback;
    }

    // Num campo com várias usages (ex.: vermelho, verde, azul, intensidade), cada elemento tem a sua.
    private static uint UsageOf(DataItem item, int element) =>
        item.Usages.Count == 0 ? 0 : item.Usages.GetValuesFromIndex(Math.Min(element, item.Usages.Count - 1)).FirstOrDefault();

    private static bool TryParseId(string id, out int vid, out int pid)
    {
        vid = pid = 0;
        return id.Length == 17 && id.StartsWith("VID_") && id[8..13] == "&PID_"
            && int.TryParse(id[4..8], System.Globalization.NumberStyles.HexNumber, null, out vid)
            && int.TryParse(id[13..], System.Globalization.NumberStyles.HexNumber, null, out pid);
    }
}

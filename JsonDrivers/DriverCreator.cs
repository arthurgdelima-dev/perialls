using System.Text.Json;
using System.Text.Json.Nodes;

namespace Perialls;

// "Criar driver": transforma os pacotes que o software oficial da marca mandou num driver JSON.
//
// A pessoa muda UMA coisa de cada vez no software oficial (ex.: cor vermelha, depois verde, depois azul)
// e cada mudança vira uma amostra com os pacotes que saíram para o aparelho. Comparando as amostras:
// - o pacote que muda de uma amostra para outra é o comando do controle;
// - nele, o byte que acompanha o vermelho é {r} (o mesmo para {g} e {b}); numa lista de opções, cada byte
//   que muda vira uma variável;
// - um byte que é sempre 0xFF menos a soma dos anteriores é o checksum;
// - um pacote igual em todas as amostras, depois do comando, é o "save" (gravar na memória do aparelho).
// O resultado passa pelas mesmas regras de qualquer driver (Driver.Load) antes de ser usado.
public static class DriverCreator
{
    // Um pacote enviado ao aparelho. Data não inclui o report ID.
    public sealed record Packet(bool Feature, byte ReportId, byte[] Data);

    // Uma mudança feita no software oficial: o nome da opção (ou a cor) e os pacotes que saíram.
    public sealed record Sample(string Label, List<Packet> Packets)
    {
        public (byte R, byte G, byte B)? Color { get; init; }
    }

    // Tudo o que foi gravado para um controle ("color", "brightness", "effect", "dpi", "pollingRate"...).
    public sealed record Recording(string Key, List<Sample> Samples, string? Label = null);

    public sealed record Input(string Name, IReadOnlyList<string> HardwareIds, int UsagePage, int? Usage, List<Recording> Recordings);

    public sealed record Result(string Json, List<string> Warnings);

    public static Result Create(Input input)
    {
        Require(input.Recordings.Count > 0, Lang.T("creator.nothingRecorded"));
        Require(input.HardwareIds.Count > 0, Lang.T("creator.noDevice"));

        var warnings = new List<string>();
        var controls = new JsonObject();
        JsonObject? save = null;
        (bool Feature, byte ReportId)? kind = null;
        var reportLength = 0;
        var anyChecksum = false;

        foreach (var recording in input.Recordings)
        {
            var found = Analyze(recording, warnings);
            kind ??= (found.Command.Feature, found.Command.ReportId);
            Require(kind == (found.Command.Feature, found.Command.ReportId), Lang.T("creator.mixedReports", recording.Key));
            reportLength = Math.Max(reportLength, found.ReportLength);
            anyChecksum |= found.ChecksumAt != null;

            var control = new JsonObject { ["bytes"] = found.Bytes };
            if (recording.Label is { Length: > 0 } label)
                control["label"] = label;
            if (found.ChecksumAt is { } at)
                control["checksumAt"] = at;
            if (found.Options is { } options)
            {
                var list = new JsonObject();
                foreach (var (optionLabel, sets) in options)
                    list[optionLabel] = sets.Count == 1 && sets.ContainsKey(recording.Key)
                        ? sets[recording.Key]
                        : new JsonObject(sets.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
                control["options"] = list;
            }
            controls[recording.Key] = control;

            if (found.Save is { } s && save == null)
                save = new JsonObject { ["bytes"] = Hex(s.Data, Trim(s.Data)) };
        }

        var devices = new JsonArray(input.HardwareIds.Distinct().Select(id =>
            (JsonNode)new JsonObject { ["vid"] = "0x" + id[4..8], ["pid"] = "0x" + id[13..] }).ToArray());
        var driver = new JsonObject
        {
            ["name"] = input.Name.Trim(),
            ["devices"] = devices,
            ["interface"] = new JsonObject
            {
                ["usagePage"] = $"0x{input.UsagePage:X4}",
                ["usage"] = input.Usage is { } u ? $"0x{u:X2}" : null,
                ["reportId"] = kind!.Value.ReportId,
                ["reportLength"] = reportLength,
                ["type"] = kind.Value.Feature ? "feature" : "output",
            },
            ["checksum"] = anyChecksum ? "ff-minus-sum" : "none",
            ["controls"] = controls,
        };
        if (input.Usage == null)
            ((JsonObject)driver["interface"]!).Remove("usage");
        if (save != null)
            driver["save"] = save;

        var json = driver.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        // As mesmas regras de qualquer driver: se não passar, não é usado.
        if (Driver.Load(System.Text.Encoding.UTF8.GetBytes(json), isLocal: true, out var error) == null)
            throw new DriverException(Lang.T("creator.invalid", error));
        return new Result(json, warnings);
    }

    // O que foi descoberto para um controle.
    private sealed record Found(Packet Command, string Bytes, int ReportLength, int? ChecksumAt,
        List<(string Label, Dictionary<string, int> Sets)>? Options, Packet? Save);

    private static Found Analyze(Recording recording, List<string> warnings)
    {
        var key = recording.Key;
        var isColor = key == "color";
        var samples = recording.Samples.Select(s => s with { Packets = Collapse(s.Packets) }).ToList();
        Require(samples.Count >= (isColor ? 3 : 2), Lang.T(isColor ? "creator.needColors" : "creator.needOptions", key));
        Require(samples.All(s => s.Packets.Count > 0), Lang.T("creator.emptySample", key));
        if (isColor)
            Require(samples.All(s => s.Color != null), Lang.T("creator.needColors", key));

        // Todas as amostras precisam ter os mesmos pacotes, na mesma ordem, mudando só o conteúdo.
        var first = samples[0].Packets;
        Require(samples.All(s => s.Packets.Count == first.Count
                && s.Packets.Zip(first).All(p => p.First.Feature == p.Second.Feature && p.First.ReportId == p.Second.ReportId
                    && p.First.Data.Length == p.Second.Data.Length)),
            Lang.T("creator.shapeChanged", key));

        var varying = Enumerable.Range(0, first.Count)
            .Where(i => samples.Any(s => !s.Packets[i].Data.AsSpan().SequenceEqual(first[i].Data)))
            .ToList();
        Require(varying.Count > 0, Lang.T("creator.nothingChanged", key));
        Require(varying.Count == 1, Lang.T("creator.manyCommands", key, varying.Count));

        var index = varying[0];
        var command = first[index];
        if (index > 0)
            warnings.Add(Lang.T("creator.ignoredBefore", key, index));
        var after = first.Skip(index + 1).ToList();
        if (after.Count > 1)
            warnings.Add(Lang.T("creator.ignoredAfter", key, after.Count - 1));

        var rows = samples.Select(s => s.Packets[index].Data).ToList();
        var length = rows[0].Length;
        var tokens = new string?[length];
        int? checksumAt = null;
        var variables = new List<(int Position, string Name)>();

        for (var p = 0; p < length; p++)
        {
            var column = rows.Select(r => r[p]).ToList();
            if (column.All(b => b == column[0]))
            {
                tokens[p] = column[0].ToString("X2");
                continue;
            }
            Require(p > 0, Lang.T("creator.firstByteChanges", key));

            if (isColor)
            {
                var channel = new[] { ("r", 0), ("g", 1), ("b", 2) }.FirstOrDefault(c =>
                    samples.Select((s, i) => Channel(s.Color!.Value, c.Item2) == rows[i][p]).All(x => x)).Item1;
                if (channel != null)
                {
                    tokens[p] = "{" + channel + "}";
                    continue;
                }
            }

            if (checksumAt == null && rows.All(r => r[p] == (byte)(0xFF - r.Take(p).Sum(b => b))))
            {
                checksumAt = p;
                tokens[p] = "00";
                continue;
            }

            Require(!isColor, Lang.T("creator.unknownColorByte", p));
            var name = variables.Count == 0 ? key : $"{key}{variables.Count + 1}";
            variables.Add((p, name));
            tokens[p] = "{" + name + "}";
        }

        if (isColor)
            Require(tokens.Contains("{r}") && tokens.Contains("{g}") && tokens.Contains("{b}"), Lang.T("creator.colorNotFound"));

        // Opções: cada amostra é uma opção, com o valor de cada variável nela.
        List<(string, Dictionary<string, int>)>? options = null;
        if (!isColor)
        {
            options = [];
            foreach (var (sample, row) in samples.Zip(rows))
            {
                var label = sample.Label.Trim();
                Require(label.Length is > 0 and <= 40, Lang.T("creator.optionLabel", key));
                if (options.Any(o => o.Item1 == label))
                    continue; // a mesma opção gravada duas vezes
                options.Add((label, variables.ToDictionary(v => v.Name, v => (int)row[v.Position])));
            }
        }

        // O app completa com zeros: os zeros fixos do fim não precisam ir no driver.
        // O checksum fica depois do comando (o app calcula e põe no lugar dele).
        var end = 1;
        for (var p = 0; p < length; p++)
            if (tokens[p] != "00" && p != checksumAt)
                end = p + 1;
        Require(checksumAt == null || checksumAt >= end, Lang.T("creator.checksumInside", key));
        var bytes = string.Join(' ', tokens.Take(end));
        var save = after.FirstOrDefault();
        return new Found(command, bytes, length, checksumAt, options, save);
    }

    // Alguns programas mandam o mesmo pacote duas vezes seguidas: conta uma só.
    private static List<Packet> Collapse(List<Packet> packets) =>
        packets.Where((p, i) => i == 0 || !(p.Feature == packets[i - 1].Feature && p.ReportId == packets[i - 1].ReportId
            && p.Data.AsSpan().SequenceEqual(packets[i - 1].Data))).ToList();

    private static byte Channel((byte R, byte G, byte B) c, int i) => i switch { 0 => c.R, 1 => c.G, _ => c.B };

    // Até o último byte diferente de zero (o app completa o resto com zeros).
    private static int Trim(byte[] data)
    {
        var end = data.Length;
        while (end > 1 && data[end - 1] == 0)
            end--;
        return end;
    }

    private static string Hex(byte[] data, int count) => string.Join(' ', data.Take(count).Select(b => b.ToString("X2")));

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new DriverException(message);
    }

    // ---- Gravações do espião dos sites oficiais (tools/hid-espiao.js, salvarTudo()) ----

    // Cada pacote enviado com o nome da ação marcada com marca('...'). Os recebidos ficam de fora.
    public static List<(string Action, Packet Packet)> ReadSpyLog(string json)
    {
        var list = new List<(string, Packet)>();
        foreach (var item in JsonNode.Parse(json)?.AsArray() ?? [])
        {
            var type = item?["tipo"]?.GetValue<string>() ?? "";
            if (!type.StartsWith("ENVIA"))
                continue;
            var data = (item!["bytes"]?.GetValue<string>() ?? "")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(h => Convert.ToByte(h, 16)).ToArray();
            list.Add((item["acao"]?.GetValue<string>() ?? "", new Packet(type.EndsWith("feature"), (byte)(item["reportId"]?.GetValue<int>() ?? 0), data)));
        }
        return list;
    }
}

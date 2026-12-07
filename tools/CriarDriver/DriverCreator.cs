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
        Require(input.Recordings.Count > 0, Msg("nothingRecorded"));
        Require(input.HardwareIds.Count > 0, Msg("noDevice"));

        var warnings = new List<string>();
        var controls = new JsonObject();
        JsonObject? save = null;
        (bool Feature, byte ReportId)? kind = null;
        var reportLength = 0;
        var anyChecksum = false;

        var analyzed = input.Recordings.Select(r => (Recording: r, Found: Analyze(r, warnings))).ToList();
        var defaults = ShareVariables(analyzed.Select(a => a.Found).ToList());

        foreach (var (recording, found) in analyzed)
        {
            kind ??= (found.Command.Feature, found.Command.ReportId);
            Require(kind == (found.Command.Feature, found.Command.ReportId), Msg("mixedReports", recording.Key));
            reportLength = Math.Max(reportLength, found.ReportLength);
            anyChecksum |= found.ChecksumAt != null;

            var control = new JsonObject { ["bytes"] = Join(found.Tokens, found.ChecksumAt, recording.Key) };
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
                if (defaults.TryGetValue(recording.Key, out var initial))
                    control["default"] = initial;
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
            throw new DriverException(Msg("invalid", error));
        return new Result(json, warnings);
    }

    // O que foi descoberto para um controle.
    private sealed record Found(string Key, Packet Command, string?[] Tokens, int ReportLength, int? ChecksumAt,
        List<(string Label, Dictionary<string, int> Sets)>? Options, Packet? Save);

    // Vários controles no mesmo comando (ex.: cor, brilho e efeito no 0x07): o byte que é variável num
    // controle fica fixo nos outros, porque só ele mudou naquela gravação. Aqui ele vira a variável em todos,
    // senão mudar a cor voltaria o brilho ao valor da gravação. A opção inicial de cada controle é a que
    // estava ligada enquanto os outros eram gravados. Devolve o nome da opção inicial de cada controle.
    private static Dictionary<string, string> ShareVariables(List<Found> found)
    {
        var defaults = new Dictionary<string, string>();
        foreach (var group in found.GroupBy(f => (f.Tokens[0], f.Tokens.Length, f.ChecksumAt)))
        {
            var variables = new Dictionary<int, string>();
            foreach (var f in group)
                for (var p = 0; p < f.Tokens.Length; p++)
                    if (f.Tokens[p] is { } t && t.StartsWith('{'))
                        variables.TryAdd(p, t);

            foreach (var f in group)
            {
                for (var p = 0; p < f.Tokens.Length; p++)
                {
                    if (!variables.TryGetValue(p, out var name) || f.Tokens[p] == name || f.Tokens[p]!.StartsWith('{'))
                        continue;
                    var seen = Convert.ToInt32(f.Tokens[p], 16);
                    f.Tokens[p] = name;

                    // A opção do outro controle que tem esse valor vira a inicial dele.
                    var variable = name.Trim('{', '}');
                    var owner = group.FirstOrDefault(o => o.Options?.Any(op => op.Sets.ContainsKey(variable)) == true);
                    var start = owner?.Options!.FirstOrDefault(op => op.Sets.GetValueOrDefault(variable, -1) == seen).Label;
                    if (start != null)
                        defaults.TryAdd(owner!.Key, start);
                }
            }
        }
        return defaults;
    }

    // Os bytes do driver: até o último que não é zero fixo. O checksum vai como "00" (o app calcula).
    private static string Join(string?[] tokens, int? checksumAt, string key)
    {
        var end = 1;
        for (var p = 0; p < tokens.Length; p++)
            if (tokens[p] != "00" && p != checksumAt)
                end = p + 1;
        return string.Join(' ', tokens.Take(end));
    }

    private static Found Analyze(Recording recording, List<string> warnings)
    {
        var key = recording.Key;
        var isColor = key == "color";
        var samples = recording.Samples.Select(s => s with { Packets = Collapse(s.Packets) }).ToList();
        Require(samples.Count >= (isColor ? 3 : 2), Lang.T(isColor ? "creator.needColors" : "creator.needOptions", key));
        Require(samples.All(s => s.Packets.Count > 0), Msg("emptySample", key));
        if (isColor)
            Require(samples.All(s => s.Color != null), Msg("needColors", key));

        // Todas as amostras precisam ter os mesmos pacotes, na mesma ordem, mudando só o conteúdo.
        var first = samples[0].Packets;
        Require(samples.All(s => s.Packets.Count == first.Count
                && s.Packets.Zip(first).All(p => p.First.Feature == p.Second.Feature && p.First.ReportId == p.Second.ReportId
                    && p.First.Data.Length == p.Second.Data.Length)),
            Msg("shapeChanged", key));

        var varying = Enumerable.Range(0, first.Count)
            .Where(i => samples.Any(s => !s.Packets[i].Data.AsSpan().SequenceEqual(first[i].Data)))
            .ToList();
        Require(varying.Count > 0, Msg("nothingChanged", key));
        Require(varying.Count == 1, Msg("manyCommands", key, varying.Count));

        var index = varying[0];
        var command = first[index];
        if (index > 0)
            warnings.Add(Msg("ignoredBefore", key, index));
        var after = first.Skip(index + 1).ToList();
        if (after.Count > 1)
            warnings.Add(Msg("ignoredAfter", key, after.Count - 1));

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
            Require(p > 0, Msg("firstByteChanges", key));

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

            Require(!isColor, Msg("unknownColorByte", p));
            var name = variables.Count == 0 ? key : $"{key}{variables.Count + 1}";
            variables.Add((p, name));
            tokens[p] = "{" + name + "}";
        }

        if (isColor)
            Require(tokens.Contains("{r}") && tokens.Contains("{g}") && tokens.Contains("{b}"), Msg("colorNotFound"));

        // Opções: cada amostra é uma opção, com o valor de cada variável nela.
        List<(string, Dictionary<string, int>)>? options = null;
        if (!isColor)
        {
            options = [];
            foreach (var (sample, row) in samples.Zip(rows))
            {
                var label = sample.Label.Trim();
                Require(label.Length is > 0 and <= 40, Msg("optionLabel", key));
                if (options.Any(o => o.Item1 == label))
                    continue; // a mesma opção gravada duas vezes
                options.Add((label, variables.ToDictionary(v => v.Name, v => (int)row[v.Position])));
            }
        }

        // O app completa com zeros: os zeros fixos do fim não precisam ir no driver.
        var save = after.FirstOrDefault();
        return new Found(key, command, tokens, length, checksumAt, options, save);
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

    // ---- Arquivo de gravação (o que o assistente ou um script grava, para gerar o driver depois) ----
    // { "name": "...", "devices": ["VID_...&PID_..."], "usagePage": "0xFFFF", "usage": "0x02",
    //   "recordings": [ { "key": "color", "samples": [ { "label": "vermelho", "color": "#FF0000",
    //     "packets": [ { "feature": true, "reportId": 0, "bytes": "07 01 ..." } ] } ] } ] }
    public static Input ReadRecording(string json)
    {
        var root = JsonNode.Parse(json) ?? throw new DriverException(Msg("nothingRecorded"));
        int Number(string? text) => text is { } t && t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? Convert.ToInt32(t[2..], 16) : int.Parse(text ?? "0");
        byte[] Bytes(string? text) => (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => Convert.ToByte(h, 16)).ToArray();

        var recordings = new List<Recording>();
        foreach (var r in root["recordings"]?.AsArray() ?? [])
        {
            var samples = new List<Sample>();
            foreach (var s in r!["samples"]?.AsArray() ?? [])
            {
                var packets = (s!["packets"]?.AsArray() ?? []).Select(p => new Packet(
                    p!["feature"]?.GetValue<bool>() ?? true, (byte)(p["reportId"]?.GetValue<int>() ?? 0), Bytes(p["bytes"]?.GetValue<string>()))).ToList();
                (byte, byte, byte)? color = s["color"]?.GetValue<string>() is { Length: 7 } hex
                    ? (Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16))
                    : null;
                samples.Add(new Sample(s["label"]?.GetValue<string>() ?? "", packets) { Color = color });
            }
            recordings.Add(new Recording(r["key"]?.GetValue<string>() ?? "", samples, r["label"]?.GetValue<string>()));
        }
        var usage = root["usage"]?.GetValue<string>();
        return new Input(root["name"]?.GetValue<string>() ?? "",
            (root["devices"]?.AsArray() ?? []).Select(d => d!.GetValue<string>()).ToList(),
            Number(root["usagePage"]?.GetValue<string>()), usage == null ? null : Number(usage), recordings);
    }

    // Mensagens da ferramenta (só para quem cria drivers, por isso ficam aqui e não nos textos do app).
    static readonly Dictionary<string, string> Messages = new()
    {
        ["nothingRecorded"] = "Nada foi gravado ainda.",
        ["noDevice"] = "Escolha o aparelho do driver.",
        ["mixedReports"] = "O controle {0} usa outro tipo de pacote que os demais. Grave só os controles de uma mesma tela do software oficial.",
        ["needColors"] = "Para a cor, grave pelo menos 3 cores diferentes (ex.: vermelho, verde e azul).",
        ["needOptions"] = "Para {0}, grave pelo menos 2 opções diferentes.",
        ["emptySample"] = "Em {0}, uma das mudanças não mandou nenhum pacote. Confira se o software oficial aplicou a mudança.",
        ["shapeChanged"] = "Em {0}, os pacotes mudaram de quantidade ou de tamanho entre as gravações. Grave de novo mudando só uma coisa de cada vez.",
        ["nothingChanged"] = "Em {0}, os pacotes foram iguais em todas as gravações: nada mudou. Escolha valores diferentes no software oficial.",
        ["manyCommands"] = "Em {0}, {1} pacotes mudaram ao mesmo tempo. Um driver JSON só sabe mandar um comando por controle.",
        ["ignoredBefore"] = "Em {0}, {1} pacote(s) antes do comando não entraram no driver. Se o aparelho não responder no teste, ele precisa deles.",
        ["ignoredAfter"] = "Em {0}, só o primeiro pacote depois do comando virou o \"salvar\"; {1} outro(s) ficaram de fora.",
        ["firstByteChanges"] = "Em {0}, o primeiro byte do comando muda. Ele precisa ser fixo: grave de novo mudando só esse controle.",
        ["unknownColorByte"] = "O byte {0} do comando de cor muda, mas não acompanha nenhuma das cores. O aparelho pode usar cores em outra escala.",
        ["colorNotFound"] = "Não achei o vermelho, o verde e o azul no comando. Confira se as cores escolhidas no software oficial foram as pedidas.",
        ["optionLabel"] = "Em {0}, toda opção precisa de um nome (até 40 letras).",
        ["invalid"] = "O driver gerado não passou nas regras: {0}",
    };

    static string Msg(string key, params object[] args) => string.Format(Messages[key], args);
}

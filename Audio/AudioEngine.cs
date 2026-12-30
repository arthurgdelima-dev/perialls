using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Perialls;

// Quem aplica o equalizador no som do sistema. O Perialls só escreve a configuração: nada dele fica rodando.
//   Windows: Equalizer APO (gratuito). Se não estiver instalado, o app baixa o instalador oficial e abre.
//   Linux: o próprio PipeWire (filter-chain), sem instalar nada.
public interface IAudioEngine
{
    AudioEngineState State { get; }

    // Só no Windows: baixa e abre o instalador. Devolve o que a pessoa precisa fazer na janela dele.
    Task<string> SetupAsync();

    // Aplica os ganhos (um por faixa de AudioModes.Bands). Demora um pouco: chame fora da tela.
    void Apply(double preamp, IReadOnlyList<double> gains);
}

public enum AudioEngineState { Ready, NeedsSetup, Unavailable }

public static class AudioEngine
{
    public static IAudioEngine? Current { get; } =
        OperatingSystem.IsWindows() ? new EqualizerApo()
        : OperatingSystem.IsLinux() ? new PipeWireEqualizer()
        : null;

    internal static string Number(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    // Roda um programa e devolve a saída. Erro se ele falhar ou demorar demais.
    internal static string Run(string program, params string[] args)
    {
        var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException(program);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(15000))
        {
            process.Kill();
            throw new TimeoutException(program);
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{program}: {error.Result.Trim()}");
        return output.Result;
    }
}

// ---- Windows: Equalizer APO ----
//
// Ele lê a pasta config (o caminho fica no registro) e recarrega sozinho quando um arquivo muda.
// O Perialls escreve só o perialls.txt e coloca "Include: perialls.txt" no config.txt uma vez.
public sealed class EqualizerApo : IAudioEngine
{
    public const string Version = "1.4.2";
    private const string Url = "https://sourceforge.net/projects/equalizerapo/files/1.4.2/EqualizerAPO-x64-1.4.2.exe/download";
    private const string Sha256 = "7403be7427bbe1936a40dded082829b6e217fc4f5990fee5cba501f0ae055afa";
    public const string Include = "Include: perialls.txt";

    // O config.txt que vem com o instalador (um exemplo de graves). Se ainda for ele, trocamos pelo nosso.
    private static readonly string[] InstallerDefault =
    [
        "Preamp: -6 dB",
        "Include: example.txt",
        "GraphicEQ: 25 0; 40 0; 63 0; 100 0; 160 0; 250 0; 400 0; 630 0; 1000 0; 1600 0; 2500 0; 4000 0; 6300 0; 10000 0; 16000 0",
    ];

    public AudioEngineState State => ConfigFolder() != null ? AudioEngineState.Ready : AudioEngineState.NeedsSetup;

    public async Task<string> SetupAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"EqualizerAPO-x64-{Version}.exe");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
        {
            var bytes = await http.GetByteArrayAsync(Url);
            if (Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() != Sha256)
                throw new InvalidOperationException(Lang.T("audio.badDownload"));
            await File.WriteAllBytesAsync(file, bytes);
        }
        // Pede administrador (o próprio instalador exige). Depois ele abre a escolha dos aparelhos.
        // Não dá para instalar em silêncio já escolhendo o aparelho: com /S o instalador ainda abre o
        // DeviceSelector (que não tem opção de linha de comando para instalar) e deixa marcada a busca de
        // atualizações, que cria uma tarefa ao entrar no Windows. Por isso o instalador abre normal e a
        // dica na tela pede para desmarcar essa opção. (Lido no código-fonte 1.4.2: Setup/Setup.nsi e
        // DeviceSelector/main.cpp.)
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        return Lang.T("audio.setupHint");
    }

    public void Apply(double preamp, IReadOnlyList<double> gains)
    {
        var folder = ConfigFolder() ?? throw new InvalidOperationException(Lang.T("audio.notInstalled"));
        try
        {
            File.WriteAllText(Path.Combine(folder, "perialls.txt"), Config(preamp, gains));
            var main = Path.Combine(folder, "config.txt");
            var current = File.Exists(main) ? File.ReadAllText(main) : "";
            var updated = WithInclude(current);
            if (updated != current)
                File.WriteAllText(main, updated);
        }
        catch (UnauthorizedAccessException)
        {
            throw new InvalidOperationException(Lang.T("audio.noPermission", folder));
        }
    }

    // O arquivo perialls.txt, no formato do Equalizer APO.
    public static string Config(double preamp, IReadOnlyList<double> gains)
    {
        var text = new StringBuilder("# Feito pelo Perialls. Ele reescreve este arquivo quando você muda o equalizador.\n");
        text.Append($"Preamp: {AudioEngine.Number(preamp)} dB\n");
        for (var i = 0; i < gains.Count; i++)
            text.Append($"Filter {i + 1}: ON PK Fc {AudioModes.Bands[i]} Hz Gain {AudioEngine.Number(gains[i])} dB Q {AudioModes.Q.ToString(CultureInfo.InvariantCulture)}\n");
        return text.ToString();
    }

    // Põe o Include no config.txt sem apagar o que a pessoa já tinha (só o exemplo do instalador sai).
    public static string WithInclude(string config)
    {
        var lines = config.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Contains(Include, StringComparer.OrdinalIgnoreCase))
            return config;
        if (lines.Length == 0 || lines.SequenceEqual(InstallerDefault))
            return Include + "\r\n";
        return config.TrimEnd() + "\r\n" + Include + "\r\n";
    }

    private static string? ConfigFolder()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        using var key = Microsoft.Win32.RegistryKey
            .OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
            .OpenSubKey(@"SOFTWARE\EqualizerAPO");
        return key?.GetValue("ConfigPath") is string path && Directory.Exists(path) ? path : null;
    }
}

// ---- Linux: PipeWire ----
//
// Um arquivo em ~/.config/pipewire/pipewire.conf.d/ cria a saída "Perialls (equalizador)", que o próprio
// PipeWire mantém, mesmo com o Perialls fechado. Na primeira vez o PipeWire reinicia (o som some por
// um instante) e essa saída vira a padrão. Depois, as mudanças vão direto, sem reiniciar nada.
public sealed class PipeWireEqualizer : IAudioEngine
{
    public const string NodeName = "effect_input.perialls";

    private static readonly string ConfigFile = Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
        "pipewire", "pipewire.conf.d", "perialls-equalizador.conf");

    public AudioEngineState State =>
        OnPath("pw-cli") && OnPath("pw-dump") ? AudioEngineState.Ready : AudioEngineState.Unavailable;

    public Task<string> SetupAsync() => Task.FromResult("");

    public void Apply(double preamp, IReadOnlyList<double> gains)
    {
        // Desligar antes de ter ligado: não cria nada.
        if (!File.Exists(ConfigFile) && preamp == 0 && gains.All(g => g == 0))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(ConfigFile)!);
        File.WriteAllText(ConfigFile, Config(preamp, gains));

        if (FindNode() is { } node)
        {
            AudioEngine.Run("pw-cli", "set-param", node.ToString(CultureInfo.InvariantCulture), "Props", Params(preamp, gains));
            return;
        }

        // Primeira vez: o PipeWire lê o arquivo novo ao reiniciar.
        AudioEngine.Run("systemctl", "--user", "restart", "pipewire.service");
        foreach (var unit in new[] { "pipewire-pulse.service", "wireplumber.service" })
        {
            try { AudioEngine.Run("systemctl", "--user", "restart", unit); }
            catch { /* sistema sem esse serviço */ }
        }
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(500);
            if (FindNode() is { } created)
            {
                AudioEngine.Run("wpctl", "set-default", created.ToString(CultureInfo.InvariantCulture));
                return;
            }
        }
        throw new InvalidOperationException(Lang.T("audio.noPipeWireNode"));
    }

    // Os nomes eq0..eq9 e preamp são os mesmos em Config e Params.
    public static string Config(double preamp, IReadOnlyList<double> gains)
    {
        var text = new StringBuilder();
        text.Append("# Feito pelo Perialls: a saída \"Perialls (equalizador)\". Apague este arquivo para tirá-la.\n");
        text.Append("context.modules = [\n  { name = libpipewire-module-filter-chain\n    args = {\n");
        text.Append("      node.description = \"Perialls (equalizador)\"\n      media.name = \"Perialls (equalizador)\"\n");
        text.Append("      filter.graph = {\n        nodes = [\n");
        // Pré-amplificador: um "high shelf" em 0 Hz muda o volume de tudo por igual.
        text.Append($"          {{ type = builtin name = preamp label = bq_highshelf control = {{ \"Freq\" = 0.0 \"Q\" = 1.0 \"Gain\" = {AudioEngine.Number(preamp)} }} }}\n");
        for (var i = 0; i < gains.Count; i++)
            text.Append($"          {{ type = builtin name = eq{i} label = bq_peaking control = {{ \"Freq\" = {AudioModes.Bands[i]}.0 \"Q\" = {AudioModes.Q.ToString(CultureInfo.InvariantCulture)} \"Gain\" = {AudioEngine.Number(gains[i])} }} }}\n");
        text.Append("        ]\n        links = [\n");
        var previous = "preamp";
        for (var i = 0; i < gains.Count; i++)
        {
            text.Append($"          {{ output = \"{previous}:Out\" input = \"eq{i}:In\" }}\n");
            previous = $"eq{i}";
        }
        text.Append("        ]\n      }\n");
        text.Append("      audio.channels = 2\n      audio.position = [ FL FR ]\n");
        text.Append($"      capture.props = {{ node.name = \"{NodeName}\" media.class = Audio/Sink }}\n");
        text.Append("      playback.props = { node.name = \"effect_output.perialls\" node.passive = true }\n");
        text.Append("    }\n  }\n]\n");
        return text.ToString();
    }

    // Os mesmos valores, para mudar com a saída já criada (pw-cli set-param ... Props).
    public static string Params(double preamp, IReadOnlyList<double> gains)
    {
        var text = new StringBuilder($"{{ params = [ \"preamp:Gain\" {AudioEngine.Number(preamp)}");
        for (var i = 0; i < gains.Count; i++)
            text.Append($" \"eq{i}:Gain\" {AudioEngine.Number(gains[i])}");
        return text.Append(" ] }").ToString();
    }

    private static int? FindNode()
    {
        foreach (var item in JsonNode.Parse(AudioEngine.Run("pw-dump"))?.AsArray() ?? [])
        {
            if (item?["type"]?.GetValue<string>() == "PipeWire:Interface:Node"
                && item["info"]?["props"]?["node.name"]?.GetValue<string>() == NodeName)
                return item["id"]?.GetValue<int>();
        }
        return null;
    }

    private static bool OnPath(string program) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, program)));
}

using System.Numerics;
using System.Reflection;
using System.Text.Json;

namespace Perialls;

// Modos do equalizador (Assets/Audio/modos.json) e as contas: ganho de cada faixa e o pré-amplificador.
// Aqui não tem som nenhum: quem processa o áudio é o motor do sistema (veja AudioEngine).
public static class AudioModes
{
    public const string Off = "off";
    public const string Custom = "custom";
    public const double MaxGain = 12; // limite das faixas, em dB
    public const double Q = 1.41;     // largura de cada faixa: uma oitava

    public sealed record Mode(string Id, Dictionary<string, string> Name, double[] Gains)
    {
        public string Label => Name.GetValueOrDefault(Lang.Current) ?? Name.GetValueOrDefault("en") ?? Id;
    }

    private sealed record File(int[] Bands, List<Mode> Modes);

    private static readonly File Data = Load();
    public static IReadOnlyList<int> Bands => Data.Bands;
    public static IReadOnlyList<Mode> All => Data.Modes;

    public static Mode? Find(string id) => Data.Modes.FirstOrDefault(m => m.Id == id);

    // Os ganhos que vão para o motor: os do modo (ou os seus, no "Personalizado") vezes a intensidade.
    public static double[] Gains(string mode, int intensity, double[]? custom)
    {
        var source = mode == Custom ? custom : Find(mode)?.Gains;
        if (source == null || source.Length != Bands.Count)
            return new double[Bands.Count]; // desligado: tudo em 0 dB, o som passa sem mudar
        var scale = Math.Clamp(intensity, 0, 100) / 100.0;
        return source.Select(g => Math.Round(Math.Clamp(g * scale, -MaxGain, MaxGain), 1)).ToArray();
    }

    // Quanto baixar o volume antes de equalizar para nada passar de 0 dB (sem distorção).
    // Calcula a curva de verdade, porque faixas vizinhas somam entre si.
    public static double Preamp(IReadOnlyList<double> gains)
    {
        var peak = 0.0;
        for (var i = 0; i <= 240; i++)
        {
            var hz = 20 * Math.Pow(1000, i / 240.0); // 20 Hz a 20 kHz
            var total = 0.0;
            for (var b = 0; b < gains.Count; b++)
                total += PeakingDb(Bands[b], gains[b], hz);
            peak = Math.Max(peak, total);
        }
        return -Math.Ceiling(peak * 10) / 10;
    }

    // Resposta de um filtro "peaking" (o mesmo do Equalizer APO e do PipeWire) numa frequência.
    private static double PeakingDb(double center, double gain, double hz, double rate = 48000)
    {
        if (gain == 0)
            return 0;
        var a = Math.Pow(10, gain / 40);
        var w0 = 2 * Math.PI * center / rate;
        var alpha = Math.Sin(w0) / (2 * Q);
        var cos = Math.Cos(w0);
        var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / rate); // e^-jw
        var num = (1 + alpha * a) + (-2 * cos) * z + (1 - alpha * a) * z * z;
        var den = (1 + alpha / a) + (-2 * cos) * z + (1 - alpha / a) * z * z;
        return 20 * Math.Log10(num.Magnitude / den.Magnitude);
    }

    private static File Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Audio.modos.json")
            ?? throw new InvalidOperationException("modos.json não está no executável");
        var file = JsonSerializer.Deserialize<File>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("modos.json vazio");
        foreach (var mode in file.Modes)
            if (mode.Gains.Length != file.Bands.Length || mode.Id is Off or Custom)
                throw new InvalidOperationException($"modos.json: o modo {mode.Id} está errado");
        return file;
    }
}

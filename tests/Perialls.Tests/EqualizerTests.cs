namespace Perialls.Tests;

// Equalizador: as contas dos modos e os arquivos que vão para o Equalizer APO e o PipeWire.
// Nada aqui mexe no som do computador.
public class EqualizerTests
{
    [Fact]
    public void EveryModeHasOneGainPerBand()
    {
        Assert.Equal(10, AudioModes.Bands.Count);
        Assert.Equal(["music", "game", "movie", "voice", "bass"], AudioModes.All.Select(m => m.Id));
        Assert.All(AudioModes.All, m => Assert.Equal(10, m.Gains.Length));
        Assert.All(AudioModes.All, m => Assert.All(m.Gains, g => Assert.InRange(g, -6, 6)));
    }

    [Fact]
    public void OffIsFlatAndNeedsNoPreamp()
    {
        var gains = AudioModes.Gains(AudioModes.Off, 100, null);
        Assert.All(gains, g => Assert.Equal(0, g));
        Assert.Equal(0, AudioModes.Preamp(gains));
    }

    [Fact]
    public void IntensityScalesTheMode()
    {
        var full = AudioModes.Gains("bass", 100, null);
        var half = AudioModes.Gains("bass", 50, null);
        Assert.Equal(6, full[0]);
        Assert.Equal(3, half[0]);
        Assert.All(AudioModes.Gains("bass", 0, null), g => Assert.Equal(0, g));
    }

    [Fact]
    public void CustomUsesYourGainsAndClampsThem()
    {
        var custom = new double[10];
        custom[3] = 20;
        custom[4] = -2;
        var gains = AudioModes.Gains(AudioModes.Custom, 100, custom);
        Assert.Equal(AudioModes.MaxGain, gains[3]);
        Assert.Equal(-2, gains[4]);
        // "Personalizado" sem ganhos salvos: fica plano, sem erro.
        Assert.All(AudioModes.Gains(AudioModes.Custom, 100, null), g => Assert.Equal(0, g));
    }

    [Fact]
    public void PreampCoversNeighbouringBands()
    {
        // Duas faixas vizinhas de +6 dB somam mais de 6 dB entre elas: o pré-amplificador tem que cobrir isso.
        var gains = new double[10];
        gains[0] = 6;
        gains[1] = 6;
        var preamp = AudioModes.Preamp(gains);
        Assert.True(preamp < -6, $"preamp {preamp}");
        Assert.True(preamp > -12, $"preamp {preamp}");
        // Só cortes: nada passa de 0 dB, então não precisa baixar o volume.
        Assert.Equal(0, AudioModes.Preamp(AudioModes.Gains("voice", 0, null)));
    }

    [Fact]
    public void EqualizerApoFileUsesItsFormat()
    {
        var text = EqualizerApo.Config(-6.5, AudioModes.Gains("bass", 100, null));
        Assert.Contains("Preamp: -6.5 dB", text);
        Assert.Contains("Filter 1: ON PK Fc 31 Hz Gain 6.0 dB Q 1.4", text);
        Assert.Contains("Filter 10: ON PK Fc 16000 Hz Gain 0.0 dB Q 1.4", text);
    }

    [Fact]
    public void IncludeReplacesOnlyTheInstallerExample()
    {
        var installer = "Preamp: -6 dB\r\nInclude: example.txt\r\nGraphicEQ: 25 0; 40 0; 63 0; 100 0; 160 0; 250 0; 400 0; 630 0; 1000 0; 1600 0; 2500 0; 4000 0; 6300 0; 10000 0; 16000 0";
        Assert.Equal(EqualizerApo.Include + "\r\n", EqualizerApo.WithInclude(installer));
        Assert.Equal(EqualizerApo.Include + "\r\n", EqualizerApo.WithInclude(""));

        // A configuração da pessoa fica; o Include entra no fim, uma vez só.
        var mine = "Preamp: -3 dB\r\nInclude: meu-fone.txt\r\n";
        var updated = EqualizerApo.WithInclude(mine);
        Assert.StartsWith("Preamp: -3 dB\r\nInclude: meu-fone.txt", updated);
        Assert.EndsWith(EqualizerApo.Include + "\r\n", updated);
        Assert.Equal(updated, EqualizerApo.WithInclude(updated));
    }

    [Fact]
    public void PipeWireConfigAndLiveParamsUseTheSameNames()
    {
        var gains = AudioModes.Gains("game", 100, null);
        var config = PipeWireEqualizer.Config(-4, gains);
        Assert.Contains("libpipewire-module-filter-chain", config);
        Assert.Contains($"node.name = \"{PipeWireEqualizer.NodeName}\"", config);
        Assert.Contains("name = preamp label = bq_highshelf", config);
        Assert.Contains("name = eq9 label = bq_peaking control = { \"Freq\" = 16000.0", config);
        Assert.Contains("{ output = \"eq8:Out\" input = \"eq9:In\" }", config);
        Assert.Equal(config.Count(c => c == '{'), config.Count(c => c == '}'));
        Assert.Equal(config.Count(c => c == '['), config.Count(c => c == ']'));

        var live = PipeWireEqualizer.Params(-4, gains);
        Assert.StartsWith("{ params = [ \"preamp:Gain\" -4.0 \"eq0:Gain\" -2.0", live);
        Assert.EndsWith("\"eq9:Gain\" 1.0 ] }", live);
    }

    [Fact]
    public void NumbersIgnoreTheSystemLanguage()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("pt-BR");
            Assert.Contains("Preamp: -1.5 dB", EqualizerApo.Config(-1.5, new double[10]));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }
}

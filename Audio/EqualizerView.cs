using System.ComponentModel;
using Avalonia.Threading;

namespace Perialls;

// O equalizador na tela: um só para o sistema, mostrado no cartão de cada saída de áudio.
// Ao abrir, só mostra o que está salvo no settings.json. Só aplica quando você mexe.
public sealed class EqualizerView : INotifyPropertyChanged
{
    public static EqualizerView Shared { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    // Resultado de cada mudança (aplicado ou erro), para o rodapé da janela.
    public event Action<string>? Message;

    private readonly IAudioEngine? _engine = AudioEngine.Current;
    private readonly AudioSettings _settings;
    private DispatcherTimer? _timer;
    private bool _applying, _pending, _showBands;

    private EqualizerView()
    {
        _settings = UserSettings.Current.Audio ?? new AudioSettings();
        Bands = AudioModes.Bands.Select((hz, i) => new EqBand(this, i, hz)).ToList();
    }

    public AudioEngineState State => _engine?.State ?? AudioEngineState.Unavailable;
    public bool IsReady => State == AudioEngineState.Ready;
    public bool NeedsSetup => State == AudioEngineState.NeedsSetup;
    public bool IsUnavailable => State == AudioEngineState.Unavailable;

    public string Mode => _settings.Mode;
    public string ModeLabel => Mode switch
    {
        AudioModes.Off => Lang.T("audio.off"),
        AudioModes.Custom => Lang.T("audio.custom"),
        _ => AudioModes.Find(Mode)?.Label ?? Mode,
    };

    public IEnumerable<EqChoice> ModeChoices =>
        new[] { new EqChoice(this, AudioModes.Off, Lang.T("audio.off"), Mode == AudioModes.Off) }
            .Concat(AudioModes.All.Select(m => new EqChoice(this, m.Id, m.Label, Mode == m.Id)))
            .Concat(_settings.Custom != null
                ? [new EqChoice(this, AudioModes.Custom, Lang.T("audio.custom"), Mode == AudioModes.Custom)]
                : []);

    public int Intensity
    {
        get => _settings.Intensity;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (value == _settings.Intensity)
                return;
            _settings.Intensity = value;
            Save();
            Raise(nameof(Intensity));
            if (Mode != AudioModes.Off)
                ScheduleApply();
        }
    }

    // As 10 faixas só aparecem para quem quiser ajustar à mão.
    public bool ShowBands
    {
        get => _showBands;
        set { _showBands = value; Raise(nameof(ShowBands)); }
    }

    public List<EqBand> Bands { get; }

    // Ganho da faixa mostrado na tela: o do modo escolhido, antes da intensidade.
    internal double BaseGain(int band) =>
        (Mode == AudioModes.Custom ? _settings.Custom : AudioModes.Find(Mode)?.Gains)?.ElementAtOrDefault(band) ?? 0;

    public void SelectMode(string mode)
    {
        if (mode == Mode)
            return;
        _settings.Mode = mode;
        Save();
        RaiseMode();
        ScheduleApply();
    }

    // Mexer numa faixa vira o modo "Personalizado", começando do modo que estava.
    internal void SetBand(int band, double gain)
    {
        gain = Math.Round(Math.Clamp(gain, -AudioModes.MaxGain, AudioModes.MaxGain), 1);
        if (Math.Abs(gain - BaseGain(band)) < 0.05)
            return;
        if (Mode != AudioModes.Custom)
            _settings.Custom = Bands.Select(b => BaseGain(b.Index)).ToArray();
        _settings.Custom![band] = gain;
        _settings.Mode = AudioModes.Custom;
        Save();
        RaiseMode();
        ScheduleApply();
    }

    public async Task SetupAsync()
    {
        if (_engine == null)
            return;
        try
        {
            Message?.Invoke(Lang.T("audio.downloading"));
            Message?.Invoke(await _engine.SetupAsync());
        }
        catch (Exception ex)
        {
            Message?.Invoke(Lang.T("audio.failed", ex.Message));
        }
    }

    // Os nomes das faixas e dos modos mudam com o idioma; o estado do motor muda depois de instalar.
    public void Refresh()
    {
        Raise(nameof(State));
        Raise(nameof(IsReady));
        Raise(nameof(NeedsSetup));
        Raise(nameof(IsUnavailable));
        RaiseMode();
    }

    // Espera você parar de arrastar antes de aplicar, e nunca aplica duas vezes ao mesmo tempo.
    private void ScheduleApply()
    {
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, async (_, _) =>
        {
            _timer!.Stop();
            await ApplyAsync();
        });
        _timer.Stop();
        _timer.Start();
    }

    private async Task ApplyAsync()
    {
        if (_engine == null)
            return;
        if (_applying)
        {
            _pending = true;
            return;
        }
        _applying = true;
        try
        {
            do
            {
                _pending = false;
                var gains = AudioModes.Gains(Mode, Intensity, _settings.Custom);
                var preamp = AudioModes.Preamp(gains);
                var label = ModeLabel;
                await Task.Run(() => _engine.Apply(preamp, gains));
                Message?.Invoke(Mode == AudioModes.Off ? Lang.T("audio.turnedOff") : Lang.T("audio.applied", label, Intensity));
            } while (_pending);
        }
        catch (Exception ex)
        {
            Message?.Invoke(Lang.T("audio.failed", ex.Message));
        }
        finally
        {
            _applying = false;
        }
    }

    private void Save()
    {
        UserSettings.Current.Audio = _settings;
        UserSettings.Current.Save();
    }

    private void RaiseMode()
    {
        Raise(nameof(Mode));
        Raise(nameof(ModeLabel));
        Raise(nameof(ModeChoices));
        foreach (var band in Bands)
            band.Changed();
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record EqChoice(EqualizerView Equalizer, string Id, string Label, bool IsCurrent);

// Uma faixa do equalizador (ex.: 125 Hz), ligada a um controle deslizante.
public sealed class EqBand(EqualizerView owner, int index, int hz) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index => index;
    public string Label => hz >= 1000 ? $"{hz / 1000}k" : $"{hz}";
    public string Tip => $"{hz} Hz: {Gain:+0.0;-0.0;0} dB";

    public double Gain
    {
        get => owner.BaseGain(index);
        set => owner.SetBand(index, value);
    }

    internal void Changed()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Gain)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tip)));
    }
}

// O que fica salvo no settings.json.
public sealed class AudioSettings
{
    public string Mode { get; set; } = AudioModes.Off;
    public int Intensity { get; set; } = 100;
    public double[]? Custom { get; set; }
}

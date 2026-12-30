using System.ComponentModel;
using Avalonia.Media;

namespace Perialls;

// Uma linha da lista: um aparelho físico e o que sabemos sobre ele.
// Só a foto avisa a tela quando muda: ela chega depois, em segundo plano (veja DeviceImages).
public sealed class DeviceInfo : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Status { get; set; } = "";
    public string Battery { get; set; } = "—";
    public bool HasBattery => Battery != "—";

    // Qual ícone mostrar: "keyboard", "mouse", "headset", "controller", "fan" ou "device".
    public string Icon { get; set; } = "device";

    // Códigos USB do aparelho (ex.: "VID_046D&PID_C547"). Servem para achar o mesmo
    // aparelho no OpenRGB e para lembrar quais aparelhos você ocultou.
    public List<string> HardwareIds { get; } = [];

    // Número de série USB, quando o aparelho informa. Os perfis usam para separar dois aparelhos iguais.
    public string? Serial { get; set; }

    // Endereço do aparelho no OpenRGB. Se estiver vazio, o aparelho não tem RGB controlável.
    public string? RgbLocation { get; set; }
    public bool HasRgb => RgbLocation != null || OpenRgbSupported || HasKeyboardLighting || DriverHasColor || Lamps != null;

    // Equalizador de som, só nas saídas de áudio (o mesmo objeto em todas).
    public EqualizerView? Equalizer { get; set; }
    public bool HasEqualizer => Equalizer != null;

    // Fala o padrão HID LampArray (Iluminação Dinâmica): cor em qualquer marca, sem driver nem OpenRGB.
    public LampArray.Target? Lamps { get; set; }

    // Está na lista de aparelhos do OpenRGB, mas ele ainda não foi ligado (só liga no primeiro clique de cor).
    public bool OpenRgbSupported { get; set; }
    public bool NeedsOpenRgb => RgbLocation == null && OpenRgbSupported && !HasKeyboardLighting && !DriverHasColor && Lamps == null;

    // Cor atual: a que o aparelho informa (teclado Akko, OpenRGB) ou, se ele não informa,
    // a última que você escolheu (settings.json). Fica destacada nas bolinhas de cor.
    public string? ReportedColor { get; set; }
    public string? SavedColor { get; set; }
    public string? CurrentColor => KeyboardLighting is { } k
        ? (k.Brightness == 0 ? "#000000" : k.Multicolor ? null : $"#{k.R:X2}{k.G:X2}{k.B:X2}")
        : ReportedColor ?? SavedColor;
    public string ColorText => CurrentColor ?? "#";

    // Iluminação e Hz de teclados Akko/MonsGeek, pelo protocolo do driver oficial (sem OpenRGB).
    public MonsGeekKeyboard.Lighting? KeyboardLighting { get; set; }
    public bool HasKeyboardLighting => KeyboardLighting != null;
    public MonsGeekKeyboard.Effect? KeyboardEffect =>
        MonsGeekKeyboard.Effects.FirstOrDefault(e => e.Id == KeyboardLighting?.Effect);
    public int? ReportRateHz { get; set; }
    public IReadOnlyList<int> ReportRates { get; set; } = []; // opções de Hz (Akko ou mouse Compx)
    public bool HasReportRate => ReportRates.Count > 0;

    // DPI (só mouses Logitech com HID++, por enquanto). Para mudar, precisamos saber
    // em qual receptor (código USB) e em qual número dentro dele o mouse está.
    public int? Dpi { get; set; }
    public List<int> DpiPresets { get; set; } = [];
    public bool HasDpi => Dpi != null;
    public bool DpiSaves { get; set; } // grava no perfil do mouse: continua depois de desligar
    public int LogitechProductId { get; set; }
    public byte LogitechIndex { get; set; }

    // Mouses com chip Compx (ATK, VXE, MAD R): DPI e Hz pelo protocolo do driver oficial.
    public CompxMouse.Target? Compx { get; set; }

    // Foto oficial do aparelho, da lista drivers/fotos.json, guardada no cache (DeviceImages). Sem foto, a tela mostra o ícone grande.
    public IImage? Photo
    {
        get => _photo;
        set
        {
            _photo = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Photo)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPhoto)));
        }
    }
    private IImage? _photo;
    public bool HasPhoto => Photo != null;

    // Ligado por dentro do PC (ex.: controladora RGB num conector USB da placa-mãe). No Windows esses
    // aparelhos só aparecem se tiverem alguma função (RGB, driver); veja DeviceScanner.DropUnusedInternal.
    public bool IsInternal { get; set; }

    // Cartão da placa-mãe: a controladora RGB dela ou, sem controladora USB, um cartão só da placa.
    // BoardRgbPath diz por onde vai o RGB (Aura USB, SMBus...); BoardNotice é o aviso do cartão.
    public bool IsMotherboardRgb { get; set; }
    public string? BoardRgbPath { get; set; }
    public string? BoardNotice { get; set; }
    public bool HasBoardNotice => BoardNotice != null;

    // Aparelho Bluetooth (o nome dele é o do produto, mesmo sem código USB).
    public bool IsBluetooth { get; set; }

    // Nome que o aparelho/sistema informa, antes de você renomear. Usado para voltar ao original.
    public string OriginalName { get; set; } = "";
    public bool IsRenaming { get; set; }

    public bool IsHidden { get; set; }
    public string HideLabel => Lang.T(IsHidden ? "card.show" : "card.hide");
    public double Opacity => IsHidden ? 0.45 : 1.0;

    // Identificação estável do aparelho, usada para lembrar se ele está oculto e o nome que você deu.
    // Sem código USB (ex.: áudio), usa o nome original: o nome atual muda quando você renomeia.
    public string Key => HardwareIds.FirstOrDefault() ?? (OriginalName != "" ? OriginalName : Name);

    // Ícone do canto: baixar driver, OpenRGB, pedir suporte ou driver instalado (veja DriverCatalog).
    public DriverAction DriverAction { get; set; }
    public string DriverTip { get; set; } = "";
    public DriverIndexEntry? DriverEntry { get; set; }
    // O cartão está mostrando o aviso de driver não testado, esperando "Baixar" ou "Cancelar".
    public bool IsConfirmingDriver { get; set; }

    public bool HasDriverAction => DriverAction != DriverAction.None;

    // O ➕ já procurou suporte e não achou nada: o próximo clique abre o pedido no GitHub.
    public bool SupportSearched { get; set; }

    // Driver JSON instalado para este aparelho e os valores atuais das variáveis dele.
    public Driver? Driver { get; set; }
    public Dictionary<string, int> DriverValues { get; set; } = [];
    public bool DriverHasColor => Driver?.Controls.Any(c => c.Kind == DriverControlKind.Color) == true;
    public bool HasDriverControls => DriverControlViews.Any();
    public IEnumerable<DriverControlView> DriverControlViews =>
        Driver?.Controls.Where(c => c.Kind != DriverControlKind.Color).Select(c => new DriverControlView(this, c)) ?? [];

    // Usado só para ordenar a lista (controles primeiro, áudio no fim).
    public int SortOrder { get; set; }

    // Botões do cartão. Cada botão sabe de qual aparelho é e se é o valor atual (fica destacado).
    public IEnumerable<ColorChoice> Swatches => SwatchColors.Select(hex => new ColorChoice(this, hex));
    public IEnumerable<Choice> DpiChoices => DpiPresets.Select(d => new Choice(this, d, d == Dpi));
    public IEnumerable<Choice> BrightnessChoices => Levels.Select(l => new Choice(this, l, l == KeyboardLighting?.Brightness));
    public IEnumerable<Choice> SpeedChoices => Levels.Select(l => new Choice(this, l, l == KeyboardLighting?.Speed));
    public IEnumerable<Choice> ReportRateChoices => ReportRates.Select(hz => new Choice(this, hz, hz == ReportRateHz));

    // As mesmas cores no seletor de "Sincronizar RGB" (sem aparelho: vale para todos).
    public static IEnumerable<ColorChoice> SyncSwatches => SwatchColors.Select(hex => new ColorChoice(null, hex));

    // Cores rápidas para RGB. A última (preto) desliga os LEDs.
    private static readonly string[] SwatchColors =
        ["#FF0000", "#FF6A00", "#FFD000", "#00FF40", "#00E5FF", "#0040FF", "#8A00FF", "#FF00A0", "#FFFFFF", "#000000"];

    // Níveis de brilho e velocidade dos teclados Akko/MonsGeek (0 a 4).
    private static readonly int[] Levels = [0, 1, 2, 3, 4];
}

// Um botão de valor (DPI, brilho, velocidade, Hz).
public sealed record Choice(DeviceInfo Device, int Value, bool IsCurrent);

// Um botão de cor. Sem aparelho (Device null) é o de "Sincronizar RGB".
public sealed record ColorChoice(DeviceInfo? Device, string Hex)
{
    public IBrush Brush { get; } = SolidColorBrush.Parse(Hex);
    public bool IsCurrent => string.Equals(Device?.CurrentColor, Hex, StringComparison.OrdinalIgnoreCase);
    public IBrush Stroke => IsCurrent ? Brushes.White : SolidColorBrush.Parse("#55555F");
    public double StrokeThickness => IsCurrent ? 2 : 1;
}

// Um controle do driver JSON como aparece no cartão: título, valor atual e botões (ou lista, se forem muitos).
public sealed class DriverControlView
{
    public DriverControlView(DeviceInfo device, DriverControl control)
    {
        Label = control.Label;
        var values = device.DriverValues;
        Choices = control.Kind == DriverControlKind.Range
            ? Enumerable.Range(control.Min, control.Max - control.Min + 1)
                .Select(v => new DriverChoice(device, control, v.ToString(), new Dictionary<string, int> { [control.Key] = v },
                    values.GetValueOrDefault(control.Key, -1) == v))
                .ToList()
            : control.Options
                .Select(o => new DriverChoice(device, control, o.Label, o.Sets,
                    o.Sets.All(kv => values.TryGetValue(kv.Key, out var v) && v == kv.Value)))
                .ToList();
        Selected = Choices.FirstOrDefault(c => c.IsCurrent);
    }

    public string Label { get; }
    public List<DriverChoice> Choices { get; }
    public DriverChoice? Selected { get; }
    public string Current => Selected?.Label ?? "—";

    // Até 7 opções viram botões; mais que isso, uma lista para escolher.
    public bool IsList => Choices.Count > 7;
}

// Uma escolha de um controle do driver: o nome na tela e as variáveis que ela muda.
public sealed record DriverChoice(DeviceInfo Device, DriverControl Control, string Label,
    IReadOnlyDictionary<string, int> Sets, bool IsCurrent);

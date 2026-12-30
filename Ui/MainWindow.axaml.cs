using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Perialls;

public partial class MainWindow : Window
{
    private List<DeviceInfo> _devices = [];
    private readonly HashSet<string> _hidden = HiddenDevices.Load();
    private readonly Dictionary<string, string> _names = DeviceNames.Load();

    // O RGB (OpenRGB) já foi ligado e a busca já viu os aparelhos dele.
    private bool _rgbOn;

    // A placa-mãe deste PC (lida uma vez, na primeira busca).
    private BoardInfo? _board;
    private bool _boardRead;

    // Um envio de cor que passar disso conta como falha ("não respondeu"), para nunca ficar em silêncio.
    private static readonly TimeSpan ColorTimeout = TimeSpan.FromSeconds(20);

    // Busca de fotos em andamento. Um novo Atualizar cancela a anterior.
    private CancellationTokenSource? _photoDownload;

    // Largura da faixa nas bordas da janela que serve para mudar o tamanho.
    private const double ResizeBorder = 8;

    // Deixa o ✓ de "driver instalado" mais discreto que os outros ícones.
    public static readonly IValueConverter IsInstalled =
        new FuncValueConverter<DriverAction, bool>(a => a == DriverAction.Installed);

    public MainWindow()
    {
        InitializeComponent();
        LanguageButton.Content = Lang.Current == "pt-BR" ? "PT" : "EN";
        ShowProfiles();
        Opened += async (_, _) => await RefreshAsync();
        Opened += async (_, _) => await CheckUpdateAsync();
        EqualizerView.Shared.Message += ShowEqualizerMessage;
        Closed += (_, _) => EqualizerView.Shared.Message -= ShowEqualizerMessage;
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await RefreshAsync();

    // Lê os aparelhos uma vez. Não há nada rodando sozinho: só atualiza ao abrir ou ao clicar.
    private async Task RefreshAsync()
    {
        RefreshButton.IsEnabled = false;
        StatusText.Text = Lang.T("status.searching");
        try
        {
            // A busca roda fora da tela para a janela não "congelar" enquanto o sistema responde.
            // O índice de drivers é baixado ao mesmo tempo.
            var catalog = DriverCatalog.UpdateAsync();
            var result = await Task.Run(DeviceScanner.Scan);
            var catalogWarning = await catalog;
            if (!_boardRead)
            {
                _board = await Task.Run(Motherboard.Read);
                _boardRead = true;
            }
            _devices = result.Devices;

            // Primeiro o que cada aparelho tem (RGB, driver); depois a placa-mãe ganha o cartão dela e
            // os aparelhos internos sem função saem. Só então os nomes, fotos e ocultos.
            foreach (var d in _devices)
                DriverCatalog.Describe(d);
            Motherboard.Attach(_devices, _board, Motherboard.SmbusNotice(result.OpenRgbRunning));
            DeviceScanner.DropUnusedInternal(_devices);
            _devices = _devices.OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToList();
            foreach (var d in _devices)
            {
                d.OriginalName = d.Name;
                d.IsHidden = _hidden.Contains(d.Key);
                d.Photo = DeviceImages.FromCache(d);
                d.SavedColor = UserSettings.Current.Find(d)?.Color;
                if (_names.TryGetValue(d.Key, out var custom))
                    d.Name = custom;
                DriverCatalog.Describe(d); // de novo: o cartão da placa pode ter sido criado agora
            }
            ShowDevices();

            _photoDownload?.Cancel();
            _photoDownload = new CancellationTokenSource();
            _ = DownloadMissingPhotosAsync(_devices, _photoDownload.Token);

            var hiddenCount = _devices.Count(d => d.IsHidden);
            StatusText.Text = Lang.T("status.count", _devices.Count - hiddenCount)
                + (hiddenCount > 0 ? Lang.T("status.hiddenCount", hiddenCount) : "")
                + Lang.T("status.updatedAt", DateTime.Now.ToString("HH:mm:ss"));

            if (catalogWarning != null)
                StatusText.Text += "\n" + catalogWarning;
            foreach (var problem in DriverCatalog.Problems)
                StatusText.Text += "\n" + problem;

            if (_startupNotice != null)
            {
                StatusText.Text += "\n" + _startupNotice;
                _startupNotice = null;
            }

            if (result.HidAccessDenied)
                StatusText.Text += "\n" + Lang.T("status.hidDenied");

            // Teclado Akko/MonsGeek conectado, mas sem os controles: diz o porquê em vez de só sumir.
            if (_devices.Any(d => d.HardwareIds.Contains(MonsGeekKeyboard.HardwareId) && !d.HasKeyboardLighting)
                && MonsGeekKeyboard.LastProbe is { } probe)
            {
                var line = Lang.T("status.akkoNoControls", probe);
                StatusText.Text += "\n" + line;
                Diagnostics.RecordError(line);
            }

            // Linux: sem a regra do udev do OpenRGB, ele não consegue abrir os aparelhos USB de RGB.
            if (OperatingSystem.IsLinux() && OpenRgb.FindExe() is { } exe
                && LinuxDevices.UsbAccessDenied(_devices.Where(d => d.OpenRgbSupported)))
                StatusText.Text += "\n" + Lang.T("status.openRgbUdev",
                    $"\"{exe}\" --print-udev-rules | sudo tee /etc/udev/rules.d/60-openrgb.rules > /dev/null && sudo udevadm control --reload-rules && sudo udevadm trigger");
        }
        catch (Exception ex)
        {
            ShowFailure(Lang.T("status.scanError", ex.Message));
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    // Fotos oficiais que ainda não estão no cache: uma de cada vez, sem travar a tela.
    // Enquanto isso o cartão mostra o ícone; quando a foto chega, só aquele cartão muda.
    // Aparelho fora da lista de fotos (ou download que falhou): fica o ícone, sem aviso.
    private static async Task DownloadMissingPhotosAsync(List<DeviceInfo> devices, CancellationToken cancel)
    {
        foreach (var device in devices.Where(d => d.Photo == null && !d.IsHidden).ToList())
        {
            if (cancel.IsCancellationRequested)
                return;
            var photo = await Task.Run(() => DeviceImages.DownloadAsync(device, cancel));
            if (photo != null && !cancel.IsCancellationRequested)
                device.Photo = photo;
        }
    }

    // Mostra a lista, escondendo os aparelhos ocultos (a não ser que "Mostrar ocultos" esteja marcado).
    private void ShowDevices()
    {
        var showHidden = ShowHiddenBox.IsChecked == true;
        DeviceList.ItemsSource = _devices.Where(d => showHidden || !d.IsHidden).ToList();
        EqualizerView.Shared.Refresh(); // ex.: o Equalizer APO acabou de ser instalado
    }

    private void ShowHidden_Changed(object? sender, RoutedEventArgs e) => ShowDevices();

    private void ToggleHidden_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not DeviceInfo device)
            return;

        device.IsHidden = !device.IsHidden;
        if (device.IsHidden)
            _hidden.Add(device.Key);
        else
            _hidden.Remove(device.Key);

        HiddenDevices.Save(_hidden);
        ShowDevices();
    }

    // Dois cliques no nome abrem a caixa para renomear.
    private void DeviceName_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not DeviceInfo device)
            return;

        device.IsRenaming = true;
        ShowDevices();
    }

    private void RenameBox_Attached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        // Espera a caixa aparecer na tela antes de pôr o cursor nela.
        if (sender is TextBox { DataContext: DeviceInfo { IsRenaming: true } } box)
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Loaded);
    }

    // Enter salva, Esc cancela. Nome vazio volta para o nome original.
    private void RenameBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: DeviceInfo device } box || e.Key is not (Key.Enter or Key.Escape))
            return;

        if (e.Key == Key.Enter)
        {
            var name = (box.Text ?? "").Trim();
            if (name == "" || name == device.OriginalName)
            {
                _names.Remove(device.Key);
                device.Name = device.OriginalName;
            }
            else
            {
                _names[device.Key] = name;
                device.Name = name;
            }
            DeviceNames.Save(_names);
        }

        e.Handled = true;
        device.IsRenaming = false;
        ShowDevices();
    }

    private void RenameBox_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: DeviceInfo { IsRenaming: true } device })
        {
            device.IsRenaming = false;
            ShowDevices();
        }
    }

    // Ícone do canto do cartão.
    private async void DriverIcon_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not DeviceInfo device)
            return;

        switch (device.DriverAction)
        {
            case DriverAction.RequestSupport when device.SupportSearched:
                await OpenLinkAsync(DriverCatalog.SupportRequestUrl(device));
                StatusText.Text = Lang.T("status.supportOpened");
                break;
            case DriverAction.RequestSupport:
                await SearchSupportAsync(device);
                break;
            case DriverAction.Download or DriverAction.Update when device.DriverEntry is { Experimental: true }:
                // Ninguém testou neste aparelho: o cartão avisa antes, com "Baixar" e "Cancelar".
                device.IsConfirmingDriver = !device.IsConfirmingDriver;
                ShowDevices();
                break;
            case DriverAction.Download or DriverAction.Update when device.DriverEntry is { } entry:
                await InstallDriverAsync(entry);
                break;
            case DriverAction.Installed:
                StatusText.Text = device.DriverTip;
                break;
        }
    }

    private async void DriverConfirm_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not DeviceInfo { DriverEntry: { } entry } device)
            return;
        device.IsConfirmingDriver = false;
        ShowDevices();
        await InstallDriverAsync(entry);
    }

    private void DriverCancel_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not DeviceInfo device)
            return;
        device.IsConfirmingDriver = false;
        ShowDevices();
    }

    private async Task InstallDriverAsync(DriverIndexEntry entry)
    {
        StatusText.Text = Lang.T("status.downloadingDriver", entry.Name);
        var (ok, message) = await DriverCatalog.InstallAsync(entry);
        StatusText.Text = message;
        if (!ok)
            return;
        // Ativa na hora: os cartões dos aparelhos desse driver ganham os controles.
        foreach (var d in _devices)
            DriverCatalog.Describe(d);
        ShowDevices();
    }

    // ➕ "Procurar suporte": tenta resolver o aparelho na hora, sem depender do GitHub.
    // 1) baixa o índice de drivers de novo e, se alguém já fez o driver, instala;
    // 2) confere se ele fala o padrão HID LampArray (cor em qualquer marca);
    // 3) a lista nova do OpenRGB também entra no passo 1.
    // Se nada servir, o ícone passa a abrir o pedido no GitHub (só se você clicar de novo).
    private async Task SearchSupportAsync(DeviceInfo device)
    {
        StatusText.Text = Lang.T("status.supportSearching", device.Name);
        var warning = await DriverCatalog.UpdateAsync();

        DriverCatalog.Describe(device);
        if (device.DriverAction is DriverAction.Download && device.DriverEntry is { } entry)
        {
            if (entry.Experimental)
            {
                device.IsConfirmingDriver = true;
                ShowDevices();
                StatusText.Text = Lang.T("status.supportExperimental", device.Name);
                return;
            }
            StatusText.Text = Lang.T("status.downloadingDriver", entry.Name);
            var (ok, message) = await DriverCatalog.InstallAsync(entry);
            foreach (var d in _devices)
                DriverCatalog.Describe(d);
            ShowDevices();
            StatusText.Text = ok ? Lang.T("status.supportDriver", entry.Name, device.Name) : message;
            return;
        }

        if (device.Lamps == null && DeviceScanner.CanUseLampArray(device))
        {
            try { device.Lamps = await Task.Run(() => LampArray.Probe(device.HardwareIds)); }
            catch { /* ocupado ou sem permissão: segue como "não achou" */ }
        }
        DriverCatalog.Describe(device);

        if (device.Lamps != null)
            StatusText.Text = Lang.T("status.supportLampArray", device.Name, device.Lamps.LampCount);
        else if (device.OpenRgbSupported)
            StatusText.Text = Lang.T("status.supportOpenRgb", device.Name);
        else
        {
            device.SupportSearched = true;
            device.DriverTip = Lang.T("tip.supportNotFound");
            StatusText.Text = Lang.T("status.supportNotFound", device.Name)
                + (warning != null ? "\n" + warning : "");
        }
        ShowDevices();
    }

    // Mostra um erro no rodapé e guarda para o "Copiar diagnóstico".
    private void ShowFailure(string message)
    {
        StatusText.Text = message;
        Diagnostics.RecordError(message);
    }

    // "Copiar diagnóstico": sistema, versão, aparelhos, OpenRGB e últimos erros na área de transferência.
    // Sem área de transferência, grava num arquivo e mostra onde.
    private async void CopyDiagnostics_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var openRgb = await Task.Run(OpenRgb.Describe);
            var text = Diagnostics.Build(_devices, _board, openRgb, _rgbOn);
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(text);
                StatusText.Text = Lang.T("status.diagnosticsCopied", text.Split('\n').Length);
            }
            else
            {
                var path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Perialls", "diagnostico.txt");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                await System.IO.File.WriteAllTextAsync(path, text);
                StatusText.Text = Lang.T("status.diagnosticsSaved", path);
            }
        }
        catch (Exception ex)
        {
            ShowFailure(Lang.T("status.diagnosticsFailed", ex.Message));
        }
    }

    private async Task OpenLinkAsync(string url)
    {
        if (!await Launcher.LaunchUriAsync(new Uri(url)))
            StatusText.Text = Lang.T("status.browserFailed", url);
    }

    private async void Swatch_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ColorChoice choice)
            return;
        if (choice.Device == null)
        {
            SyncButton.Flyout?.Hide();
            await SyncColorAsync(choice.Hex);
        }
        else
        {
            await ApplyColorAsync(choice.Device, choice.Hex);
        }
    }

    private async void CustomColor_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox { DataContext: DeviceInfo device } box)
            await ApplyColorAsync(device, box.Text ?? "");
    }

    private async Task ApplyColorAsync(DeviceInfo device, string hex)
    {
        if (ParseColor(hex) is not { } color)
            return;
        var (r, g, b) = color;
        StatusText.Text = Lang.T("status.sendingColor", ColorText(r, g, b), device.Name);

        // Primeira cor num aparelho do OpenRGB: liga o OpenRGB embutido e busca de novo (os cartões são recriados).
        if (device.NeedsOpenRgb)
        {
            if (!await EnsureRgbAsync())
                return;
            device = _devices.FirstOrDefault(d => d.Key == device.Key) ?? device;
        }

        var error = await SetColorAsync(device, r, g, b);
        ShowDevices();
        if (error != null)
            ShowFailure(Lang.T("status.colorFailed", device.Name, error));
        else
            StatusText.Text = Lang.T("status.forDevice", (r, g, b) == (0, 0, 0) ? Lang.T("status.ledsOff") : Lang.T("status.colorApplied", ColorText(r, g, b)), device.Name);
    }

    // Sincronizar RGB: a mesma cor em todos os aparelhos com RGB (OpenRGB, drivers JSON e o teclado Akko).
    // Todos recebem ao mesmo tempo; se um falhar, os outros seguem e o rodapé diz qual falhou.
    private async void SyncCustomColor_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            SyncButton.Flyout?.Hide();
            await SyncColorAsync(box.Text ?? "");
        }
    }

    private async Task SyncColorAsync(string hex)
    {
        if (ParseColor(hex) is not { } color)
            return;
        var (r, g, b) = color;

        // Sincronizar liga o OpenRGB embutido (se ainda não estiver ligado), para incluir memória, placa de vídeo etc.
        if (OpenRgb.FindExe() != null && !await EnsureRgbAsync())
            return;

        var targets = _devices.Where(d => d.HasRgb).ToList();
        if (targets.Count == 0)
        {
            StatusText.Text = Lang.T("status.syncNone");
            return;
        }

        SyncButton.IsEnabled = false;
        StatusText.Text = Lang.T("status.syncApplying", ColorText(r, g, b), targets.Count);
        var errors = await Task.WhenAll(targets.Select(d => SetColorAsync(d, r, g, b)));
        SyncButton.IsEnabled = true;
        ShowDevices();

        var failed = targets.Zip(errors).Where(x => x.Second != null).Select(x => $"{x.First.Name} ({x.Second})").ToList();
        if (failed.Count == 0)
            StatusText.Text = Lang.T("status.syncDone", ColorText(r, g, b), targets.Count);
        else
            ShowFailure(Lang.T("status.syncPartial", ColorText(r, g, b), targets.Count - failed.Count, targets.Count, string.Join(", ", failed)));
    }

    // Pinta um aparelho pelo caminho que ele tiver. Devolve null se deu certo, ou o motivo da falha.
    // Todo caminho confere o resultado (o teclado e o OpenRGB são lidos de volta) e tem tempo-limite:
    // nunca "dá certo" sem saber, nem fica esperando para sempre.
    private static async Task<string?> SetColorAsync(DeviceInfo device, byte r, byte g, byte b)
    {
        try
        {
            return await SendColorAsync(device, r, g, b).WaitAsync(ColorTimeout);
        }
        catch (TimeoutException)
        {
            return Lang.T("error.colorTimeout", (int)ColorTimeout.TotalSeconds);
        }
    }

    private static async Task<string?> SendColorAsync(DeviceInfo device, byte r, byte g, byte b)
    {
        try
        {
            if (device.KeyboardLighting is { } current)
            {
                // Preto apaga (brilho 0). Outra cor: cor única, e volta o brilho se estava apagado.
                // Efeitos que não usam cor (Neon) trocam para o estático.
                var effect = MonsGeekKeyboard.Effects.FirstOrDefault(x => x.Id == current.Effect);
                var lighting = (r, g, b) == (0, 0, 0)
                    ? current with { Brightness = 0 }
                    : current with
                    {
                        R = r, G = g, B = b,
                        Multicolor = false,
                        Brightness = current.Brightness == 0 ? (byte)4 : current.Brightness,
                        Effect = effect is { UsesColor: false } ? (byte)1 : current.Effect,
                    };
                await SetKeyboardLightingAsync(device, lighting);
            }
            else if (device.Driver?.Controls.FirstOrDefault(c => c.Kind == DriverControlKind.Color) is { } colorControl)
            {
                await SendDriverAsync(device, colorControl, new Dictionary<string, int> { ["r"] = r, ["g"] = g, ["b"] = b });
            }
            else if (device.Lamps is { } lamps)
            {
                await Task.Run(() => LampArray.SetColor(lamps, r, g, b));
            }
            else if (device.RgbLocation != null)
            {
                await Task.Run(() => OpenRgb.SetColor(device.RgbLocation, r, g, b));
                device.ReportedColor = ColorText(r, g, b);
            }
            else if (device.OpenRgbSupported)
            {
                return Lang.T("error.rgbNotFound");
            }
            else if (device.HasBoardNotice)
            {
                return Lang.T("error.boardSmbus");
            }
            else
            {
                return Lang.T("error.noRgb");
            }

            device.SavedColor = ColorText(r, g, b);
            UserSettings.Current.Remember(device, s => s.Color = device.SavedColor);
            return null;
        }
        catch (DriverException ex)
        {
            return Lang.T("error.nothingSent", ex.Message);
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    // Liga o OpenRGB embutido (ou usa o que já estiver aberto) e busca os aparelhos de novo, para os
    // cartões ganharem o RGB. Só acontece num clique de cor ou em Sincronizar, nunca ao abrir o app.
    // Depois de ligado, ele fica aberto até o Perialls fechar.
    private async Task<bool> EnsureRgbAsync()
    {
        var error = await StartRgbAsync();
        if (error != null)
            ShowFailure(Lang.T("status.rgbFailed", error));
        return error == null;
    }

    // O mesmo, sem escrever o erro no rodapé: devolve o motivo, ou null se o RGB está ligado.
    private async Task<string?> StartRgbAsync()
    {
        if (_rgbOn)
            return null;

        SyncButton.IsEnabled = false;
        StatusText.Text = Lang.T("status.rgbStarting");
        var error = await OpenRgb.EnsureRunningAsync();
        SyncButton.IsEnabled = true;
        if (error != null)
            return error;

        _rgbOn = true;
        await RefreshAsync();
        return null;
    }

    // "#FF8800" → (255, 136, 0). Se o texto não for uma cor, avisa no rodapé e devolve null.
    private (byte R, byte G, byte B)? ParseColor(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, null, out var rgb))
            return ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        ShowFailure(Lang.T("status.invalidColor"));
        return null;
    }

    private static string ColorText(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    private async void DriverChoice_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is DriverChoice choice)
            await ApplyDriverAsync(choice.Device, choice.Control, choice.Sets, Lang.T("status.valueSet", choice.Control.Label, choice.Label));
    }

    private async void DriverList_Changed(object? sender, SelectionChangedEventArgs e)
    {
        // Sem item removido = é só a tela mostrando a opção atual, não um clique.
        if (e.RemovedItems.Count > 0 && (sender as ComboBox)?.SelectedItem is DriverChoice { IsCurrent: false } choice)
            await ApplyDriverAsync(choice.Device, choice.Control, choice.Sets, Lang.T("status.valueSet", choice.Control.Label, choice.Label));
    }

    // Envia um comando do driver JSON e mostra o resultado no rodapé.
    private async Task ApplyDriverAsync(DeviceInfo device, DriverControl control, IReadOnlyDictionary<string, int> sets, string message)
    {
        try
        {
            await SendDriverAsync(device, control, sets);
            ShowDevices();
            StatusText.Text = Lang.T("status.forDevice", message, device.Name);
        }
        catch (DriverException ex)
        {
            ShowFailure(Lang.T("status.nothingSent", ex.Message));
        }
        catch (Exception ex)
        {
            ShowFailure(Lang.T("status.deviceFailed", ex.Message));
        }
    }

    // Os valores só mudam na tela se o envio deu certo.
    private static async Task SendDriverAsync(DeviceInfo device, DriverControl control, IReadOnlyDictionary<string, int> sets)
    {
        if (device.Driver is not { } driver)
            throw new DriverException(Lang.T("error.noDriver"));

        var values = new Dictionary<string, int>(device.DriverValues);
        foreach (var (key, value) in sets)
            values[key] = value;

        await Task.Run(() => DriverRunner.Send(driver, control, values, device));
        foreach (var (key, value) in sets)
            device.DriverValues[key] = value;
        UserSettings.Current.Remember(device, s =>
        {
            foreach (var (key, value) in sets)
                s.Values[key] = value;
        });
    }

    // Anota a iluminação do teclado Akko escolhida (o próprio teclado também guarda).
    private static void RememberLighting(DeviceInfo device, MonsGeekKeyboard.Lighting lighting) =>
        UserSettings.Current.Remember(device, s =>
        {
            s.Values["effect"] = lighting.Effect;
            s.Values["brightness"] = lighting.Brightness;
            s.Values["speed"] = lighting.Speed;
        });

    private async void DpiPreset_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Choice choice)
            await ApplyDpiAsync(choice.Device, choice.Value);
    }

    private async void DpiCustom_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox { DataContext: DeviceInfo device } box)
            return;

        if (int.TryParse((box.Text ?? "").Trim(), out var dpi) && dpi >= 50 && dpi <= 50000)
            await ApplyDpiAsync(device, dpi);
        else
            StatusText.Text = Lang.T("status.invalidDpi");
    }

    private async Task ApplyDpiAsync(DeviceInfo device, int dpi)
    {
        try
        {
            var saved = await SetDpiAsync(device, dpi);
            ShowDevices(); // redesenha os cartões com o DPI novo
            StatusText.Text = Lang.T("status.forDevice",
                Lang.T(saved ? "status.dpiSaved" : "status.valueSet", "DPI", device.Dpi), device.Name);
        }
        catch (Exception ex)
        {
            ShowFailure(Lang.T("status.dpiFailed", ex.Message));
        }
    }

    // Muda o DPI (Compx grava na memória do mouse; Logitech grava no perfil onboard, se o mouse tiver).
    // Retorna se ficou gravado no mouse. Os perfis usam o mesmo caminho.
    private static async Task<bool> SetDpiAsync(DeviceInfo device, int dpi)
    {
        var saved = true;
        if (device.Compx is { } compx)
            dpi = await Task.Run(() => CompxMouse.SetDpi(compx, dpi));
        else
            saved = await Task.Run(() => LogitechHidpp.SetDpi(device.LogitechProductId, device.LogitechIndex, dpi));
        device.Dpi = dpi;
        device.DpiSaves = saved;
        UserSettings.Current.Remember(device, s => s.Dpi = dpi);
        return saved;
    }

    private async void KeyboardEffect_Changed(object? sender, SelectionChangedEventArgs e)
    {
        // Sem item removido = é só a tela mostrando o efeito atual, não um clique.
        if (e.RemovedItems.Count == 0 || sender is not ComboBox { DataContext: DeviceInfo device, SelectedItem: MonsGeekKeyboard.Effect effect })
            return;
        if (device.KeyboardLighting is { } current && current.Effect != effect.Id)
            await ApplyKeyboardLightingAsync(device, current with { Effect = effect.Id, Option = effect.DefaultOption },
                Lang.T("status.valueSet", Lang.T("control.effect"), effect.Name));
    }

    private async void KeyboardBrightness_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Choice { Device: { KeyboardLighting: { } current } device } choice)
            await ApplyKeyboardLightingAsync(device, current with { Brightness = (byte)choice.Value }, Lang.T("status.valueSet", Lang.T("control.brightness"), choice.Value));
    }

    private async void KeyboardSpeed_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Choice { Device: { KeyboardLighting: { } current } device } choice)
            await ApplyKeyboardLightingAsync(device, current with { Speed = (byte)choice.Value }, Lang.T("status.valueSet", Lang.T("control.speed"), choice.Value));
    }

    private async Task ApplyKeyboardLightingAsync(DeviceInfo device, MonsGeekKeyboard.Lighting lighting, string message)
    {
        try
        {
            await SetKeyboardLightingAsync(device, lighting);
            ShowDevices();
            StatusText.Text = Lang.T("status.forDevice", message, device.Name);
        }
        catch (Exception ex)
        {
            ShowFailure(Lang.T("status.lightingFailed", ex.Message));
        }
    }

    // Os valores só mudam na tela se o envio deu certo. O próprio teclado guarda a iluminação.
    private static async Task SetKeyboardLightingAsync(DeviceInfo device, MonsGeekKeyboard.Lighting lighting)
    {
        await Task.Run(() => MonsGeekKeyboard.SetLighting(lighting));
        device.KeyboardLighting = lighting;
        RememberLighting(device, lighting);
    }

    private async void ReportRate_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not Choice { Device: var device, Value: var hz })
            return;
        try
        {
            await SetReportRateAsync(device, hz);
            ShowDevices();
            StatusText.Text = Lang.T("status.forDevice", Lang.T("status.valueSet", Lang.T("control.pollingRate"), $"{hz} Hz"), device.Name);
        }
        catch (Exception ex)
        {
            ShowFailure(Lang.T("status.rateFailed", ex.Message));
        }
    }

    // Hz do mouse Compx (gravado na memória dele) ou do teclado Akko. Só valores que o aparelho oferece.
    private static async Task SetReportRateAsync(DeviceInfo device, int hz)
    {
        if (!device.ReportRates.Contains(hz))
            throw new ArgumentException(Lang.T("error.badRate", hz));
        if (device.Compx is { } compx)
            await Task.Run(() => CompxMouse.SetReportRate(compx, hz));
        else
            await Task.Run(() => MonsGeekKeyboard.SetReportRate(hz));
        device.ReportRateHz = hz;
        UserSettings.Current.Remember(device, s => s.ReportRateHz = hz);
    }

    // ---- Equalizador de som ----

    private void EqualizerMode_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is EqChoice { Equalizer: var equalizer, Id: var mode })
            equalizer.SelectMode(mode);
    }

    // Windows sem o Equalizer APO: baixa o instalador oficial e abre.
    private async void EqualizerSetup_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            button.IsEnabled = false;
        await EqualizerView.Shared.SetupAsync();
        if (sender is Button again)
            again.IsEnabled = true;
    }

    private void ShowEqualizerMessage(string text) => Dispatcher.UIThread.Post(() => StatusText.Text = text);

    // Quantos cartões cabem por linha: cada um tem pelo menos 240 px de largura.
    private void Cards_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var width = CardsScroll.Bounds.Width - 18; // espaço da barra de rolagem
        var columns = Math.Max(1, (int)(width / 240));
        DeviceList.Tag = Math.Floor(width / columns);
    }

    // Janela sem a barra do sistema: pelas bordas muda o tamanho; por qualquer área vazia, arrasta.
    // (O nome do aparelho fica de fora, para os dois cliques de renomear funcionarem.)
    private void Frame_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (EdgeAt(e.GetPosition(this)) is { } edge)
            BeginResizeDrag(edge, e);
        else if (e.Source is not TextBlock { Classes: var classes } || !classes.Contains("name"))
            BeginMoveDrag(e);
    }

    // Muda a setinha do mouse nas bordas, para mostrar que dá para redimensionar.
    private void Frame_PointerMoved(object? sender, PointerEventArgs e)
    {
        Frame.Cursor = EdgeAt(e.GetPosition(this)) switch
        {
            WindowEdge.West or WindowEdge.East => new Cursor(StandardCursorType.SizeWestEast),
            WindowEdge.North or WindowEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
            WindowEdge.NorthWest => new Cursor(StandardCursorType.TopLeftCorner),
            WindowEdge.NorthEast => new Cursor(StandardCursorType.TopRightCorner),
            WindowEdge.SouthWest => new Cursor(StandardCursorType.BottomLeftCorner),
            WindowEdge.SouthEast => new Cursor(StandardCursorType.BottomRightCorner),
            _ => Cursor.Default,
        };
    }

    private WindowEdge? EdgeAt(Point p)
    {
        bool left = p.X < ResizeBorder, right = p.X > Bounds.Width - ResizeBorder;
        bool top = p.Y < ResizeBorder, bottom = p.Y > Bounds.Height - ResizeBorder;
        return (top, bottom, left, right) switch
        {
            (true, _, true, _) => WindowEdge.NorthWest,
            (true, _, _, true) => WindowEdge.NorthEast,
            (_, true, true, _) => WindowEdge.SouthWest,
            (_, true, _, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.North,
            (_, true, _, _) => WindowEdge.South,
            (_, _, true, _) => WindowEdge.West,
            (_, _, _, true) => WindowEdge.East,
            _ => null,
        };
    }

    // Troca entre português e inglês. Os textos da tela são lidos quando a janela é criada,
    // então abrimos uma janela nova no idioma novo, no mesmo lugar, e fechamos esta.
    private void Language_Click(object? sender, RoutedEventArgs e)
    {
        var next = Lang.Current == "pt-BR" ? "en" : "pt-BR";
        UserSettings.Current.Language = next;
        UserSettings.Current.Save();
        Lang.Load(next);

        var window = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = Position,
            Width = Width,
            Height = Height,
        };
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = window;
        window.Show();
        Close();
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}

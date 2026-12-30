<p align="center"><img src="Assets/logo.png" width="128" alt="Logo do Perialls"></p>

# Perialls

**Português** · [English](README.en.md)

App leve para Windows e Linux que mostra seus periféricos num lugar só: o que está conectado, a bateria,
a cor do RGB e o DPI do mouse.

Não substitui os apps das marcas (G Hub, Synapse etc.). É só uma tela simples para o dia a dia.

- **Leve:** uma tela só. Não abre com o sistema e não deixa nada rodando em segundo plano.
- **Genérico:** reconhece os aparelhos de qualquer pessoa, usando o que o próprio sistema informa.
  Aparelhos desconhecidos aparecem também, só com nome e status.

## O que ele faz

| Recurso | Funciona com |
|---|---|
| Lista de aparelhos e status | Qualquer aparelho USB, HID, Bluetooth ou de áudio |
| Bateria | Aparelhos Bluetooth que informam bateria, controles (XInput no Windows; os que o kernel conhece no Linux) e Logitech (HID++) |
| Cor RGB | Tudo que o [OpenRGB](https://openrgb.org) reconhece (placa-mãe, fans, fitas, periféricos) |
| DPI | Mouses Logitech com HID++ (fica gravado no mouse quando ele tem perfis na memória) e mouses ATK, VXE e MAD R (chip Compx, fica gravado no mouse) |
| Hz | Mouses ATK, VXE e MAD R (chip Compx) e teclado Akko/MonsGeek FUN60 PRO |
| Efeito, cor, brilho, velocidade e Hz | Teclado Akko/MonsGeek FUN60 PRO |
| Funções extras por driver | Aparelhos com driver em [`drivers/`](drivers), baixado pelo próprio app |
| Sincronizar RGB | A mesma cor em todos os aparelhos com RGB, com um clique |
| Perfis | Cor, DPI, Hz e iluminação de todos os aparelhos, aplicados com um clique |
| Equalizador de som | Qualquer saída de áudio (Windows: Equalizer APO, baixado pelo app; Linux: PipeWire, sem instalar nada) |

## Como usar

1. **[Baixar a última versão](https://github.com/arthurgdelima-dev/perialls/releases/latest)** e abrir.
   Não precisa instalar nada, nem o OpenRGB: ele já vem junto, na pasta `openrgb`.
   - **Windows:** `Perialls-win-x64.zip`. Extraia **tudo** (botão direito → *Extrair tudo*) e abra o
     `Perialls.exe`. Ele precisa da pasta `openrgb` ao lado.
   - **Linux:** `Perialls-linux-x64.tar.gz`. Extraia e abra:
     ```
     tar -xzf Perialls-linux-x64.tar.gz
     cd Perialls-linux-x64
     chmod +x Perialls   # o .tar.gz já guarda a permissão; só precisa se ela se perder
     ./Perialls
     ```
   - `SHA256SUMS.txt` traz o hash de cada arquivo, se você quiser conferir o download.

   > **"O Windows protegeu o computador"?** Esse aviso aparece porque o `.exe` não tem assinatura
   > digital (o certificado é pago). Clique em **Mais informações → Executar assim mesmo**. O código
   > está todo aqui no repositório, se você quiser conferir ou compilar você mesmo.

2. **Linux, para Logitech e Akko/MonsGeek:** o Linux só deixa o root falar direto com esses aparelhos.
   Instale a regra do udev uma vez (ela libera só para quem está usando o PC):
   ```
   sudo curl -L -o /etc/udev/rules.d/70-perialls.rules https://raw.githubusercontent.com/arthurgdelima-dev/perialls/main/linux/70-perialls.rules
   sudo udevadm control --reload && sudo udevadm trigger
   ```
   (Ou, com o repositório baixado: `sudo cp linux/70-perialls.rules /etc/udev/rules.d/`.)
   Depois tire e ligue o aparelho de novo. Sem a regra, eles aparecem na lista, mas sem bateria, DPI e
   iluminação (o rodapé do app avisa).
3. **RGB:** funciona sozinho, com o [OpenRGB](https://openrgb.org) que vem junto. Ele só é ligado
   quando você escolhe uma cor ou usa *Sincronizar RGB* (o rodapé mostra "Ligando o RGB..." por alguns
   segundos, enquanto ele procura os aparelhos). Ele roda escondido, só como servidor, sem aplicar
   nenhum perfil, fica aberto enquanto o Perialls estiver aberto e fecha junto com ele. Se você já tiver
   um OpenRGB aberto com o *SDK Server* ligado, o Perialls usa o seu.
   - **Linux:** o OpenRGB precisa de uma regra do udev para abrir os aparelhos USB. Se faltar, o rodapé
     mostra o comando exato. Memórias RAM e algumas placas-mãe usam i2c; para elas, ligue também o
     módulo: `echo i2c-dev | sudo tee /etc/modules-load.d/i2c-dev.conf && sudo modprobe i2c-dev`.
   - **Windows:** memórias RAM e algumas placas-mãe mais antigas (as que usam SMBus) ainda não
     funcionam, porque o OpenRGB precisaria rodar como administrador. Aparelhos USB, como a maioria
     das placas-mãe atuais (ex.: MSI Mystic Light), fans, fitas e periféricos, funcionam normalmente.
4. Clique em **Atualizar** sempre que conectar ou desconectar um aparelho. O app não fica
   verificando sozinho.

**O app não muda nada sozinho.** Ao abrir, ele só lê os aparelhos. Cor, DPI, Hz e o resto só são
enviados quando você muda algo na tela. A última escolha de cada aparelho fica em
`%AppData%\Perialls\settings.json` (no Linux, `~/.config/Perialls/settings.json`), só para mostrar na tela
o que você escolheu quando o aparelho não informa o próprio estado. Ela não é reaplicada ao abrir.
Quando o aparelho tem memória própria e o OpenRGB ou o driver sabem gravar nela, a configuração também
fica gravada no aparelho.

Dê **dois cliques no nome** de um aparelho para renomear (Enter salva, Esc cancela, deixar vazio volta
ao nome original). Os nomes ficam em `%AppData%\Perialls\nomes.txt` (no Linux, `~/.config/Perialls/nomes.txt`).

O botão da **gota** na barra lateral **sincroniza o RGB**: a cor escolhida vai para todos os aparelhos
com RGB de uma vez. Se algum falhar, o rodapé diz qual, e os outros recebem a cor normalmente.

O **idioma** (português ou inglês) fica no pé da barra lateral (`PT`/`EN`). Na primeira vez o app usa o
idioma do sistema.

Passe o mouse num cartão para **ocultar** um aparelho que você não quer ver. O botão do olho na barra
lateral mostra os ocultos de novo. A lista de ocultos fica em `%AppData%\Perialls\ocultos.txt` (no Linux, `~/.config/Perialls/ocultos.txt`).

### Equalizador de som

Os cartões de saída de áudio (fone, caixas) têm o **equalizador**: modos prontos (Música, Jogo, Filme,
Voz e Mais graves), uma **intensidade** de 0 a 100% e, em *Ajustar*, 10 faixas para mexer à mão (vira
"Personalizado"). Ele vale para o som do sistema todo e continua funcionando com o Perialls fechado.
O Perialls não processa som: ele só escreve a configuração de um motor gratuito.

- **Windows:** usa o [Equalizer APO](https://sourceforge.net/projects/equalizerapo/). Se ele não estiver
  instalado, o botão *Ativar equalizador* baixa o instalador oficial (o hash é conferido) e abre. Ele pede
  administrador uma vez: desmarque *Verificar atualizações automaticamente* (senão ele cria uma
  tarefa que abre junto com o Windows), marque a sua saída de áudio e reinicie o computador. O Perialls
  escreve só o `perialls.txt` na pasta do Equalizer APO e põe `Include: perialls.txt` no `config.txt`,
  sem apagar o que você já tinha.
- **Linux:** usa o PipeWire. Na primeira vez, o arquivo
  `~/.config/pipewire/pipewire.conf.d/perialls-equalizador.conf` cria a saída **Perialls (equalizador)**,
  o PipeWire reinicia (o som some por um instante) e ela vira a saída padrão. Depois, as mudanças são
  na hora. Para tirar, apague esse arquivo e reinicie o PipeWire.

Os modos ficam em [`Assets/Audio/modos.json`](Assets/Audio/modos.json) (ganho em dB por faixa). Quer
sugerir um modo novo? Mande um Pull Request.

### Perfis

O botão de **camadas** na barra lateral abre os perfis: um conjunto de configurações de vários aparelhos
(ex.: "Jogo", "Trabalho", "Noite") que você aplica com um clique.

- **Salvar como perfil:** digite um nome e clique (ou aperte Enter). O app guarda o que cada aparelho está
  usando agora, só o que ele suporta: cor (ou a cor do *Sincronizar RGB*, se todos estiverem iguais), DPI,
  Hz e a iluminação do teclado Akko ou os controles do driver JSON.
- **Clicar num perfil aplica tudo.** O rodapé mostra o que foi aplicado, o que falhou e quais aparelhos não
  estavam conectados (esses são pulados). O último perfil aplicado fica destacado.
- Ao lado de cada perfil: renomear, atualizar com as configurações de agora, exportar e excluir (pede
  confirmação). A bolinha troca a cor do perfil.
- **Exportar/Importar:** o perfil vira um arquivo `.json` para trocar com amigos ou levar para outro PC
  (sem os números de série). Ao importar, o arquivo é conferido antes e os aparelhos que você não tem
  conectados ficam de fora.

Um perfil **nunca é aplicado ao abrir o app**, só quando você clica. Ele usa os mesmos caminhos do clique
manual: também grava na memória do aparelho quando ele tem (mouses Compx, perfis onboard da Logitech,
comando *save* do driver JSON) e só liga o OpenRGB embutido se alguma cor precisar dele. Os aparelhos
são identificados pelo VID/PID e, quando o aparelho informa, pelo número de série. Os perfis ficam em
`%AppData%\Perialls\profiles.json` (no Linux, `~/.config/Perialls/profiles.json`).

### Atualizações

O Perialls se atualiza com um clique, sem precisar ir ao GitHub.

> **Tem uma versão anterior a esta?** O botão de atualizar só existe a partir desta versão. Se a sua
> é mais antiga, [baixe a última versão](https://github.com/arthurgdelima-dev/perialls/releases/latest)
> manualmente **uma última vez** e extraia por cima da pasta antiga. Depois disso, as próximas vêm pelo botão.

- **Ao abrir**, o app faz **uma** consulta à última Release do GitHub, em segundo plano. Nada fica rodando
  depois. Versões de teste (*pre-release*) são ignoradas, e as versões são comparadas como números
  (`v0.10.0` é mais nova que `v0.9.0`). Sem internet, ou se o GitHub não responder, nada aparece.
- Se houver versão nova, aparece um **botão discreto com uma seta para baixo** no pé da barra lateral.
  Passe o mouse para ver a versão; clique para ler as notas.
- **Nada é baixado sem você clicar em *Atualizar agora*.** Aí o app:
  1. baixa o pacote do seu sistema (`Perialls-win-x64.zip` ou `Perialls-linux-x64.tar.gz`), mostrando o progresso;
  2. confere o hash com o `SHA256SUMS.txt` da mesma Release. Se não bater, cancela sem mudar nada;
  3. fecha o OpenRGB embutido, renomeia o executável atual para `.old` e põe o novo no lugar. A pasta
     `openrgb` só é trocada se vier diferente;
  4. abre a versão nova e fecha a antiga. A nova apaga os `.old`.
- **Se algo der errado**, ele volta sozinho para a versão anterior e avisa no rodapé. Isso vale para erros
  na troca e também se a versão nova não abrir: a antiga espera até 60 segundos, e se a nova não der sinal,
  restaura os `.old` e continua aberta. Se a versão antiga tiver sido fechada nesse meio-tempo, abra o
  `Perialls.exe.old` (no Linux, `Perialls.old`): ele se põe de volta no lugar.
- **Seus dados não são tocados:** configurações, perfis, nomes, drivers baixados e fotos ficam fora da
  pasta do app (em `%AppData%` e `%LocalAppData%`; no Linux, `~/.config` e `~/.local/share`).
- Se a pasta do app não tiver **permissão de escrita** (ex.: dentro de *Arquivos de Programas*), o app avisa
  e abre a página da Release para você baixar à mão.

### Drivers

No canto de cada cartão aparece um ícone pequeno:

| Ícone | Quer dizer |
|---|---|
| ⬇ | Existe um driver para o aparelho. Clique para baixar: as funções aparecem na hora. Se ninguém testou o driver no aparelho ainda, o cartão avisa antes de baixar. |
| ⟳ | Há uma versão nova do driver. |
| ✓ | Driver instalado. |
| ➕ | Ainda não há suporte. Clique para o app procurar na hora: baixa os drivers novos, confere se o aparelho segue o padrão de iluminação HID LampArray (a Iluminação Dinâmica do Windows, que dá cor em qualquer marca) e se o OpenRGB suporta. Se nada servir, um segundo clique abre o pedido no GitHub, já preenchido com os dados do aparelho. |

Os drivers são só arquivos JSON que descrevem os comandos. O app nunca baixa programas, confere o hash
de cada driver com o índice e bloqueia comandos perigosos (firmware, reset). Ficam em
`%LocalAppData%\Perialls\drivers` (no Linux, `~/.local/share/Perialls/drivers`).

Quer fazer o driver de um aparelho? Veja [como adicionar um aparelho](docs/como-adicionar-um-aparelho.md).

### Teclado Akko/MonsGeek FUN60 PRO
- Feche o software oficial (MonsGeek Driver e o `iot_driver` que roda em segundo plano) e o driver
  web antes de usar, para os dois não disputarem o teclado.
- No Linux, precisa da regra do udev (passo 2 acima).
- O app confere o modelo pelo ID que o próprio teclado informa. Se não for um modelo conhecido, os
  controles não aparecem.
- **Hz:** o software oficial só libera essa opção em firmwares mais novos. O Perialls libera em
  qualquer firmware, então use por sua conta. Se o teclado parar de responder, tire o cabo e ligue
  de novo.
- Como o protocolo funciona: [docs/protocolo-monsgeek.md](docs/protocolo-monsgeek.md).

### Placa-mãe
- O cartão da placa-mãe usa o nome da placa (ex.: ASUS TUF GAMING A520M-PLUS).
- Placas com controladora RGB **USB** (ASUS Aura USB, MSI Mystic Light, Gigabyte RGB Fusion 2,
  ASRock Polychrome USB) funcionam pelo OpenRGB sem nada a mais. A TUF GAMING A520M-PLUS usa a
  Aura USB `0B05:19AF`.
- Placas com RGB pelo **SMBus** (sem aparelho USB) precisam, no Windows, do driver
  [PawnIO](https://pawnio.eu) e do Perialls aberto como administrador; no Linux, do módulo `i2c-dev`.
  Nesse caso o cartão da placa mostra um aviso com o que falta.

### Quando algo não funciona
- Se uma cor não for aplicada, o rodapé diz o motivo. O app lê o teclado Akko e o OpenRGB de novo
  depois de enviar, para conferir que a cor pegou.
- O botão **Copiar diagnóstico** (barra lateral, acima do idioma) copia o sistema, a versão, os
  aparelhos com VID/PID e o caminho usado, a placa-mãe, o estado do OpenRGB e os últimos erros.
  Cole numa issue ou mensagem.

## Compilar

Precisa do [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```
dotnet run --project Perialls.csproj
```

Testes automáticos (perfis: validação, foto das configurações, qual aparelho recebe o quê, exportar e
importar). Não abrem o app e não enviam nada para os aparelhos:

```
dotnet test tests/Perialls.Tests
```

Para gerar o executável único (cerca de 45 MB, porque o .NET vai junto). Dá para gerar os dois
de qualquer um dos sistemas:

```
dotnet publish Perialls.csproj -p:PublishProfile=win-x64     # sai em publish\Perialls.exe
dotnet publish Perialls.csproj -p:PublishProfile=linux-x64   # sai em publish/linux/Perialls
```

## Publicar uma versão

As Releases são feitas sozinhas pelo GitHub Actions ([.github/workflows/release.yml](.github/workflows/release.yml)).
Basta criar uma tag que comece com `v` e enviar:

```
git tag v0.2.0
git push --tags
```

Em alguns minutos aparece a Release com o `.zip` do Windows e o `.tar.gz` do Linux (os dois já com o
OpenRGB, numa versão fixa e com o hash conferido), o código-fonte do OpenRGB, os hashes e as notas
geradas a partir dos commits. Para acompanhar, veja a aba *Actions* do repositório.

**Para o botão de atualizar aparecer** nos apps de quem já usa o Perialls, a Release precisa:

- ter uma tag `vX.Y.Z` **maior** que a versão instalada (o número da tag vira a versão do app no CI);
- **não** estar marcada como *pre-release* (marque assim para testar sem oferecer a todo mundo);
- trazer os arquivos com estes nomes: `Perialls-win-x64.zip`, `Perialls-linux-x64.tar.gz` e
  `SHA256SUMS.txt`. O workflow já gera tudo isso; não renomeie nem substitua os arquivos à mão depois.

As notas da Release aparecem no painel do botão.

## Fotos dos aparelhos

As fotos são **oficiais e do modelo certo**: a lista [`drivers/fotos.json`](drivers/fotos.json) liga o
código USB de cada aparelho à foto do site da marca. O app baixa essa lista junto com o índice de
drivers, baixa a foto uma vez e guarda só no seu PC, em `%LocalAppData%\Perialls\fotos` (no Linux,
`~/.local/share/Perialls/fotos`). **Aparelho fora da lista fica com o ícone do tipo**: o app não procura
foto pelo nome, então nunca mostra a foto de outro aparelho.

A lista é montada lendo o código dos sites oficiais, sem executar nada (veja
[`tools/fotos/LEIA.md`](tools/fotos/LEIA.md)). Hoje ela tem 365 aparelhos, lidos do ATK V HUB
(ATK, VXE, MAD R...).

**Segundo caso (opcional): serper.dev.** Com uma chave grátis do [serper.dev](https://serper.dev) no
`settings.json` (`"serperKey": "sua-chave"`), aparelhos fora da lista ganham uma foto buscada no
Google Imagens: o nome do aparelho (marca e modelo) é enviado ao serper, e só entra imagem com fundo
transparente, de pelo menos 300 px e formato de produto. Pode errar o modelo, por isso a lista oficial
vem sempre antes. Uma busca sem resultado só é repetida depois de 7 dias. Sem chave, fica o ícone.

O código USB (VID/PID) aparece no Gerenciador de Dispositivos: *Propriedades* → *Detalhes* →
*IDs de hardware*. No Linux, no comando `lsusb` (ex.: `ID 046d:4093` vira `VID_046D&PID_4093`).

## OpenRGB incluído

A pasta `openrgb` traz o [OpenRGB](https://openrgb.org) 1.1 sem alterações. Ele é um programa separado,
licenciado pela **GNU GPL versão 2**; o Perialls só conversa com ele pela rede local, e o código dos dois
não é misturado. A licença dele está em `openrgb/LICENSE`, e o código-fonte da versão exata vai anexado
em cada Release (`OpenRGB-1.1-source.tar.gz`). Mais detalhes, e a oferta do código-fonte das bibliotecas
que ele usa, em [openrgb/SOURCE.md](openrgb/SOURCE.md).

## Bibliotecas

- [Avalonia](https://avaloniaui.net): a tela, a mesma no Windows e no Linux.
- [HidSharp](https://www.zer7.com/software/hidsharp): conversa com aparelhos HID (Logitech e Akko).
- [OpenRGB.NET](https://github.com/diogotr7/OpenRGB.NET): cliente do SDK do OpenRGB pela rede.
  O OpenRGB em si é um programa separado (GPL), que vem junto na pasta `openrgb` (veja acima).
- System.Management: lista os aparelhos pelo Windows (WMI). No Linux a lista vem de `/sys` e o
  Bluetooth do BlueZ (pelo `busctl`, que vem com o systemd).

## Licença

[MIT](LICENSE): pode usar, copiar e modificar à vontade, desde que mantenha o aviso de copyright.

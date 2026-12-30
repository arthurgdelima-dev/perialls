# Drivers a partir do site oficial da marca

Muitas marcas configuram os periféricos por um site com WebHID. O código desses sites é JavaScript que
qualquer navegador baixa, e ali estão os comandos que o site manda para o aparelho. Lendo esse código
dá para escrever um driver JSON **sem o aparelho e sem gravar nada**. O código da marca não é executado:
ele é lido, e os comandos são reescritos por nós.

## Como funciona

1. Baixar o site (o `index.js` e os arquivos que ele importa).
2. Achar a lista de aparelhos (VID, PID, nome do modelo) e qual "família" de código cada modelo usa.
3. Ler a função que monta o comando (ex.: `setLightSetting`) e anotar o que vai em cada byte.
4. Escrever uma gravação (o mesmo formato do assistente, veja `tools/CriarDriver/DriverCreator.cs`).
5. `dotnet run --project tools/CriarDriver -- gravacao.json` gera o driver, que passa pelas mesmas
   regras de qualquer driver (comandos proibidos, tamanho, checksum).

## Primeiro resultado: site da MonsGeek (dezembro de 2026)

O site `https://app.monsgeek.com` atende **386 modelos de cerca de 50 marcas** (MonsGeek, Akko,
Attack Shark, Epomaker, Hator, VKMS, VGN, Ajazz, Cherry...), quase todos com chip RY ("rongyuan").
São 5 famílias de código. A família do FUN60 PRO (`103d9245.js` em 07/12/2026) é usada por 292 modelos.

Nessa família, o comando de iluminação é o mesmo que já documentamos em
[protocolo-monsgeek.md](protocolo-monsgeek.md): `07 efeito (4 − velocidade) brilho (opção<<4 | modo) R G B`,
com checksum no byte 8. O driver gerado monta exatamente o pacote capturado do FUN60 PRO
(teste `RyDriverTests`).

O [`drivers/ry5088-teclados.json`](../drivers/ry5088-teclados.json) cobre os 12 códigos USB em que
**todos** os modelos usam essa família: cor, brilho, velocidade e efeito, com gravação no teclado
(o próprio teclado guarda a iluminação). Ficaram de fora os códigos que o site divide entre famílias
diferentes, porque ali o VID/PID sozinho não diz qual comando o teclado entende.

### Cuidados

- **Experimental:** só o FUN60 PRO foi testado de verdade. O modo `8` (cor única) vem desse teste: o
  código do site chama o 8 de "dazzle", mas no teclado ele é a cor única.
- A interface (`0xFFFF`/`0x02`, feature report de 64 bytes) foi confirmada no site para os VKMS; nos
  outros códigos ela é a mesma da família, mas não aparece na lista do site.
- O site troca o branco puro por `FAFFFA`. O driver manda `FFFFFF`.
- Os comandos perigosos da família (reset, apagar a flash, calibração, teclas, macro e `0x50`, que
  regrava o ID do modelo) ficam bloqueados no código para todos os VIDs dessa família.

## Mouses do mesmo site (CH585)

59 mouses do site usam a família `CommonMSCH585` (`fb2b8d07.js` em 07/12/2026), sem nenhuma subclasse
mudando os comandos. Lido de `setDPI` e `setReportRate`:

- **DPI** (`0x10`): 64 bytes. `[1]` perfil, `[2]` nível atual, `[3]` quantos níveis; nível *i*: x em
  `[8+2i]`, y em `[24+2i]` (16 bits, byte baixo primeiro, valor em DPI), cor do LED em `[40+3i]`.
  Checksum Bit7 no byte 7, no meio do comando (o formato agora aceita isso num `00`).
- **Hz** (`0x08`): `[1]` = código (`1`=1000, `2`=500, `4`=250, `8`=125, `0x84`=2000, `0x82`=4000, `0x81`=8000).

O mouse grava os dois na memória dele. Como o comando manda a tabela inteira, escolher uma DPI no
Perialls **troca os níveis do botão de DPI** pelos do driver (e as cores de cada nível).

| Driver | Códigos USB | DPI | Hz |
|---|---|---|---|
| `ry-mouses-8k.json` | 8 (todos os modelos 8K) | 400 a 6400 | até 8000 |
| `ry-mouses.json` | `3151:503A`, `374A:A310` | 400 a 6400 | até 1000 |
| `ry-mouses-basico.json` | `3151:5043` (30 modelos, um deles vai só até 1600 DPI) | 400 a 1600 | até 1000 |

## Códigos USB divididos entre modelos

Alguns códigos (`3151:5029`, `3151:5030`...) servem para teclados de famílias diferentes. O driver
agora pode ter `"identify"` (o comando que pergunta o modelo e onde ler o ID na resposta) e
`"modelIds"` em cada aparelho. O app pergunta uma vez (o `0x8F` é uma leitura) e só usa o driver se
o ID estiver na lista. Assim o teclado RY5088 passou de 12 para 17 códigos USB (+91 modelos).

Esses 5 códigos ficam num arquivo separado,
[`drivers/ry5088-teclados-modelo.json`](../drivers/ry5088-teclados-modelo.json), e em `"newerDrivers"` no
índice. A v1.4.0 ignora `"modelIds"` e ofereceria o driver a qualquer modelo; ela só lê `"drivers"`,
então não o vê.

## Travas

Os aparelhos destes drivers estão em `AllowedCommands` (`JsonDrivers/DriverFile.cs`): só os comandos
que lemos podem ir para eles (`0x07`/`0x8F` nos teclados, `0x10`/`0x08` nos mouses). É preciso, porque
na mesma marca o `0x10` é o DPI no mouse e o FN no teclado.

## ATK Hub (`hub.atk.pro`)

- **Compx** (ATK, VXE, MAD R): o app já tem 86 dos 87 mouses do site, pelo driver embutido.
- **Evision** (55 mouses), **Bitmouse** (24), Holtek e Hechi: esses mandam a configuração inteira de
  uma vez (lê tudo, muda um campo, grava tudo). Um driver JSON não faz isso sem apagar o resto da
  configuração do mouse, então precisam de código no app (como o Compx) e de um teste no aparelho.

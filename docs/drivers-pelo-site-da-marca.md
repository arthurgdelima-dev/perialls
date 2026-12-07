# Drivers a partir do site oficial da marca

Muitas marcas configuram os periféricos por um site com WebHID. O código desses sites é JavaScript que
qualquer navegador baixa, e ali estão os comandos que o site manda para o aparelho. Lendo esse código
dá para escrever um driver JSON **sem o aparelho e sem gravar nada**. O código da marca não é executado:
ele é lido, e os comandos são reescritos por nós.

## Como funciona

1. Baixar o site (o `index.js` e os arquivos que ele importa).
2. Achar a lista de aparelhos (VID, PID, nome do modelo) e qual "família" de código cada modelo usa.
3. Ler a função que monta o comando (ex.: `setLightSetting`) e anotar o que vai em cada byte.
4. Escrever uma gravação (o mesmo formato do assistente, veja `JsonDrivers/DriverCreator.cs`).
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

# Fotos oficiais dos aparelhos

O app só mostra a foto que está em [`drivers/fotos.json`](../../drivers/fotos.json): código USB → nome
do modelo → endereço da foto no site da marca. Nada de busca por nome.

## Como a lista é montada

Os sites de configuração das marcas (WebHID) trazem a lista de aparelhos com VID, PID e as fotos de
cada cor. O código deles é **lido, não executado**: o `atk-hub-lista.js` usa o
[acorn](https://github.com/acornjs/acorn) só para ler a árvore de sintaxe e resolver os valores escritos
como texto fixo (objetos, listas, variáveis e importações entre arquivos).

```
cd tools/fotos && npm install && cd ../..
# 1) Baixe os .js do site para uma pasta (o index-*.js do https://hub.atk.pro e os que ele importa).
# 2) Liste os aparelhos:
node tools/fotos/atk-hub-lista.js pasta-do-site useDevice-XXXX.js > atk.json
# 3) Monte a lista (confere cada endereço):
python3 tools/fotos/para-indice.py "hub.atk.pro 3.2.35 (07/12/2026)" atk.json > drivers/fotos.json
```

O `para-indice.py` deixa de fora, para nunca mostrar foto errada:

- códigos USB que o site liga a mais de um modelo;
- receptores sem fio (o mesmo receptor serve vários mouses);
- endereços que não respondem com uma imagem.

## Sites lidos

| Site | Aparelhos com foto | Observação |
|---|---|---|
| hub.atk.pro (3.2.35, 07/12/2026) | 365 | ATK, VXE, MAD R... |
| app.monsgeek.com | 0 | O site não tem foto dos aparelhos (só a lista de modelos). |

Parte dos endereços do ATK Hub tem a versão do site no caminho. Se a ATK trocar a versão e apagar a
antiga, essas fotos param de baixar (quem já baixou continua com a foto no cache) e é só rodar os
passos de novo com a versão nova.

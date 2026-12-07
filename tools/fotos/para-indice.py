# Monta drivers/fotos.json a partir das listas lidas dos sites das marcas (ex.: atk-hub-lista.js).
# Uso: python3 tools/fotos/para-indice.py "hub.atk.pro 3.2.35" atk.json > drivers/fotos.json
#
# Regras, para a foto nunca ser de outro aparelho:
#   - só entra o código USB que o site liga a UM modelo (códigos divididos entre modelos ficam de fora);
#   - receptores sem fio ficam de fora (o mesmo receptor serve vários mouses);
#   - a foto é a primeira cor que o site mostra, e o endereço precisa responder com uma imagem.
import json, sys, urllib.request
from collections import defaultdict

source, files = sys.argv[1], sys.argv[2:]
groups = defaultdict(list)
for f in files:
    for d in json.load(open(f, encoding='utf-8')):
        if d['skins'] and not d['receiver'] and d['name'] and d['name'] not in ('Mouse', 'Keyboard'):
            groups[f"VID_{d['vid']:04X}&PID_{d['pid']:04X}"].append(d)

checked = {}
def works(url):
    if url not in checked:
        try:
            req = urllib.request.Request(url, method='HEAD', headers={'User-Agent': 'Perialls'})
            with urllib.request.urlopen(req, timeout=15) as r:
                checked[url] = r.status == 200 and r.headers.get('Content-Type', '').startswith('image/')
        except Exception:
            checked[url] = False
    return checked[url]

devices, skipped = {}, []
for key in sorted(groups):
    items = groups[key]
    if len({d['name'] for d in items}) != 1:
        skipped.append(key)
        continue
    url = next((s['image'] for s in items[0]['skins'] if s['image'].startswith('https://') and works(s['image'])), None)
    if url:
        devices[key] = {'name': items[0]['name'], 'url': url}
    else:
        skipped.append(key)

print(json.dumps({'source': source, 'devices': devices}, ensure_ascii=False, indent=1))
print(f'{len(devices)} aparelhos com foto; fora: {len(skipped)} {skipped}', file=sys.stderr)

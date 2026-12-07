# Uso: python3 tools/ry-site-para-gravacao.py <arquivo da família baixado do site> "<nome>" VID_xxxx&PID_xxxx ... > gravacao.json
# Depois: dotnet run --project tools/CriarDriver -- gravacao.json
# Monta a gravação a partir do que LEMOS no setLightSetting do site (família 103d9245.js), sem executar
# o código da marca: e[0]=0x07, e[1]=efeito, e[2]=MAXSPEED-velocidade, e[3]=brilho, e[4]=opção<<4|modo,
# e[5..7]=RGB, checksum Bit8 em e[8] = 0xFF - soma(e[0..7]). Branco puro vira FAFFFA.
import json, re, sys
fam = open(sys.argv[1], encoding='utf-8').read()
name, ids = sys.argv[2], sys.argv[3:]
num = lambda k: int(re.search(k + r'=(\d+)', fam).group(1))
cmd, maxspeed, dazzle = num('FEA_CMD_SET_LEDPARAM'), num('MAXSPEED'), num('DAZZLE')
lights = {v: int(k) for k, v in re.findall(r'(\d+):"(\w+)"', re.search(r'LightList=\{([^}]*)\}', fam).group(1))}

def packet(effect='LightAlwaysOn', speed=2, bright=4, option=0, rgb=(255, 255, 255)):
    if rgb == (255, 255, 255): rgb = (0xFA, 0xFF, 0xFA)
    e = [cmd, lights[effect], maxspeed - speed, bright, option << 4 | dazzle, *rgb]
    e.append(0xFF - (sum(e) & 0xFF))
    return {'feature': True, 'reportId': 0, 'bytes': ' '.join(f'{b:02x}' for b in e + [0] * (64 - len(e)))}

def sample(label, color=None, **kw):
    s = {'label': label, 'packets': [packet(**kw)]}
    if color: s['color'] = color
    return s

hexrgb = lambda h: tuple(int(h[i:i + 2], 16) for i in (1, 3, 5))
effects = {'Estático': 'LightAlwaysOn', 'Respiração': 'LightBreath', 'Ondulação': 'LightRipple',
           'Gotas de chuva': 'LightRaindrop', 'Cobra': 'LightSnake', 'Reação ao toque': 'LightPressAction'}
rec = {'name': name, 'devices': ids, 'usagePage': '0xFFFF', 'usage': '0x02', 'recordings': [
    {'key': 'color', 'samples': [sample(l, c, rgb=hexrgb(c)) for l, c in
        [('vermelho', '#FF0000'), ('verde', '#00FF00'), ('azul', '#0000FF'), ('roxo', '#8A00FF')]]},
    {'key': 'brightness', 'samples': [sample(str(b), bright=b) for b in range(5)]},
    {'key': 'speed', 'samples': [sample(str(v + 1), speed=v) for v in range(5)]},
    {'key': 'effect', 'samples': [sample(l, effect=t) for l, t in effects.items()]},
]}
print(json.dumps(rec, ensure_ascii=False, indent=1))

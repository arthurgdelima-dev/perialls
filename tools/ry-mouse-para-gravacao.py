# Mouses RY com chip CH585 (site app.monsgeek.com, arquivo da família "CommonMSCH585").
# Monta a gravação a partir do que LEMOS no setDPI e no setReportRate do site, sem executar o código da marca.
#
# Uso: python3 tools/ry-mouse-para-gravacao.py <arquivo da família> "<nome>" <DPIs separados por vírgula> <Hz máx.> VID_xxxx&PID_xxxx ...
#      dotnet run --project tools/CriarDriver -- gravacao.json
#
# setDPI(perfil, atual, lista): 64 bytes. [0]=Set_设置SENSORDPI参数, [1]=perfil, [2]=índice da DPI atual,
#   [3]=quantos níveis; nível i: x em [8+2i] (LE), y em [24+2i] (LE), cor em [40+3i]. Checksum Bit7 no byte 7.
# setReportRate(hz): [0]=Set_设置回报率, [1]=código (_encodedReportRate). Checksum Bit7 no byte 7.
import json, re, sys

fam = open(sys.argv[1], encoding='utf-8').read()
name, dpis, max_hz, ids = sys.argv[2], [int(x) for x in sys.argv[3].split(',')], int(sys.argv[4]), sys.argv[5:]
dpi_cmd = int(re.search(r'Set_设置SENSORDPI参数=(\d+)', fam).group(1))
rate_cmd = int(re.search(r'Set_设置回报率=(\d+)', fam).group(1))
enc = re.search(r'_encodedReportRate=t=>\{switch\(t\)\{(.*?)\}\}', fam).group(1)
rates = {int(float(hz)): int(code) for hz, code in re.findall(r'case ([0-9e.]+):return (\d+)', enc)}

# Cor de cada nível de DPI (o LED do mouse muda de cor ao trocar de nível).
colors = [(255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0), (0, 255, 255), (255, 0, 255), (255, 255, 255), (255, 128, 0)]

def checksum7(e):
    e[7] = 0xFF - (sum(e[:7]) & 0xFF)
    return e

def packet(e):
    return {'feature': True, 'reportId': 0, 'bytes': ' '.join(f'{b:02x}' for b in e)}

def dpi_packet(index):
    e = [0] * 64
    e[0], e[1], e[2], e[3] = dpi_cmd, 0, index, len(dpis)
    for i, d in enumerate(dpis):
        e[8 + 2 * i], e[9 + 2 * i] = d & 255, d >> 8
        e[24 + 2 * i], e[25 + 2 * i] = d & 255, d >> 8
        e[40 + 3 * i:43 + 3 * i] = colors[i]
    return packet(checksum7(e))

def rate_packet(hz):
    e = [0] * 64
    e[0], e[1] = rate_cmd, rates[hz]
    return packet(checksum7(e))

recordings = [
    {'key': 'dpi', 'samples': [{'label': f'{d} DPI', 'packets': [dpi_packet(i)]} for i, d in enumerate(dpis)]},
    {'key': 'pollingRate', 'samples': [{'label': f'{hz} Hz', 'packets': [rate_packet(hz)]}
                                        for hz in sorted(rates) if hz <= max_hz]},
]
print(json.dumps({'name': name, 'devices': ids, 'usagePage': '0xFFFF', 'usage': '0x02', 'recordings': recordings},
                 ensure_ascii=False, indent=1))

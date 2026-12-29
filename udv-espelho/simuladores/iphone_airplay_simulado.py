"""Faz o papel do iPhone no Espelhamento de Tela (AirPlay), para testar o receptor sem aparelho.

Uso: python iphone_airplay_simulado.py <porta> [segundos] [opção ...]
Opções: girar (muda o tamanho do vídeo no meio), pausar (tela bloqueada por 2 s), cair (corta sem avisar e volta),
        grande (1920x1080), estragar (um quadro com lixo), estranho (pedidos inválidos antes de começar)
Precisa de cryptography, e do ffmpeg no PATH para criar o vídeo.
"""
import hashlib, json, os, pathlib, plistlib, socket, struct, subprocess, sys, threading, time
from cryptography.hazmat.primitives import serialization as s
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey, Ed25519PublicKey
from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey, X25519PublicKey
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes

PORTA, SEG = int(sys.argv[1]), float(sys.argv[2]) if len(sys.argv) > 2 else 5
OPC = set(sys.argv[3:])
CRU = (s.Encoding.Raw, s.PublicFormat.Raw)
VETOR = json.loads((pathlib.Path(__file__).parent / 'airplay_vetores.json').read_text())['playfair'][1]
DESVIO = 123456.0  # o relógio do iPhone conta desde que ele ligou
relogio = lambda: time.perf_counter() - DESVIO + 200000
ntp = lambda t: int(t * 2**32)


def video(l, a, seg):
    r = subprocess.run(['ffmpeg', '-v', 'error', '-f', 'lavfi', '-i', f'testsrc2=s={l}x{a}:r=60:d={seg}', '-pix_fmt', 'yuv420p', '-c:v', 'libx264',
                        '-preset', 'veryfast', '-tune', 'zerolatency', '-bf', '0', '-x264-params', 'keyint=600:slices=1:sliced-threads=0:aud=0:sei=0', '-f', 'h264', '-'],
                       capture_output=True, check=True).stdout
    nals = [n.rstrip(b'\0') if i else n for i, n in enumerate(r.replace(b'\0\0\0\1', b'\0\0\1').split(b'\0\0\1')) if n]
    sps = next(n for n in nals if n[0] & 31 == 7); pps = next(n for n in nals if n[0] & 31 == 8)
    return sps, pps, [n for n in nals if n[0] & 31 in (1, 5)], (l, a)


class Rtsp:
    def __init__(self):
        self.c, self.n = socket.create_connection(('127.0.0.1', PORTA)), 0
        self.c.settimeout(5)
        self.trava = threading.Lock()

    def pedir(self, metodo, url, corpo=b'', tipo='application/octet-stream', espera=200, campos=''):
        with self.trava:
            if isinstance(corpo, dict): corpo, tipo = plistlib.dumps(corpo, fmt=plistlib.FMT_BINARY), 'application/x-apple-binary-plist'
            cab = f'{metodo} {url} RTSP/1.0\r\nCSeq: {self.n}\r\nUser-Agent: AirPlay/900.1\r\n{campos}'
            if corpo: cab += f'Content-Type: {tipo}\r\nContent-Length: {len(corpo)}\r\n'
            self.c.sendall(cab.encode() + b'\r\n' + corpo)
            d = b''
            while b'\r\n\r\n' not in d:
                p = self.c.recv(4096)
                if not p: raise ConnectionError('fechou')
                d += p
            cab, d = d.split(b'\r\n\r\n', 1)
            linhas = cab.decode().split('\r\n'); h = dict(x.split(': ', 1) for x in linhas[1:])
            while len(d) < int(h['Content-Length']): d += self.c.recv(65536)
            assert int(linhas[0].split()[1]) == espera, (metodo, url, linhas[0])
            assert h['CSeq'] == str(self.n), h
            self.n += 1
            return plistlib.loads(d) if d[:6] == b'bplist' else d


def responder_hora(u):
    while True:
        try: d, de = u.recvfrom(128)
        except OSError: return
        t2 = ntp(relogio() + 2208988800)
        u.sendto(bytes([0x80, 0xd3, 0, 7, 0, 0, 0, 0]) + d[24:32] + struct.pack('>QQ', t2, ntp(relogio() + 2208988800)), de)


def sessao(videos, seg, id_fluxo, cortar=False):
    r = Rtsp()
    i = r.pedir('GET', '/info', {'qualifier': ['txtAirPlay']})
    assert b'deviceid=' in i['txtAirPlay'] and i['txtAirPlay'][0] == len('deviceid=') + 17, i
    i = r.pedir('GET', '/info')
    assert i['displays'][0]['width'] == 1920 and i['features'] == 0x5A7FFEE6 and len(i['pk']) == 32, i
    meu = Ed25519PrivateKey.generate(); minha = meu.public_key().public_bytes(*CRU)
    pub = r.pedir('POST', '/pair-setup', minha)
    assert pub == i['pk']
    x = X25519PrivateKey.generate(); xp = x.public_key().public_bytes(*CRU)
    d = r.pedir('POST', '/pair-verify', b'\1\0\0\0' + xp + minha)
    comum = x.exchange(X25519PublicKey.from_public_bytes(d[:32]))
    h = lambda t: hashlib.sha512(t + comum).digest()[:16]
    c = Cipher(algorithms.AES(h(b'Pair-Verify-AES-Key')), modes.CTR(h(b'Pair-Verify-AES-IV'))).encryptor()
    Ed25519PublicKey.from_public_bytes(pub).verify(c.update(d[32:]), d[:32] + xp)
    r.pedir('POST', '/pair-verify', b'\0\0\0\0' + c.update(meu.sign(xp + d[:32])))
    msg = bytes.fromhex(VETOR['mensagem'])
    a = r.pedir('POST', '/fp-setup', bytes.fromhex('46504c590301010000000004020002bb')); assert len(a) == 142 and a[13] == 2, a.hex()
    a = r.pedir('POST', '/fp-setup', msg); assert a[12:] == msg[144:] and len(a) == 32
    u = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); u.bind(('127.0.0.1', 0))
    threading.Thread(target=responder_hora, args=(u,), daemon=True).start()
    a = r.pedir('SETUP', 'rtsp://pc/1', {'ekey': bytes.fromhex(VETOR['ekey']), 'eiv': os.urandom(16), 'timingPort': u.getsockname()[1], 'timingProtocol': 'NTP', 'deviceID': 'AA:BB:CC:DD:EE:FF', 'name': 'Simulado', 'model': 'iPhone17,1'})
    assert a['timingPort'] > 0
    r.pedir('RECORD', 'rtsp://pc/1')
    assert r.pedir('GET_PARAMETER', 'rtsp://pc/1', b'volume\r\n', 'text/parameters').startswith(b'volume: ')
    a = r.pedir('SETUP', 'rtsp://pc/1', {'streams': [{'type': 96, 'ct': 8, 'controlPort': 5000}]}); assert a['streams'][0]['controlPort'] > 0
    a = r.pedir('SETUP', 'rtsp://pc/1', {'streams': [{'type': 110, 'streamConnectionID': id_fluxo}]})
    chave = hashlib.sha512(bytes.fromhex(VETOR['chave']) + comum).digest()[:16]
    h = lambda t: hashlib.sha512(f'{t}{id_fluxo}'.encode() + chave).digest()[:16]
    c = Cipher(algorithms.AES(h('AirPlayStreamKey')), modes.CTR(h('AirPlayStreamIV'))).encryptor()
    v = socket.create_connection(('127.0.0.1', a['streams'][0]['dataPort'])); v.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)

    def pacote(tipo, opcao, corpo, t):
        v.sendall(struct.pack('<IBBBBQ', len(corpo), *tipo, *opcao, ntp(t)).ljust(128, b'\0') + corpo)

    def config(sps, pps, opcao, t):
        pacote((1, 0), opcao, b'\1' + sps[1:4] + b'\xff\xe1' + struct.pack('>H', len(sps)) + sps + b'\1' + struct.pack('>H', len(pps)) + pps, t)

    total, inicio = 0, time.perf_counter()
    time.sleep(0.8)  # o iPhone também demora um pouco para mandar a primeira imagem
    for k, (sps, pps, quadros, _) in enumerate(videos):
        config(sps, pps, (0x16, 1), relogio())
        ini = time.perf_counter()
        for j, q in enumerate(quadros[:int(seg * 60)]):
            alvo = ini + j / 60
            while time.perf_counter() < alvo: time.sleep(0.001)
            corpo = struct.pack('>I', len(q)) + q
            if 'estragar' in OPC and total == 100: corpo = os.urandom(len(corpo))
            pacote((0, 0x10 if q[0] & 31 == 5 else 0), (0, 0), c.update(corpo), relogio()); total += 1
            if j % 120 == 0: r.pedir('POST', '/feedback'); pacote((5, 0), (0, 0), b'relatorio', 0)
        if 'pausar' in OPC and k == 0:
            config(sps, pps, (0x56, 1), relogio()); time.sleep(2)
    if cortar: v.close(); r.c.close(); return total
    time.sleep(0.3)
    r.pedir('TEARDOWN', 'rtsp://pc/1', {'streams': [{'type': 110}]}); r.pedir('TEARDOWN', 'rtsp://pc/1')
    return total


if 'estranho' in OPC:
    for lixo in (os.urandom(3000), b'GET / HTTP/1.1\r\n\r\n', b'SETUP x RTSP/1.0\r\nContent-Length: 99999999\r\n\r\n', b'POST /pair-verify RTSP/1.0\r\nContent-Length: 3\r\n\r\nabc',
                 b'SETUP x RTSP/1.0\r\nContent-Length: 20\r\n\r\nbplist00' + os.urandom(12), b'POST /fp-setup RTSP/1.0\r\nContent-Length: 16\r\n\r\n' + os.urandom(16)):
        c = socket.create_connection(('127.0.0.1', PORTA)); c.settimeout(0.5); c.sendall(lixo)
        try: print('lixo ->', c.recv(200).split(b'\r\n')[0])
        except (TimeoutError, OSError) as e: print('lixo -> sem resposta', type(e).__name__)
        c.close()
videos = [video(498, 1080, SEG)] + ([video(1920, 1080, SEG)] if OPC & {'girar', 'pausar'} else [])
if 'grande' in OPC: videos = [video(1920, 1080, SEG)]
if 'cair' in OPC:
    print('antes da queda:', sessao(videos, SEG, 11, True)); time.sleep(1.5)
try: print('quadros enviados:', sessao(videos, SEG, 2**63 + 12345))
except (ConnectionError, OSError) as e: print('PC fechou a ligação:', type(e).__name__)

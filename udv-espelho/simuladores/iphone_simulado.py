"""iPhone de mentira para testar o espelhamento sem aparelho.

Escuta em 127.0.0.1, usa uma pilha TCP/UDP independente da nossa (pmd-pytcp) e as mensagens do
pymobiledevice3 para conferir o que o programa manda. Só para desenvolvimento.
Uso: python iphone_simulado.py <porta> <video.h265> [perder] [camera] [semservico] [antigo] [cair]
"""
import asyncio, plistlib, struct, sys, time, uuid, zlib, json
from hyperframe.frame import DataFrame, Frame, GoAwayFrame, HeadersFrame, SettingsFrame, WindowUpdateFrame
from pmd_pytcp.socket import AF_INET6, SOCK_DGRAM, SOCK_STREAM, socket as psocket
from pymobiledevice3.remote.userspace_tunnel import UserspaceTun, LOOPBACK_HEADER
from pymobiledevice3.remote.xpc_message import XpcWrapper, XpcWrapperHeader, XpcFlags, XpcUInt64Type, XpcInt64Type, decode_xpc_object, _build_xpc_object
from pymobiledevice3.remote.core_device.media_stream_offer import build_media_blob_video

PORTA, VIDEO, OPC = int(sys.argv[1]), sys.argv[2], set(sys.argv[3:])
IPHONE, PC, RSD, SVC, RTP = "fd00:1234::1", "fd00:1234::2", 58783, 50001, 50700
RODAPE = bytes.fromhex("04f00ac0000003000004ec0ab003")
SSRC_IPHONE, SSRC_PC = 0x11112222, 0xF3334444
conta = dict(rr=0, pli=0, parou=0, eco=0, erros=0)

def log(*a): print("[iphone]", *a, flush=True)
def confere(ok, nome):
    if not ok: conta["erros"] += 1
    log("ok   " if ok else "FALHA", nome)

def quadros():
    d, nals, au, out = open(VIDEO, "rb").read(), [], [], []
    i = d.find(b"\0\0\1")
    while i >= 0:
        j = d.find(b"\0\0\1", i + 3)
        n = d[i + 3 : j if j >= 0 else len(d)]
        nals.append(n.rstrip(b"\0") if j >= 0 else n); i = j
    for n in nals:
        au.append(n)
        if (n[0] >> 1) & 63 < 32: out.append(au); au = []
    return out

class H2:
    def __init__(self, s): self.s, self.b, self.parc, self.id = s, b"", {}, 0
    async def exato(self, n):
        while len(self.b) < n:
            r = await self.s.recv(65536)
            if not r: raise EOFError
            self.b += r
        r, self.b = self.b[:n], self.b[n:]; return r
    async def manda(self, f): await self.s.send(f.serialize())
    async def abre(self):
        confere(await self.exato(24) == b"PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n", "abertura HTTP/2")
        await self.manda(WindowUpdateFrame(stream_id=0, window_increment=1 << 20))
        await self.manda(SettingsFrame(settings={SettingsFrame.INITIAL_WINDOW_SIZE: 1 << 20}))
        ordem = []
        while len(ordem) < 6 or not self.ack:
            f = await self.quadro()
            if isinstance(f, (HeadersFrame, DataFrame)): ordem.append((type(f).__name__[:4], f.stream_id))
            if len(ordem) == 5: break
        confere(ordem == [("Head", 1), ("Data", 1), ("Head", 3), ("Data", 1), ("Data", 3)], f"ordem dos quadros {ordem}")
        self.parc.clear()
    ack = False
    async def quadro(self):
        h = await self.exato(9)
        f, n = Frame.parse_frame_header(memoryview(h)); f.parse_body(memoryview(await self.exato(n)))
        if isinstance(f, SettingsFrame) and "ACK" in f.flags: self.ack = True
        return f
    async def recebe(self):
        while True:
            f = await self.quadro()
            if isinstance(f, GoAwayFrame): raise EOFError
            if not isinstance(f, DataFrame): continue
            b = self.parc.get(f.stream_id, b"") + f.data
            if len(b) < 24 or len(b) < 24 + XpcWrapperHeader.parse(b[:24]).size: self.parc[f.stream_id] = b; continue
            self.parc[f.stream_id] = b""
            w = XpcWrapper.parse(b)
            if w.payload is not None and w.payload.data: return w, decode_xpc_object(w.payload)
    async def responde(self, d, canal=1):
        self.id += 2
        b = XpcWrapper(flags=XpcFlags.ALWAYS_SET | XpcFlags.DATA_PRESENT | (XpcFlags.REPLY if canal == 3 else 0), message_id=self.id, payload=_build_xpc_object(d)).build()
        for i in range(0, len(b), 16384): await self.manda(DataFrame(stream_id=canal, data=b[i : i + 16384]))

async def servidor(porta, trata):
    l = psocket(AF_INET6, SOCK_STREAM); l.bind((IPHONE, porta)); l.listen()
    while True:
        s, _ = await l.accept()
        async def um(s=s):
            try: await trata(H2(s))
            except (EOFError, ConnectionError, OSError) as e: log("conexão", porta, "terminou", repr(e)[:60])
            except Exception as e: conta["erros"] += 1; log("FALHA", repr(e))
        tarefas.append(asyncio.create_task(um()))
tarefas = []

async def descoberta(h):
    await h.abre(); w, m = await h.recebe()
    confere(m["MessageType"] == "Handshake" and m["MessagingProtocolVersion"] == 7 and isinstance(m["UUID"], uuid.UUID) and m["Properties"]["RemoteXPCVersionFlags"] == 0x0100000000000006 and w.message_id == 1, "apresentação")
    s = {f"com.apple.teste.{i}": {"Port": str(40000 + i), "Properties": {"Features": ["x" * 40] * 4}} for i in range(300)}
    if "semservico" not in OPC: s["com.apple.coredevice.displayservice"] = {"Port": str(SVC)}
    await h.responde({"MessageType": "Handshake", "Properties": {"OSVersion": "26.4" if "antigo" in OPC else "27.2.1", "Data": b"abc", "N": XpcInt64Type(-5), "F": 1.5}, "Services": s})
    await h.quadro()

async def tela(h):
    global ativo
    await h.abre()
    while True:
        w, m = await h.recebe()
        confere(bool(w.flags & XpcFlags.WANTING_REPLY) and w.message_id % 2 == 1, "pedido quer resposta, número ímpar")
        i = m["CoreDevice.input"]
        if m["CoreDevice.featureIdentifier"].endswith("stopmediastream"):
            conta["parou"] += 1; ativo = False
            await h.responde({"CoreDevice.output": {"stopped": True}}, 3); continue
        if "camera" in OPC:
            await h.responde({"CoreDevice.error": {"code": XpcInt64Type(9022), "userInfo": {"NSLocalizedDescription": "in use"}}}, 3); continue
        o = plistlib.loads(i["negotiatorOffer"]); blob = zlib.decompress(o["avcMediaStreamNegotiatorMediaBlob"])
        sid = 0
        k = blob.index(b"\x2a") ; k += 1
        while blob[k] & 0x80: k += 1
        for n, b in enumerate(blob[k + 2 : k + 7]): sid |= (b & 127) << (7 * n)
        esperado = build_media_blob_video(sid)
        confere(blob == esperado, "proposta de vídeo igual à referência, byte a byte")
        confere(o["avcMediaStreamNegotiatorMediaBlob"][:2] == zlib.compress(b"", 9)[:2], "cabeçalho da compressão")
        log("compressão idêntica à referência:", o["avcMediaStreamNegotiatorMediaBlob"] == zlib.compress(blob, 9), len(o["avcMediaStreamNegotiatorMediaBlob"]), len(zlib.compress(blob, 9)))
        confere(o["avcMediaStreamNegotiatorMode"] == 5 and i["receiverIP"] == PC and i["senderIP"] == IPHONE and isinstance(i["options"]["avcMediaStreamOptionClientSessionID"]["uuid"], uuid.UUID), "campos do pedido")
        ativo = True
        tarefas.append(asyncio.create_task(video(int(i["receiverPort"]))))
        await h.responde({"CoreDevice.output": {"connection": {"streamConfig": {"SourcePort": XpcUInt64Type(RTP), "LocalSSRC": XpcUInt64Type(SSRC_IPHONE), "RemoteSSRC": XpcInt64Type(SSRC_PC)}}, "negotiatorAnswer": b"x" * 500}}, 3)

ativo = False
enviado = [0]
def rtcp(h, b):
    """Confere no próprio túnel o pacote UDP que o programa mandou: endereços, soma e conteúdo."""
    t = h[8:40] + struct.pack("!II", len(b), 17) + b + b"\0" * (len(b) % 2)
    soma = sum(struct.unpack(f"!{len(t) // 2}H", t))
    while soma >> 16: soma = (soma & 0xFFFF) + (soma >> 16)
    ok = soma == 0xFFFF and struct.unpack("!HH", b[2:6]) == (RTP, len(b)); b = b[8:]
    if b[1] == 201:
        conta["rr"] += 1; _, _, _, a, d, _, m = struct.unpack("!BBHIIII", b[:20])
        ok = ok and a == SSRC_PC and d == SSRC_IPHONE and b[32:34] == b"\x81\xca" and 0 <= enviado[0] - m < 300
    elif b[1] == 206: conta["pli"] += 1; ok = ok and b[4:12] == struct.pack("!II", SSRC_PC, SSRC_IPHONE)
    if not ok: conta["erros"] += 1; log("FALHA rtcp", b.hex())

async def video(porta):
    u = psocket(AF_INET6, SOCK_DGRAM); u.bind((IPHONE, RTP)); seq = 65000; perdido = False
    t0 = time.perf_counter(); todos = quadros(); ultimo_sr = 0; n = 0
    for n, au in enumerate(todos):
        if not ativo: break
        if "cair" in OPC and n == 90: canal.close(); return
        pk, ps = [], [x for x in au if (x[0] >> 1) & 63 >= 32]
        if ps: pk.append(bytes([48 << 1, 1]) + b"".join(struct.pack("!H", len(x)) + x for x in ps))
        x = au[-1] + RODAPE
        if len(x) <= 1200: pk.append(x)
        else:
            c, tipo = x[2:], (x[0] >> 1) & 63
            for k in range(0, len(c), 1200):
                pk.append(bytes([x[0] & 0x81 | 49 << 1, x[1], tipo | (0x80 if k == 0 else 0) | (0x40 if k + 1200 >= len(c) else 0)]) + c[k : k + 1200])
        for k, p in enumerate(pk):
            enviado[0] = seq; q = seq & 0xFFFF; seq += 1
            if "perder" in OPC and n == 100 and k == 1: perdido = True; continue
            await u.sendto(struct.pack("!BBHII", 0x80, 100 | (0x80 if k == len(pk) - 1 else 0), q, n * 400, SSRC_IPHONE) + p, (PC, porta))
        if time.perf_counter() - ultimo_sr > 1:
            ultimo_sr = time.perf_counter(); await u.sendto(struct.pack("!BBHI", 0x80, 200, 1, SSRC_IPHONE) + b"\0" * 20, (PC, porta))
        await asyncio.sleep(max(0, t0 + (n + 1) / 60 - time.perf_counter()))
    log("quadros enviados:", n + 1, "perda simulada:", perdido, f"em {time.perf_counter() - t0:.1f}s")

canal = None
async def main():
    global canal
    feito = asyncio.Event()
    async def cliente(r, w):
        global canal
        canal = w
        cab = await r.readexactly(10); corpo = json.loads(await r.readexactly(struct.unpack("!H", cab[8:])[0]))
        confere(cab[:8] == b"CDTunnel" and corpo == {"type": "clientHandshakeRequest", "mtu": 16000}, "aperto de mão do túnel")
        tun = UserspaceTun(); tun.addr = IPHONE; tun.mtu = 16000
        await tun.up(); tun.set_peer(PC)
        for p, f in ((RSD, descoberta), (SVC, tela)): tarefas.append(asyncio.create_task(servidor(p, f)))
        await asyncio.sleep(0.05)
        j = json.dumps({"type": "serverHandshakeResponse", "clientParameters": {"address": PC, "mtu": 16000, "netmask": "ffff:ffff:ffff:ffff::"}, "serverAddress": IPHONE, "serverRSDPort": RSD}).encode()
        w.write(b"CDTunnel" + struct.pack("!H", len(j)) + j)
        async def sai():
            while True:
                for p in await tun.async_read_batch(): w.write(p)
                await w.drain()
        tarefas.append(asyncio.create_task(sai()))
        try:
            while True:
                h = await r.readexactly(40); b = await r.readexactly(struct.unpack("!H", h[4:6])[0])
                if h[6] == 58 and b[0] == 128: conta["eco"] += 1
                if h[6] == 17: rtcp(h, b)
                tun.write(LOOPBACK_HEADER + h + b)
        except (asyncio.IncompleteReadError, ConnectionError): pass
        feito.set()
    s = await asyncio.start_server(cliente, "127.0.0.1", PORTA)
    log("pronto")
    await asyncio.wait_for(feito.wait(), 60)
    log("RESUMO", conta)
    import os; sys.stdout.flush(); os._exit(1 if conta["erros"] else 0)
asyncio.run(main())

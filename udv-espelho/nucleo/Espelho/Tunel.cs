using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Nucleo.Espelho;

/// <summary>
/// Canal com o iPhone por dentro da conexão USB comum. Depois de um aperto de mão, o mesmo canal
/// passa a carregar pacotes IPv6 inteiros nos dois sentidos, atendidos pela <see cref="PilhaIp"/>.
/// </summary>
internal sealed class Tunel : IDisposable
{
    private const int MtuPedido = 16000;
    private static readonly byte[] Marca = "CDTunnel"u8.ToArray();
    private readonly Stream _canal;

    public PilhaIp Pilha { get; }
    public string EnderecoPc { get; }
    public string EnderecoIPhone { get; }
    public int PortaServicos { get; }

    private Tunel(Stream canal, string pc, string iphone, int porta, int mtu)
    {
        (_canal, EnderecoPc, EnderecoIPhone, PortaServicos) = (canal, pc, iphone, porta);
        Pilha = new PilhaIp(IPAddress.Parse(pc), IPAddress.Parse(iphone), mtu);
        _ = LerAsync();
        _ = EscreverAsync();
    }

    public static async Task<Tunel> AbrirAsync(Stream canal, CancellationToken ct)
    {
        var corpo = JsonSerializer.SerializeToUtf8Bytes(new { type = "clientHandshakeRequest", mtu = MtuPedido });
        var pedido = new byte[10 + corpo.Length];
        Marca.CopyTo(pedido, 0);
        BinaryPrimitives.WriteUInt16BigEndian(pedido.AsSpan(8), (ushort)corpo.Length);
        corpo.CopyTo(pedido, 10);
        await canal.WriteAsync(pedido, ct);
        await canal.FlushAsync(ct);
        var cab = new byte[10];
        await canal.ReadExactlyAsync(cab, ct);
        if (!cab.AsSpan(0, 8).SequenceEqual(Marca)) throw new InvalidDataException("Resposta inesperada do iPhone ao abrir o canal.");
        var resposta = new byte[BinaryPrimitives.ReadUInt16BigEndian(cab.AsSpan(8))];
        await canal.ReadExactlyAsync(resposta, ct);
        using var j = JsonDocument.Parse(Encoding.UTF8.GetString(resposta));
        var cli = j.RootElement.GetProperty("clientParameters");
        return new Tunel(canal, cli.GetProperty("address").GetString()!, j.RootElement.GetProperty("serverAddress").GetString()!,
            j.RootElement.GetProperty("serverRSDPort").GetInt32(), Math.Clamp(cli.GetProperty("mtu").GetInt32(), 1280, MtuPedido));
    }

    private async Task LerAsync()
    {
        var b = new byte[256 << 10];
        int ini = 0, fim = 0;
        try
        {
            while (true)
            {
                while (fim - ini >= 40)
                {
                    if (b[ini] >> 4 != 6) throw new InvalidDataException("Pacote inválido vindo do iPhone.");
                    int n = 40 + BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(ini + 4));
                    if (fim - ini < n) break;
                    Pilha.Receber(b.AsSpan(ini, n));
                    ini += n;
                }
                if (ini > 0) { b.AsSpan(ini, fim - ini).CopyTo(b); (ini, fim) = (0, fim - ini); }
                int lido = await _canal.ReadAsync(b.AsMemory(fim)).ConfigureAwait(false);
                if (lido == 0) throw new EndOfStreamException("O iPhone fechou o canal.");
                fim += lido;
            }
        }
        catch (Exception e) { Pilha.Derrubar(e); }
    }

    private async Task EscreverAsync()
    {
        try
        {
            // Cada pacote precisa sair em uma escrita própria: o iPhone se perde quando vão colados.
            await foreach (var p in Pilha.Saida.ReadAllAsync().ConfigureAwait(false))
                await _canal.WriteAsync(p).ConfigureAwait(false);
        }
        catch (Exception e) { Pilha.Derrubar(e); }
    }

    public void Dispose() { Pilha.Dispose(); _canal.Dispose(); }
}

using static Nucleo.Idioma;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nucleo.AirPlay;

/// <summary>
/// Faz o PC aparecer na lista de Espelhamento de Tela do iPhone, usando o mDNS que já vem no Windows (sem Bonjour).
/// </summary>
[SupportedOSPlatform("windows10.0.18362")]
internal sealed unsafe class Anuncio : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Pedido
    {
        public uint Versao, Interface;
        public nint Servico;
        public delegate* unmanaged<uint, nint, nint, void> Retorno;
        public nint Contexto, Credenciais;
        public int Unicast;
    }

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode)]
    private static extern nint DnsServiceConstructInstance(string nome, string maquina, nint ip4, nint ip6, ushort porta, ushort prioridade, ushort peso, uint n, string[] chaves, string[] valores);
    [DllImport("dnsapi.dll")] private static extern void DnsServiceFreeInstance(nint i);
    [DllImport("dnsapi.dll")] private static extern uint DnsServiceRegister(Pedido* p, nint cancelar);
    [DllImport("dnsapi.dll")] private static extern uint DnsServiceDeRegister(Pedido* p, nint cancelar);

    private readonly object _trava = new();
    private readonly (string Nome, ushort Porta, (string K, string V)[] Texto)[] _servicos;
    private readonly List<nint> _ativos = [];
    private readonly Timer _refazer;
    private bool _fim;

    public Anuncio(params (string, ushort, (string, string)[])[] servicos)
    {
        _servicos = servicos;
        _refazer = new(_ => Refazer());
        try { lock (_trava) Registrar(); }
        catch (Espelho.ErroEspelho) when (!NetworkInterface.GetIsNetworkAvailable()) { } // sem rede agora: RedeMudou anuncia quando ela chegar
        // Ligar o Acesso Pessoal pelo cabo, ou trocar de Wi-Fi, cria uma rede nova onde o PC também precisa aparecer.
        NetworkChange.NetworkAddressChanged += RedeMudou;
    }

    /// <summary>Roda em um Timer, onde um erro solto fecharia o programa: se não der (rede ainda subindo), tenta de novo.</summary>
    private void Refazer()
    {
        lock (_trava)
        {
            if (_fim) return;
            try { Retirar(); Registrar(); }
            catch (Exception) { _refazer.Change(5000, Timeout.Infinite); }
        }
    }

    private void RedeMudou(object? s, EventArgs e) { try { _refazer.Change(1500, Timeout.Infinite); } catch (ObjectDisposedException) { } }

    private void Registrar()
    {
        foreach (var (nome, porta, texto) in _servicos)
        {
            var i = DnsServiceConstructInstance(nome, System.Net.Dns.GetHostName() + ".local", 0, 0, porta, 0, 0, (uint)texto.Length,
                [.. texto.Select(t => t.K)], [.. texto.Select(t => t.V)]);
            if (i == 0) throw new Espelho.ErroEspelho(T("O Windows não aceitou anunciar este PC na rede.", "Windows refused to announce this PC on the network."));
            uint r = Chamar(i, true);
            if (r != 0) throw new Espelho.ErroEspelho(T($"O Windows não conseguiu anunciar este PC na rede (código {r}).", $"Windows could not announce this PC on the network (code {r})."));
            _ativos.Add(i);
        }
    }

    private void Retirar()
    {
        foreach (var i in _ativos) Chamar(i, false);
        _ativos.Clear();
    }

    private static uint Chamar(nint servico, bool registrar)
    {
        // O Windows responde depois, em outra thread; o retorno libera o que precisa ser liberado.
        var evento = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var alca = GCHandle.Alloc(evento);
        var p = (Pedido*)NativeMemory.AllocZeroed((nuint)sizeof(Pedido));
        *p = new() { Versao = 1, Servico = servico, Retorno = &Terminou, Contexto = GCHandle.ToIntPtr(alca) };
        uint r = registrar ? DnsServiceRegister(p, 0) : DnsServiceDeRegister(p, 0);
        const uint Pendente = 9506;
        if (r != Pendente) { alca.Free(); NativeMemory.Free(p); if (!registrar) DnsServiceFreeInstance(servico); return r == 0 ? 0 : r; }
        if (!evento.Task.Wait(TimeSpan.FromSeconds(5))) return registrar ? 1460u : 0; // sem resposta: não libera, pois o Windows ainda pode usar
        NativeMemory.Free(p);
        if (!registrar) DnsServiceFreeInstance(servico);
        return evento.Task.Result;
    }

    [UnmanagedCallersOnly]
    private static void Terminou(uint estado, nint contexto, nint instancia)
    {
        var alca = GCHandle.FromIntPtr(contexto);
        var evento = (TaskCompletionSource<uint>)alca.Target!;
        alca.Free();
        if (instancia != 0) DnsServiceFreeInstance(instancia);
        evento.TrySetResult(estado);
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= RedeMudou;
        lock (_trava) { _fim = true; Retirar(); }
        _refazer.Dispose();
    }
}

using System.Threading.Channels;

namespace Nucleo.Espelho;

/// <summary>De onde vem a imagem do iPhone: pelo AirPlay ou pelo serviço de tela do cabo.</summary>
public interface IFonteVideo : IAsyncDisposable
{
    /// <summary>Quadros na ordem certa. Termina com erro se a ligação cair de vez.</summary>
    ChannelReader<QuadroVideo> Quadros { get; }
    bool H264 { get; }
    /// <summary>O que dizer enquanto não há imagem; nulo quando ela está chegando.</summary>
    string? Aviso { get; }
}

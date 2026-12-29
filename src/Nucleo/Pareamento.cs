using static Nucleo.Idioma;
using System.Reflection;
using Netimobiledevice;
using Netimobiledevice.Lockdown;
using Netimobiledevice.Usbmuxd;

namespace Nucleo;

public sealed class ConfiancaNegadaException() : Exception(T("Você tocou em Não Confiar no iPhone. Tire o cabo, plugue de novo e toque em Confiar.", "You tapped Don't Trust on the iPhone. Unplug the cable, plug it back in and tap Trust."));

internal static class Pareamento
{
    // O PairAsync da Netimobiledevice 2.5.2 falha com NotPairedException porque abre um serviço
    // que já exige pareamento. Chamamos direto a etapa interna que faz o pedido ao iPhone.
    // A versão da biblioteca está fixada no .csproj; ao atualizá-la, confira se isto ainda é preciso.
    private static readonly MethodInfo Pedir = typeof(LockdownClient).GetMethod("Pair", BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)
        ?? throw new MissingMethodException(nameof(LockdownClient), "Pair");

    public static async Task<UsbmuxLockdownClient> AbrirAsync(string serial, string registros, Action<string>? avisar, CancellationToken ct)
    {
        var limite = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            var c = await Task.Run(() => MobileDevice.CreateUsingUsbmux(serial, autopair: false,
                connectionType: UsbmuxdConnectionType.Usb, pairingRecordsCacheDir: registros), ct);
            if (c.IsPaired) return c;
            LockdownError r;
            try { r = await Task.Run(() => (LockdownError)Pedir.Invoke(c, null)!, ct); }
            catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
            finally { c.Dispose(); }
            switch (r)
            {
                case LockdownError.Success: continue; // reabre já com a sessão protegida
                case LockdownError.UserDeniedPairing: throw new ConfiancaNegadaException();
                case LockdownError.PasswordProtected: avisar?.Invoke(T("Desbloqueie o iPhone com o código.", "Unlock the iPhone with your passcode.")); break;
                case LockdownError.PairingDialogResponsePending: avisar?.Invoke(T("Toque em Confiar na tela do iPhone e digite o código.", "Tap Trust on the iPhone and enter your passcode.")); break;
                default: throw new InvalidOperationException(T($"O iPhone recusou o pareamento ({r}).", $"The iPhone refused to pair ({r})."));
            }
            if (DateTime.UtcNow > limite) throw new TimeoutException(T("O iPhone ainda não confiou neste computador.", "The iPhone has not trusted this computer yet."));
            await Task.Delay(1500, ct);
        }
    }
}

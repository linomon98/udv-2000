[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]
if (args is ["espelho-simulado", ..]) return await TesteEspelho.RodarAsync(args);
if (args is ["airplay-contas", var vetores]) return TesteAirPlay.Contas(vetores);
if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)) return 1;
if (args is ["airplay-anuncio"]) return TesteAirPlay.Anunciar();
if (args is ["airplay", ..]) return await TesteAirPlay.ReceberAsync(args);
Console.WriteLine("Veja os modos em TesteAirPlay.cs e TesteEspelho.cs.");
return 1;

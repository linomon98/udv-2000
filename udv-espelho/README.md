# UDV Espelho

Programa livre para Windows que mostra a tela do iPhone no PC: o PC vira um receptor de AirPlay. Só a imagem; o som é descartado e não há toques.
Faz parte do [UDV 2000](https://github.com/linomon98/udv-2000), que o abre pelo botão Espelhar tela, mas também funciona sozinho.

*Free Windows program that shows your iPhone screen on the PC as an AirPlay receiver. Picture only. Licensed under the GNU GPL v3; no warranty.*

## Usar
1. iPhone e PC no mesmo Wi-Fi, ou ligados pelo cabo com o Acesso Pessoal ligado (cuidado: o PC pode navegar pelos dados móveis).
2. Abra `UDV-Espelho.exe`. Se aparecer **Permitir conexão do iPhone**, clique e confirme: cria uma regra no firewall só para este programa e só para aparelhos da mesma rede.
3. No iPhone: Central de Controle, Espelhamento de Tela, escolha o nome que aparece na janela.

As etapas da última conexão ficam em `retorno.log`, ao lado do programa, sem imagem nem chaves.
Opções: `--lang pt|en`, `--permitir-rede` e `--remover-rede` (como administrador), `--rede-liberada` (sai com 0 se já está liberado).

## Compilar
Com o SDK do .NET 10, nesta pasta:

    dotnet publish app -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publicado

Para usar a sua versão no UDV 2000, troque o `UDV-Espelho.exe` da pasta `Espelhamento`.

## Testar sem iPhone
`dotnet run --project teste -- airplay-contas simuladores/airplay_vetores.json` confere as contas.
No Debug, `UDV-Espelho.exe --airplay-simulado <arquivo da porta>` e depois `python simuladores/iphone_airplay_simulado.py <porta>`.
`nucleo/Espelho` tem também um caminho pelo cabo (iOS 27, Modo de Desenvolvedor), sem botão.

## Licença
GNU GPL versão 3; o texto está em `LICENSE`. Sem garantia de nenhum tipo. Mudanças em relação aos projetos de origem: reescrita em C#, dezembro de 2026.
- O receptor AirPlay foi escrito a partir do [UxPlay](https://github.com/FDH2/UxPlay) (GPL-3.0).
- `Playfair.cs` e `playfair.bin` são uma tradução do [playfair](https://github.com/EstebanKubata/playfair), de EstebanKubata (GPL).
- O caminho pelo cabo foi escrito a partir do estudo do [pymobiledevice3](https://github.com/doronz88/pymobiledevice3) (GPL-3.0).
- [Netimobiledevice](https://github.com/artehe/Netimobiledevice) (MIT). Letras Montserrat (SIL OFL 1.1).

O nome e o logotipo UDV 2000 identificam o produto original; a licença não dá direito de usá-los como marca de versões modificadas.
AirPlay e iPhone são marcas da Apple. Este programa não tem vínculo com a Apple.

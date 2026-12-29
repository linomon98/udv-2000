# Desenvolvimento

Precisa do SDK do .NET 10, no Windows. `.\montar.ps1` cria `saida\programa` (pronto para usar) e `saida\UDV2000-Setup.exe`.

- `src/Nucleo`: conexão, pareamento e leitura do iPhone. `LeitorAfc.cs` só conhece operações de leitura.
- `src/App`: a janela, em WPF, e o instalador.
- `src/Teste`: teste com um iPhone real, só leitura (`dotnet run --project src/Teste -- <pasta> [tamanho máximo em MB]`). `culturas` confere o nome das pastas em outros idiomas.
- `udv-espelho`: o espelhamento, um programa à parte que o UDV 2000 apenas abre. Tem [README](../udv-espelho/README.md), testes e simuladores próprios.
- `licencas`: textos das licenças, que vão juntos em `LICENCAS.txt`.

`Decodificador.cs`, `Idioma.cs`, `Monitores.cs` e `TExtension.cs` existem nos dois programas; ao mudar um, mude o outro.

## Cópia
Cada vídeo vai para um arquivo `.parcial`, tem tamanho e SHA-256 conferidos relendo o disco e só então recebe o nome final.
Os clipes do Blackmagic Camera vão para `Blackmagic/AAAA-MM` e os proxies para a subpasta `Proxy`, como o próprio app organiza.
O iOS não libera a pasta do Gravador pelo cabo, por isso as gravações de som ficaram de fora.

## Idiomas
Português no Windows em português, inglês em qualquer outro. Para ver em inglês: `--lang en`.
Textos novos: `T("português", "English")` no código e `{l:T 'português', 'English'}` no XAML.

## Instalador
É o próprio programa com `Setup` no nome e um pacote no fim (`Pacote.cs`): copia-se para `%LOCALAPPDATA%\Programs\UDV 2000`, põe o UDV Espelho e as licenças
ao lado, cria os atalhos e aparece em Aplicativos instalados. Depois pede ao Windows, uma vez, a regra de firewall do espelhamento. A desinstalação tira tudo, inclusive a regra.

Do Dispositivos Apple o programa usa só o serviço USB (porta local 27015). A licença da Apple proíbe redistribuir o app, então ele não vai junto: se faltar,
o instalador o pede à Microsoft Store pelo `winget`, depois de a pessoa aceitar as licenças.

## Testes no Debug
- `UDV2000-Setup.exe --raiz <pasta>` instala numa pasta separada, sem mexer no firewall.
- `SEM_APPLE=ok` ou `falha` finge que falta o Dispositivos Apple; `REDE_TESTE=ok` ou `recusa` finge a resposta à pergunta do firewall.
- `TELA_TESTE=1097,577` finge uma tela menor. `DEMO=<pasta com .jpg>` mostra uma lista inventada, usada nos prints.

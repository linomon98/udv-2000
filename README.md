<p align="center"><img src="docs/logo.png" width="420" alt="Ultimate Dump Videos for iOS 2000"></p>

<p align="center"><b>Copie os vídeos e as fotos do iPhone para o PC pelo cabo. Grátis e de código aberto, para Windows.</b><br>
<a href="../../releases/latest"><b>⬇ Baixar o instalador</b></a> · <a href="README.en.md">English</a></p>

![Lista de vídeos do iPhone, com três marcados para copiar](docs/fotos-pt.png)

O UDV 2000 é um programa gratuito para Windows que copia vídeos e fotos do iPhone para o PC pelo cabo USB. Você pluga o iPhone, vê as miniaturas, escolhe o que quer e copia.

## Por que eu criei

Passar vídeo do iPhone para o PC sempre foi uma dor de cabeça para mim. O Dispositivos Apple ficava sincronizando dados toda hora, a exportação dos vídeos travava e eu não conseguia acessar de um jeito fácil os arquivos do Blackmagic Camera. Eu só queria pegar os meus vídeos e começar a editar, então criei um programa que faz isso.

## O que ele faz

- Mostra os vídeos e as fotos do iPhone com miniatura, data, duração e tamanho.
- Abre direto os clipes do **Blackmagic Camera**, com filtros por resolução, fps e proxy.
- Copia só o que você escolher, para a pasta que você quiser, e confere cada arquivo depois de copiar.
- Não apaga nem altera nada no iPhone, e não substitui arquivos que já estão no PC.
- Espelha a tela do iPhone no PC (só imagem, sem som).
- Em português no Windows em português, e em inglês nos outros.

![Clipes do Blackmagic Camera com formato e quadros por segundo](docs/blackmagic-pt.png)

## Por que espelhar a tela

Muito youtuber grava com o próprio celular. Só que, quando você usa a câmera traseira, a tela fica virada para o outro lado e não dá para se ver. Com o espelhamento, a imagem aparece no monitor do PC e serve de retorno: você confere enquadramento, foco e luz enquanto grava, sem precisar comprar um monitor externo.

![A janela do espelhamento, com uma imagem de exemplo](docs/espelhamento.png)

## Instalar

1. Baixe o `UDV2000-Setup.exe` em [Releases](../../releases/latest) e abra.
2. O programa não tem assinatura digital paga, então o Windows pode mostrar "O Windows protegeu o computador". Clique em **Mais informações** e em **Executar assim mesmo**.
3. Quando o Windows pedir permissão para o espelhamento, escolha **Sim**. Isso libera só o espelhamento, e só para aparelhos da sua rede.
4. Se faltar o [Dispositivos Apple](https://apps.microsoft.com/detail/9NP83LWLPZ9K), que é grátis, o instalador oferece instalá-lo pela Microsoft Store. É ele que liga o iPhone ao PC pelo cabo.

**Para copiar:** plugue o iPhone, desbloqueie a tela e toque em **Confiar**. Se ele não aparecer, tire o cabo, espere 5 segundos e plugue de novo.

**Para espelhar:** com o iPhone e o PC no mesmo Wi-Fi, clique em **Espelhar tela**. No iPhone, abra a Central de Controle, toque em Espelhamento de Tela e escolha o nome que aparece no programa. Em Wi-Fi de hotel ou empresa, que costuma separar os aparelhos, use o cabo com o Acesso Pessoal ligado (o PC pode passar a usar os dados móveis).

## O que já foi testado

Windows 11 de 64 bits e um iPhone 13 com iOS 27. Deve funcionar no Windows 10 (versão 1903 ou mais nova), mas isso ainda não foi testado. Não há versão para Mac. Achou um problema? Conte em [Issues](../../issues).

## Código e licença

O código é aberto sob a [GPL-3.0](LICENSE), sem garantia. Para compilar, veja [docs/DESENVOLVIMENTO.md](docs/DESENVOLVIMENTO.md).

O espelhamento foi escrito a partir do [UxPlay](https://github.com/FDH2/UxPlay), do [playfair](https://github.com/EstebanKubata/playfair) e do [pymobiledevice3](https://github.com/doronz88/pymobiledevice3). A leitura do iPhone usa a [Netimobiledevice](https://github.com/artehe/Netimobiledevice). As licenças dos componentes estão em [licencas](licencas).

Projeto independente, sem vínculo com a Apple ou com a Blackmagic Design. iPhone, AirPlay e Blackmagic Camera são marcas dos seus donos.

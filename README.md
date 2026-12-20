# Multitarefa PDF

App para Windows, gratuito e de código aberto (AGPL-3.0), com ferramentas de PDF
para o dia a dia de escritório. Tudo roda no próprio PC, sem enviar arquivos.

## Estado

Fase 1: as 17 ferramentas estão prontas.

Juntar, dividir, extrair, excluir, reordenar, girar, numerar páginas, marca d'água, cabeçalho e
rodapé, carimbar, imagem em PDF (PDFsharp 6.5.1), comprimir, PDF em imagem, PDF em texto
(Ghostscript 10.08.1), reparar e proteger com senha (QPDF 12.4.3), e Office em PDF (o Word, o
Excel e o PowerPoint instalados no computador).

Também prontos: lote (a mesma ferramenta em vários arquivos), encadeamento (o resultado de
uma ferramenta segue para outra) e miniaturas de página.

- `src/Core`: lógica das ferramentas, com 244 testes em `tests/Core.Tests`. Os 15 de Office em PDF
  usam o Office instalado; num PC sem Office eles terminam sem verificar nada.
- `src/App`: app WinUI 3. As dezesseis telas e a tela "Sobre" foram exercitadas por automação de
  interface (abrir arquivo, executar, salvar) e os arquivos gerados conferidos, assim como o
  lote, o encadeamento, as miniaturas, PDF com senha, dividir por intervalos, comprimir até um
  tamanho e os avisos de PDF/A e de assinatura digital. Office em PDF foi testado pela interface
  com um arquivo, com lote (incluindo um protegido e um falso), encadeado com Juntar e cancelado.
  Não testado pela interface: arrastar e
  soltar, cancelar, as opções de JPG, qualidade e páginas do PDF em imagem, e as opções de
  numerar páginas, marca d'água, cabeçalho e rodapé, carimbar e imagem em PDF (só os valores
  padrão foram usados pela interface).
- Identidade da Store já está no manifesto (`RodrigoFerreiraSilva.MultitarefaPDF`).
- Visual (20/12/2026): tema claro, escuro ou igual ao Windows, escolhido em Configurações (ícone
  de engrenagem na tela inicial) e guardado em `%LOCALAPPDATA%\MultitarefaPDF\preferencias.json` (no app instalado pela
  Store, na área privada do pacote).
  Os botões da barra de título e os diálogos acompanham o tema. A tela inicial tem busca e um
  selo colorido por módulo (azul Organizar, verde Otimizar, laranja Converter, roxo Editar,
  vermelho Proteger); as telas de ferramenta repetem o selo com a descrição, e as opções ficam
  num cartão. Ícone do app: a arte fica em `arte\icone.png` (1024x1024, fundo transparente) e
  `arte\icone-simples.png` (sem as linhas de texto, usada até 32 px e na barra de título);
  `scripts\gerar-icones.ps1` gera a partir delas todos os tamanhos em `src\App\Assets` e o
  `AppIcon.ico`. Para a página da loja, use `arte\icone.png`. Fotos de todas as telas nos dois temas:
  `testes-de-interface\visual.ps1 -Tema Claro|Escuro`.

Os motores ficam em `.tools\motores` (fora do git) e são copiados para a pasta `motores`
do app na compilação: `gs\bin`, `gs\lib`, `gs\Resource`, `gs\iccprofiles` e `qpdf\bin`.
Sem essa pasta os testes de comprimir e reparar falham e o app avisa que falta o componente.

Testar: `dotnet test tests\Core.Tests`
Compilar o app: `dotnet build src\App -c Debug -p:Platform=x64`

### Regras e limites conhecidos

- O original nunca é alterado. A entrada fica aberta durante a operação, então o Windows
  recusa gravar por cima dela mesmo por outro caminho (unidade mapeada, atalho de rede).
- Girar e reordenar preservam formulário, marcadores e metadados. Juntar, dividir, extrair
  e excluir levam título e autor, mas não marcadores nem campos de formulário preenchíveis.
- Links internos são religados quando a página de destino vai junto e removidos quando
  não vai, para que páginas não escolhidas não fiquem escondidas dentro do arquivo novo.
- PDF protegido: o arquivo gerado sai sem senha e sem restrições, e a tela avisa. Um PDF
  só com restrições (abre sem senha, mas o autor limitou impressão, cópia ou alteração)
  exige a senha do autor. A exceção é Reparar, que mantém a proteção e não pede senha.
- O Ghostscript só trabalha numa pasta própria em `%TEMP%\MultitarefaPDF`, apagada ao fim de
  cada operação (sobras de um encerramento forçado saem na execução seguinte, após 12 horas).
  Quando há senha, ele recebe uma cópia sem proteção feita pelo QPDF: o Ghostscript não aceita
  senha com acento em PDF de 128 bits e não abre caminhos longos nem nomes com emoji.
- Ghostscript e QPDF são encerrados pelo Windows se o app fechar no meio de uma operação.
- PDF em texto não faz OCR: um PDF digitalizado dá erro explicando isso.
- PDF em imagem: ao substituir imagens que já existem, uma falha no meio devolve as antigas.
- Numerar páginas: o número é escrito em Arial preta por cima do conteúdo, dentro da área
  visível (recorte limitado à área total), respeitando o giro da página. A fonte Arial do
  Windows é embutida no PDF. Formulário, marcadores e metadados são preservados.
- Marca d'água: texto em Arial negrito, translúcido, no meio de todas as páginas, por cima do
  conteúdo. A letra cresce até a fração pedida da diagonal (ou da largura), mas nunca a ponto
  de o texto ser cortado na borda. PDF de versão 1.3 ou anterior sai como 1.4, porque as
  versões antigas não têm transparência.
- Cabeçalho e rodapé: seis textos (em cima e embaixo; esquerda, centro e direita) com os
  códigos `{pagina}` (ou `{página}`), `{total}`, `{data}` e `{arquivo}`. `{pagina}` e `{total}`
  contam as páginas do arquivo, mesmo quando a capa é pulada. Texto comprido tem a letra
  reduzida até 4 pontos; se nem assim couber, a operação é recusada.
- Texto digitado (marca, cabeçalho, rodapé): tabulação vira espaço e caracteres invisíveis são
  removidos. Símbolo que a Arial não tem (emoji, ✔, ideogramas) é recusado antes de salvar, em
  vez de sair como quadradinho.
- PDF/A: numerar, marca d'água e cabeçalho/rodapé escrevem nas páginas de um jeito que o
  PDF/A-1 não permite. O app não converte nem valida PDF/A; quando o original se declara
  PDF/A, a tela avisa que o resultado pode não ser mais aceito como tal.
- Carimbar: moldura com um dizer em negrito e, se pedido, uma segunda linha (data, nome), em
  sete posições, na primeira página, na última ou em todas. Encolhe para caber na página. É
  uma marca visual, sem valor de assinatura digital.
- Proteger com senha: AES de 256 bits, pelo QPDF. Senha para abrir e, havendo restrição de
  imprimir, copiar ou alterar, uma senha do autor diferente. Senhas com caracteres que os
  leitores tratam de formas diferentes (ª, º, ², espaço especial, invisíveis, emoji) são
  recusadas, para a mesma senha abrir em qualquer programa. O resultado só é entregue depois
  de abrir com cada senha escolhida.
- Senhas nunca vão para a linha de comando nem para o disco: o QPDF as recebe pela entrada
  padrão. Isso vale também para a senha antiga em Reparar, Comprimir e nas conversões.
- Assinatura digital: toda ferramenta que grava um PDF novo invalida a assinatura do original.
  As telas avisam quando o original era assinado (o app procura o registro `/ByteRange` no
  arquivo; não valida a assinatura).
- Lote: girar, comprimir, reparar, PDF em texto, numerar, marca d'água, cabeçalho e rodapé,
  carimbar e proteger aceitam vários arquivos de uma vez, com as mesmas opções para todos. Os
  resultados vão para uma pasta, com o nome do original mais o sufixo da ferramenta. Um
  arquivo com problema não interrompe os demais, e o resumo diz qual foi e por quê. Um
  resultado nunca é gravado por cima de um arquivo do próprio lote. As ferramentas cujas
  opções dependem das páginas de cada arquivo (dividir, extrair, excluir, reordenar, PDF em
  imagem) continuam com um arquivo por vez.
- Encadeamento: depois de gravar, o botão "Usar o resultado em outra ferramenta" abre a
  ferramenta escolhida já com o arquivo (ou os arquivos do lote) carregado. Cada etapa grava
  o seu arquivo; não há ainda uma sequência salva que rode sozinha de ponta a ponta.
- Miniaturas: extrair, excluir, girar e reordenar mostram as páginas, desenhadas pelo leitor
  de PDF do próprio Windows (`Windows.Data.Pdf`), sem componente extra. Em extrair, excluir e
  girar, clicar numa página acrescenta o número dela ao campo. Acima de 500 páginas, ou se o
  Windows não conseguir abrir o arquivo, as páginas aparecem só com o número.
- Reparar e Proteger trabalham numa cópia quando o caminho do arquivo é longo demais para o
  QPDF (mais de 240 caracteres) ou tem emoji.
- Reparar: um PDF só com restrições do autor é reparado sem a senha dele e sai com as mesmas
  restrições. Um arquivo danificado que só se revela protegido durante o reparo faz a tela
  pedir a senha. Arquivo que perdeu o final: o resultado é regravado por inteiro e conferido;
  se as páginas ficaram ilegíveis (caso do arquivo com senha, cuja proteção ficava no final
  perdido), o reparo é recusado em vez de entregar páginas vazias. Em lote, cada arquivo que
  tinha problemas aparece no resumo com o número de páginas que restou, para conferência.
- Office em PDF: usa o Word, o Excel e o PowerPoint do computador, por automação (COM). Aceita
  doc, docx, docm, dot(x/m), rtf, odt; xls, xlsx, xlsm, xlsb, xlt(x/m), ods, csv; ppt, pptx,
  pptm, pps(x/m), pot(x/m), odp. Um arquivo vai para onde o usuário escolher; vários vão para uma
  pasta, um PDF para cada, com o mesmo nome. Cada programa abre uma vez e serve o lote inteiro.
  - O original é aberto só para leitura, com macros desligadas e sem entrar na lista de recentes.
    O PowerPoint sempre recebe uma cópia: ele é um só por usuário, e abrir o mesmo caminho que o
    usuário tem aberto devolveria a apresentação dele, que seria fechada no fim.
  - Comentários e alterações controladas do Word não vão para o PDF (ele mostra o texto como
    ficaria com as alterações aceitas). Planilhas e slides ocultos ficam de fora. Em todos esses
    casos o resumo avisa.
  - Excel: opção de encaixar a largura de cada planilha numa página (só no PDF; a planilha não
    muda). CSV é lido como no Excel do usuário (ponto e vírgula, vírgula decimal).
  - Arquivo com senha é recusado com orientação, sem abrir janela pedindo a senha. Os novos
    (docx, xlsx, pptx) são reconhecidos antes de abrir; os antigos (doc, xls) pela recusa do
    Office. Um ppt antigo com senha faz o PowerPoint pedir a senha numa janela.
  - Cada arquivo tem 5 minutos; passado isso, ou se o usuário cancelar, o programa aberto pelo
    app é encerrado e o próximo arquivo abre outro. O PowerPoint do usuário nunca é encerrado:
    nele o cancelamento só vale ao fim do arquivo em andamento.
  - No fim, o app fecha o que abriu e encerra o que não fechar sozinho (o Excel costuma ficar
    aberto sem janela depois de mandado sair). Se o usuário abriu um documento dele no programa
    do app durante a conversão, esse programa fica aberto, visível e com as configurações dele.
    Se o app fechar no meio, o Windows encerra o Office aberto por ele.
  - O resultado é conferido (o PDF precisa abrir) antes de ir para o destino.
- Imagem em PDF: aceita JPG, PNG e BMP, uma imagem por página. O JPG é embutido como está, sem
  nova compressão. A orientação gravada pela câmera (EXIF, inclusive as espelhadas) é
  respeitada. PNG de 1 ou 2 bits, de 16 bits por cor e alguns entrelaçados não são lidos: o
  app recusa e orienta a salvar de novo como PNG comum ou JPG. HEIC, TIFF e WebP ficam de fora.

### Pendências

- `LICENSE` (AGPL-3.0), `AVISOS-DE-TERCEIROS.md` e `licencas\Apache-2.0.txt` (por causa do QPDF)
  estão no repositório, e a tela "Sobre" mostra a licença e os componentes de terceiros.
  O código-fonte está publicado em https://github.com/rofesi-prog/multitarefa-pdf (desde
  20/12/2026), e a tela "Sobre" mostra esse endereço, como a AGPL exige.
- Política de privacidade: [`PRIVACIDADE.md`](PRIVACIDADE.md). O endereço dela no GitHub vai na
  página da Store e no link da tela "Sobre"; se o arquivo mudar de nome, os dois quebram.
- PDF de proteção antiga (128 bits) cuja senha tem símbolo fora do alfabeto ocidental (€, –):
  o QPDF não consegue usar a senha. Proteger, Comprimir e as conversões explicam isso e
  orientam a tirar a senha no programa que criou o arquivo; o app não contorna.
- Tamanho: o app referencia só as partes do Windows App SDK que usa (sem IA, ML, Busca e
  Widgets), o que tirou 59 MB da pasta compilada (de 286 para 227 MB em Debug x64). O pacote
  MSIX Release x64 com essa lista tem 108 MB (274 MB instalado) e funciona; ver "Pacote MSIX".
- PDFium está baixado em `.tools\pdfium` (fora do git) e ficou sem uso: as miniaturas usam o
  leitor do Windows e o PDF em imagem usa o Ghostscript. Pode ser apagado.
- Encadeamento automático (uma sequência salva de etapas aplicada a um lote) não foi feito.

### Protótipo de validação

- .NET 10 SDK: na máquina atual está instalado normalmente (`dotnet` no PATH); na anterior
  ficava em `C:\dotnet`, fora do PATH.
- `prototipos/ValidacaoMsix` + `prototipos/Auxiliar`: app WinUI 3 que testa identidade de
  pacote, um executável auxiliar e a automação do Word/Excel. Grava o resultado em
  `Documentos\ValidacaoMsix-resultado.txt`.
- Confirmado em 19/12/2026, com identidade de pacote: o app inicia o auxiliar e conversa
  com ele em JSON. O pacote foi registrado a partir da pasta compilada, onde a pasta do
  app é gravável; instalado pela Store ela é somente leitura.
- Confirmado em 20/12/2026, num PC com Office 16 (Microsoft 365): a partir do pacote, o app
  abre Word, Excel e PowerPoint por automação, e Word e Excel geram PDF com `ExportAsFixedFormat`.
- Achado: depois de `Quit()`, o Excel ficou aberto em segundo plano (`EXCEL.EXE /automation`,
  sem janela). A ferramenta Office em PDF trata isso: libera os objetos e, se o processo
  continuar vivo, encerra-o.
- Falta confirmar: a certificação da Store e a instalação do pacote assinado.
- O Modo de Desenvolvedor do Windows foi ligado nas duas máquinas para os testes.
- Na máquina anterior, `dotnet run` falhava porque a ferramenta `winapp` procura `dotnet` no
  PATH; o script abaixo funciona nas duas.

Compilar: `dotnet build prototipos\ValidacaoMsix -c Debug -p:Platform=x64`
Rodar empacotado: `prototipos\rodar-empacotado.ps1`

### Pacote MSIX

Conferido em 20/12/2026 com o pacote Release x64 do app, sem assinatura. O `.msix` foi extraído com
`makeappx unpack` e registrado com `Add-AppxPackage -Register`, para rodar exatamente os arquivos do
pacote com identidade de pacote. O `uitest14.ps1 -Aumid` passou todos os fluxos de Office em PDF:
um arquivo, lote com arquivo protegido e falso, encadeamento com Juntar e cancelar. Os PDFs saíram
com as páginas certas, nenhum programa do Office ficou aberto e não sobrou nada na pasta temporária,
nem na área privada do pacote. O app não gravou nada na própria pasta de instalação, que na Store
é somente leitura. Ghostscript e QPDF estão dentro do pacote, em `motores`.

Conferido de novo depois do visual novo (mesmo dia, mesmo método): o `uitest14.ps1 -Aumid` passou
outra vez, e o `visual.ps1 -Aumid` fotografou todas as telas do app instalado nos temas claro e
escuro, sem diferença em relação à compilação comum. O ícone novo aparece na barra de título, na
tela Sobre e na barra de tarefas. No app instalado o tema fica na área privada do pacote
(`%LOCALAPPDATA%\Packages\<família do pacote>\LocalCache\Local\MultitarefaPDF\preferencias.json`),
que o Windows apaga ao desinstalar.

Pacote de envio para a Store (20/12/2026): 1.0.0.0, só x64, família Windows.Desktop. Aprovado
no Windows App Certification Kit (22 de 24 testes; os 2 que falharam são opcionais e só
apontam bibliotecas de terceiros). Gerar:
`dotnet build src\App -c Release -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true -p:UapAppxPackageBuildMode=StoreUpload -p:AppxBundle=Never -p:AppxSymbolPackageEnabled=false -p:AppxPackageDir=<pasta>\`
(sem `AppxSymbolPackageEnabled=false` a compilação falha por falta do `mspdbcmf.exe` do Visual
Studio). Textos e capturas da página da loja ficam em `loja\`.

Gerar o pacote de teste:
`dotnet build src\App -c Release -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true -p:AppxBundle=Never`
(sai em `src\App\AppPackages`, que fica fora do git).

## Estrutura planejada

```
src/
  App/          Interface WinUI 3 (.NET 10), empacotada em MSIX
  Core/         Orquestrador e contratos dos motores (sem dependência de interface)
  Engines/      Um adaptador por motor (QPDF, PDFium, PDFsharp, Ghostscript, Office)
prototipos/
  ValidacaoMsix/  Protótipo: Word por automação e executável auxiliar a partir do pacote
tests/
```

## Validações pendentes antes do desenvolvimento

1. Protótipo MSIX que abre o Word por automação e inicia um executável auxiliar do pacote.
2. Conferir a licença do componente de layout do PyMuPDF 2.x (até lá, usar a linha 1.x).
3. Confirmar o registro gratuito de conta individual na Microsoft Store para o Brasil.
4. Comparar com PDF24 Creator, PDFgear e Stirling-PDF na rotina do escritório.

## Fases

1. Núcleo (17 ferramentas): organizar, comprimir, reparar, imagem e Office para PDF,
   PDF para imagem e texto, numerar, marca d'água, cabeçalho e rodapé, senha, carimbos.
2. Conversões e escritório (7): OCR, PDF/A, HTML para PDF, PDF para Word e Excel,
   recibo com extenso, renomear em lote.
3. Edição (5): anotar, formulários, tarja de dados sensíveis, comparar versões,
   corrigir texto e imagens.

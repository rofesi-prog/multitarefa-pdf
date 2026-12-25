# Como continuar em outra máquina

Este arquivo acompanha o zip de transferência. O estado do projeto, as regras e as pendências
estão no `README.md`; aqui fica só o que é preciso para retomar o trabalho.

## O que há no zip

- O projeto inteiro (`src`, `tests`, `prototipos`, licenças, `README.md`), sem as pastas
  geradas na compilação (`bin`, `obj`, `.vs`).
- `.tools\motores`: Ghostscript 10.08.1 e QPDF 12.4.3. Fica fora do Git e é obrigatória: sem
  ela o app avisa que falta o componente e boa parte dos testes falha.
- `testes-de-interface`: os scripts de automação da interface e os arquivos de teste.
- `memoria`: a conversa completa da sessão em que o projeto foi construído (`conversa.jsonl`).
  Fica só no PC, fora do git (`.gitignore`), e não vai para o repositório público.
  A pasta de memória do assistente estava vazia: o que ele sabe do projeto está no `README.md`,
  neste arquivo e na conversa.

Não foram incluídos: os instaladores baixados (`.tools\downloads`), as cópias de instalação do
Ghostscript e do QPDF (`.tools\gs`, `.tools\qpdf`) e o PDFium (`.tools\pdfium`), que ficou sem uso.

## Preparar a outra máquina

1. Extraia o zip numa pasta de caminho curto, de preferência `C:\Projeto_pessoal`.
2. Instale o SDK do .NET 10. Nesta máquina ele estava em `C:\dotnet`, fora do PATH; se na
   outra estiver instalado normalmente, troque `C:\dotnet\dotnet.exe` por `dotnet` nos comandos.
3. Ligue o Modo de Desenvolvedor do Windows se for rodar o app empacotado.
4. Confira:
   - `dotnet test tests\Core.Tests` deve passar os 244 testes.
   - `dotnet build src\App -c Debug -p:Platform=x64` deve compilar sem erros.
   - O app fica em `src\App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\MultitarefaPdf.App.exe`.

## Git

Repositório público: https://github.com/rofesi-prog/multitarefa-pdf (remoto `origin`, ramo
`main`, desde 20/12/2026). O nome e o e-mail do autor gravados nos commits ficam públicos.
O `.gitattributes` marca PDFs, imagens e arquivos do Office como binários; sem ele, o git
trocaria as quebras de linha de alguns PDFs de teste e os corromperia.

## O que falta

- Office em PDF está pronto (20/12/2026, num PC com Office 16). Os testes dele precisam do Office
  instalado; sem ele, terminam sem verificar nada.
- O pacote MSIX Release x64 (com a lista reduzida do Windows App SDK) foi conferido em
  20/12/2026 com Office em PDF; ver "Pacote MSIX" no `README.md`. Falta testar instalando o
  pacote assinado, como a Store fará.
- Publicação na Store: a conta no Partner Center existe e o nome está reservado. Store ID
  `9N6M2MCQ1XLB` (página: https://apps.microsoft.com/detail/9N6M2MCQ1XLB). A identidade do
  `Package.appxmanifest` (Name, Publisher `CN=31E28ACF-73FE-4A9C-970D-AB135A857C6B`,
  PublisherDisplayName) foi conferida com a do Partner Center em 20/12/2026, e a família do pacote
  é `RodrigoFerreiraSilva.MultitarefaPDF_r1setxzbp1nc2`. Pacote de envio 1.0.0.0 x64 gerado em
  20/12/2026 (`loja\pacote`, fora do git) e aprovado no Windows App Certification Kit (resultado
  geral PASS; os dois testes que falharam são opcionais e apontam arquivos do Windows App SDK, do
  .NET e do Ghostscript, não código do app). Textos e capturas da página da loja em `loja\`.
  Envio 1 (versão 1.0.0.0) feito no Partner Center em 20/12/2026 e reprovado no mesmo dia por um
  único motivo: o termo de pesquisa "word para pdf" é título de produto de terceiros (política
  10.1.3). O pacote não teve apontamentos. Termo trocado por "numerar páginas" em
  `loja\textos.md`; falta trocar no Partner Center e reenviar, com o mesmo pacote.
  Próximas versões: subir o número (1.0.1.0, 1.1.0.0…), gerar outro `.msixupload` e criar um
  novo envio trocando só o pacote. A política de privacidade está pronta
  (`PRIVACIDADE.md`).
- Encadeamento automático (uma sequência salva aplicada a um lote).
- Testes pela interface que não foram feitos: arrastar e soltar, cancelar e as opções não
  padrão de várias telas.

## Testes de interface

Os scripts em `testes-de-interface` são PowerShell com UIAutomation. Os mais recentes:

- `uitest11.ps1`: lote, encadeamento e avisos de PDF/A e de assinatura.
- `uitest12.ps1`: miniaturas, extrair e reordenar.
- `uitest13.ps1`: dividir por intervalos, comprimir até um tamanho e PDF com senha.
- `uitest14.ps1`: Office em PDF (um arquivo, lote com arquivo protegido e falso, encadeamento com
  Juntar e cancelar). Usa `dados\office` (gerados pelo próprio Office) e precisa do Office.
  Com `-Aumid <família do pacote>!App` no lugar de `-Exe`, abre o app empacotado instalado.
- `capturas-loja.ps1`: capturas de 1366x768 para a página da Store (`-Aumid ... -Tema Claro|Escuro`).
- `visual.ps1`: fotografa todas as telas (`-Saida <pasta> -Prefixo <nome> -Tema Claro|Escuro`;
  `-Aumid` no lugar de `-Exe` para o app empacotado),
  usado na auditoria visual. Com `-Tema`, troca o tema em Configurações e volta ao do Windows no fim.

Ícone: para trocar, substitua `arte\icone.png` e `arte\icone-simples.png` (1024x1024, fundo
transparente) e rode `scripts\gerar-icones.ps1`. A arte atual foi feita pelo Rodrigo num app de
imagem (20/12/2026); o fundo vinha com opacidade de 99% e pontos soltos, corrigidos antes de salvar.

Na compilação comum (sem pacote), só `Logo-256.png`, `Logo-Barra.png` e `AppIcon.ico` vão para a pasta do app; os
demais ícones só existem no pacote MSIX.

Os anteriores a `uitest11` procuram o botão "Escolher arquivo", que nas ferramentas com lote
passou a se chamar "Escolher arquivos"; precisam desse ajuste para rodar de novo.

Uso: `powershell -ExecutionPolicy Bypass -File uitest11.ps1 -Exe <caminho do exe> -Dados <pasta dados>`.
Os scripts gravam capturas e resultados na pasta `ver`, ao lado de `dados` (crie-a vazia antes).
Arquivos salvos pelo diálogo "Salvar como" vão para Documentos com o nome sugerido. As senhas
que aparecem nos scripts são valores inventados para teste.

## Para o assistente que continuar

- Responder em português do Brasil.
- Só fazer commit quando pedido.
- Fluxo que funcionou: implementar, testar pela interface com automação, revisar com agentes
  (cada achado conferido por um verificador), corrigir o que for confirmado e atualizar o README.

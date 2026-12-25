# Textos para o Partner Center

Página da loja em **Português (Brasil)**. Cada bloco vai no campo de mesmo nome. Os limites entre
parênteses são os do Partner Center.

---

## Descrição (até 10.000 caracteres)

Multitarefa PDF reúne as ferramentas de PDF do dia a dia num só app, gratuito e sem anúncios.
Tudo é feito no seu computador: os arquivos nunca são enviados para a internet, e o app funciona
sem conexão e sem criar conta.

O que dá para fazer:

ORGANIZAR
• Juntar vários PDFs num só, na ordem que você escolher
• Dividir um PDF a cada tantas páginas ou por intervalos
• Extrair páginas para um PDF novo
• Excluir páginas
• Reordenar páginas, vendo as miniaturas
• Girar páginas em 90, 180 ou 270 graus

OTIMIZAR
• Comprimir PDF por nível de qualidade ou até caber num tamanho
• Reparar PDF que não abre ou dá erro

CONVERTER
• PDF em imagem (PNG ou JPG)
• PDF em texto (.txt)
• Imagem em PDF (fotos e digitalizações)
• Office em PDF: documentos do Word, planilhas do Excel e apresentações do PowerPoint, usando o
  Office instalado no computador

EDITAR
• Numerar páginas
• Marca d'água
• Cabeçalho e rodapé
• Carimbar, com dizeres como PAGO, RECEBIDO ou APROVADO, e data ou nome

PROTEGER
• Proteger com senha para abrir e limitar impressão, cópia e alteração (AES de 256 bits)

E ainda:
• Aplique a mesma ferramenta em vários arquivos de uma vez
• Mande o resultado de uma ferramenta direto para outra (por exemplo: converter do Word e depois
  juntar)
• Abre PDFs protegidos por senha, quando você sabe a senha
• O arquivo original nunca é alterado: o resultado é sempre um arquivo novo
• Tema claro, escuro ou igual ao do Windows

Privacidade: o app não coleta dados, não tem telemetria e só guarda a sua escolha de tema.

Software livre: o Multitarefa PDF é distribuído sob a licença AGPL-3.0. O código-fonte está em
https://github.com/rofesi-prog/multitarefa-pdf

Office em PDF precisa do Microsoft Word, Excel ou PowerPoint instalados no computador. As demais
ferramentas funcionam sem o Office.

---

## Descrição curta (até 1.000 caracteres)

Junte, divida, comprima, converta, numere, carimbe e proteja PDFs no seu computador, sem enviar
arquivos para a internet. Gratuito, sem anúncios e sem conta.

---

## Novidades desta versão (até 1.500 caracteres)

Primeira versão, com 17 ferramentas de PDF, lote, encadeamento entre ferramentas e tema claro ou
escuro.

---

## Recursos do produto (até 20 itens, 200 caracteres cada)

1. Juntar, dividir, extrair, excluir, reordenar e girar páginas
2. Comprimir PDF por qualidade ou até um tamanho
3. Reparar PDF danificado
4. Converter Word, Excel e PowerPoint em PDF
5. Converter PDF em imagem ou em texto, e imagens em PDF
6. Numerar páginas, marca d'água, cabeçalho e rodapé
7. Carimbar com PAGO, RECEBIDO, APROVADO e outros
8. Proteger com senha (AES de 256 bits)
9. Vários arquivos de uma vez e encadeamento entre ferramentas
10. Tudo no seu computador: nada é enviado para a internet
11. Tema claro, escuro ou igual ao do Windows
12. Gratuito, sem anúncios e de código aberto

---

## Termos de pesquisa (até 7)

1. juntar pdf
2. comprimir pdf
3. dividir pdf
4. numerar páginas
5. senha pdf
6. editar pdf
7. converter pdf

Não usar "word para pdf": a Store reprovou o envio 1 por esse termo (política 10.1.3), porque é
título de um produto de outra empresa. Os termos não podem ser nomes de apps ou marcas de terceiros.

---

## Direitos autorais e marca comercial

© 2026 Rodrigo Ferreira Silva

## Termos de licença adicionais

Este app é software livre, distribuído sob a GNU Affero General Public License, versão 3
(AGPL-3.0). Você pode usar, estudar, modificar e redistribuir o app nos termos dessa licença.
Texto da licença e código-fonte: https://github.com/rofesi-prog/multitarefa-pdf

O app inclui o Ghostscript (AGPL-3.0, Artifex Software), o QPDF (Apache License 2.0) e o PDFsharp
(AGPL-3.0). A lista completa está na tela "Sobre o app".

---

## Capturas de tela (pasta `loja\capturas`, todas com 1366x768)

Ordem sugerida, alternando os temas (a primeira aparece em destaque):

1. `claro-1-inicio.png`: tela inicial
2. `escuro-2-juntar.png`: Juntar PDF com três arquivos
3. `claro-4-carimbar.png`: Carimbar com as opções
4. `escuro-3-comprimir.png`: Comprimir PDF
5. `claro-6-configuracoes.png` ou `escuro-6-configuracoes.png`: escolha de tema
6. `escuro-1-inicio.png`: tela inicial no escuro

As de busca (`*-5-busca.png`) são opcionais. Legenda de cada captura (opcional, até 200
caracteres): use o título da ferramenta, por exemplo "Junte vários PDFs na ordem que quiser".

## Logo da loja

`loja\logo-300.png` (300x300) no campo de logotipo 1:1. Se algum campo pedir imagem maior, use
`arte\icone.png` (1024x1024).

---

## Propriedades

- Categoria: **Produtividade**
- Política de privacidade: https://github.com/rofesi-prog/multitarefa-pdf/blob/main/PRIVACIDADE.md
- Site: https://github.com/rofesi-prog/multitarefa-pdf
- Contato de suporte: https://github.com/rofesi-prog/multitarefa-pdf/issues
- Requisitos do sistema, observações adicionais: "Office em PDF precisa do Microsoft Word, Excel
  ou PowerPoint instalados. As demais ferramentas funcionam sem o Office."

## Classificação etária (questionário IARC)

O app não é jogo, não tem violência, conteúdo sexual, linguagem imprópria, drogas nem jogos de
azar, não troca mensagens entre usuários, não compartilha localização, não tem compras e não
acessa a internet. Responda "não" a essas perguntas.

---

## Opções de envio: por que o app usa runFullTrust (em inglês, para quem certifica)

The app is a desktop (WinUI 3 / Windows App SDK) application. runFullTrust is needed because:
(1) it runs the bundled command-line engines Ghostscript and QPDF, shipped inside the package, to
compress, repair, encrypt and render PDF files; (2) the "Office to PDF" tool automates the
Microsoft Word, Excel and PowerPoint already installed on the user's computer, through COM, to
save documents as PDF; (3) it reads and writes files the user picks anywhere on disk. The app
does not access the network, collects no data and has no background tasks.

## Notas para certificação (em inglês)

The app works fully offline and needs no account or sign-in. The UI is in Portuguese (Brazil).
To test: open any tool from the home screen, choose a PDF and click the button at the bottom
right; the result is saved as a new file and the original is never changed. "Office em PDF"
(Office to PDF) requires Microsoft Word, Excel or PowerPoint installed; on a machine without
Office it shows a message saying Office was not found, which is expected. The theme option is in
the gear button on the home screen.

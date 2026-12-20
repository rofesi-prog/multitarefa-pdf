# Avisos de terceiros

O Multitarefa PDF é software livre, distribuído sob a GNU Affero General Public
License, versão 3 (AGPL-3.0). O texto completo está no arquivo [LICENSE](LICENSE).

O app inclui ou usa os componentes abaixo, cada um com a sua própria licença.

## Componentes distribuídos junto com o app

| Componente | Versão | Para que serve | Licença | Origem |
|---|---|---|---|---|
| Ghostscript | 10.08.1 | Comprimir PDF, PDF em imagem e PDF em texto | AGPL-3.0 | Artifex Software, Inc. — https://ghostscript.com |
| QPDF | 12.4.3 | Reparar PDF, Proteger com senha e abrir PDFs com senha para as outras ferramentas | Apache-2.0 | Jay Berkenbilt e colaboradores — https://qpdf.org |
| PDFsharp | 6.5.1 | Juntar, dividir, extrair, excluir, reordenar e girar páginas; numerar, marca d'água, cabeçalho e rodapé, carimbar, imagem em PDF e proteger | AGPL-3.0-only (como declarado no pacote NuGet) | https://docs.pdfsharp.net |
| Windows App SDK / WinUI 3 | 2.7.2 | Interface do app | Termos de Licença de Software da Microsoft (arquivo `license.txt` do pacote) | https://github.com/microsoft/windowsappsdk |
| Bibliotecas de runtime do Visual C++ | as que acompanham o QPDF | Necessárias para o QPDF rodar | Termos de redistribuição da Microsoft | Microsoft Corporation |

O texto da Apache License 2.0 está em [licencas/Apache-2.0.txt](licencas/Apache-2.0.txt).
No pacote instalado, cada motor leva a sua licença na própria pasta
(`motores\gs\LICENCA-AGPL.txt` e `motores\qpdf\LICENCA-Apache-2.0.txt`).

O Ghostscript e o QPDF rodam como programas separados, chamados pelo app; não são
alterados. O Ghostscript traz também fontes, perfis de cor e bibliotecas de
terceiros, descritos na documentação dele.

## Código-fonte

- Multitarefa PDF: este repositório.
- Ghostscript: https://github.com/ArtifexSoftware/ghostpdl-downloads/releases
- QPDF: https://github.com/qpdf/qpdf
- PDFsharp: https://github.com/empira/PDFsharp

## Usados só no desenvolvimento (não vão no pacote)

| Componente | Licença |
|---|---|
| xunit 2.9.3 | Apache-2.0 |
| .NET SDK | MIT |

## Pendências

- Acrescentar o PDFium (BSD de 3 cláusulas / Apache-2.0) quando ele passar a ser usado.
- Manter a tela "Sobre" do app (`src\App\SobrePage.xaml.cs`) igual a esta lista quando um componente mudar.

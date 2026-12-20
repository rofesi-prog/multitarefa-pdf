using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;

namespace MultitarefaPdf.Core;

/// <summary>
/// Base das ferramentas que escrevem por cima das páginas (numerar, marca d'água, cabeçalho e
/// rodapé): abre o documento, entrega cada página pronta para desenhar "como o leitor a mostra"
/// e grava o arquivo novo.
/// </summary>
internal static class DesenhoPdf
{
    private const string Fonte = "Arial";

    static DesenhoPdf()
    {
        // O texto usa uma fonte do Windows, e só o trecho usado dela vai dentro do PDF.
        if (OperatingSystem.IsWindows())
        {
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }
    }

    internal static XFont NovaFonte(double tamanho, bool negrito = false) =>
        new(Fonte, tamanho, negrito ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    /// <summary>
    /// Abre a entrada, chama <paramref name="desenhar"/> com o documento que será gravado e grava
    /// em <paramref name="saida"/>. O original não é alterado.
    /// </summary>
    internal static T Aplicar<T>(ArquivoPdf entrada, string saida, Func<PdfDocument, T> desenhar, Action<int>? validarTotal = null)
    {
        OrganizadorPdf.RecusarSaidaIgualAEntrada(saida, [entrada.Caminho]);
        using var origem = OrganizadorPdf.AbrirParaManterTudo(entrada);
        var total = origem.Documento.PageCount;
        validarTotal?.Invoke(total);
        var resultado = origem.Editavel ? origem.Documento : OrganizadorPdf.Montar(origem.Documento, Enumerable.Range(1, total).ToList());
        try
        {
            var retorno = desenhar(resultado);
            OrganizadorPdf.Gravar(resultado, saida);
            return retorno;
        }
        finally
        {
            if (!origem.Editavel)
            {
                resultado.Dispose();
            }
        }
    }

    /// <summary>
    /// Arquivos em versão antiga do PDF (1.3 ou menos) não conhecem transparência: sem subir a
    /// versão, o que é desenhado translúcido sairia opaco, cobrindo o conteúdo.
    /// </summary>
    internal static void PermitirTransparencia(PdfDocument documento)
    {
        if (documento.Version < 14)
        {
            documento.Version = 14;
        }
    }

    /// <summary>
    /// Arruma um texto digitado ou colado: tabulação vira espaço, caracteres invisíveis (comuns em
    /// texto copiado da internet) saem, e letra com acento separado vira a letra acentuada.
    /// </summary>
    internal static string Limpar(string? texto)
    {
        var limpo = new System.Text.StringBuilder();
        foreach (var c in (texto ?? "").Replace('\t', ' ').Normalize())
        {
            if (char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator
                or System.Globalization.UnicodeCategory.ParagraphSeparator))
            {
                limpo.Append(c);
            }
        }

        return limpo.ToString().Trim();
    }

    /// <summary>
    /// Recusa texto que não pode ser escrito numa linha da página. <paramref name="oQue"/> entra
    /// na frase já com a preposição: "da marca d'água", "do cabeçalho ou rodapé".
    /// </summary>
    internal static void ValidarTexto(string texto, string oQue, int maximo, bool negrito = false)
    {
        if (texto.Length > maximo)
        {
            throw new ErroPdfException($"O texto {oQue} é longo demais: o limite é de {maximo} caracteres.");
        }

        if (texto.Any(char.IsControl))
        {
            throw new ErroPdfException($"O texto {oQue} precisa caber em uma linha só.");
        }

        if (texto.Any(char.IsSurrogate))
        {
            throw new ErroPdfException($"O texto {oQue} tem um símbolo (emoji, por exemplo) que a letra usada não tem. Tire esse símbolo.");
        }

        // Sem isto, o símbolo que a letra não tem sairia como um quadradinho vazio.
        var fonte = NovaFonte(10, negrito);
        foreach (var c in texto)
        {
            if (GlyphHelper.GlyphIndexFromCodePoint(c, fonte) == 0)
            {
                throw new ErroPdfException($"O texto {oQue} tem um símbolo ({c}) que a letra usada não tem. Tire esse símbolo.");
            }
        }
    }

    /// <summary>
    /// Prepara a página para receber desenho por cima do conteúdo. O ponto (0, 0) é o canto de
    /// cima, à esquerda, da área que o leitor mostra, já considerando recorte e giro da página;
    /// a largura e a altura devolvidas são as dessa área vista.
    /// </summary>
    internal static XGraphics Abrir(PdfPage pagina, out double larguraVista, out double alturaVista)
    {
        // Área visível da página, antes do giro: o recorte (se houver) limitado à área total, como
        // os leitores fazem. As caixas são postas em ordem porque o PDF aceita cantos invertidos.
        var total = EmOrdem(pagina.MediaBox);
        pagina.MediaBox = total;

        // Só lê o recorte se ele existir: consultar a propriedade numa página sem recorte cria um
        // recorte vazio, e a página inteira some no leitor.
        var visivel = total;
        if (pagina.Elements.ContainsKey("/CropBox"))
        {
            var recorte = EmOrdem(pagina.CropBox);
            var comum = new PdfRectangle(
                new XPoint(Math.Max(recorte.X1, total.X1), Math.Max(recorte.Y1, total.Y1)),
                new XPoint(Math.Min(recorte.X2, total.X2), Math.Min(recorte.Y2, total.Y2)));
            if (comum.Width > 0 && comum.Height > 0)
            {
                visivel = comum;
            }
        }

        // O PDFsharp desenha contando a partir do ponto (0, altura total) do arquivo, mesmo quando a
        // área total da página não começa em zero; por isso as posições abaixo são absolutas.
        var esquerda = visivel.X1;
        var topo = total.Height - visivel.Y2;
        var largura = visivel.Width;
        var altura = visivel.Height;

        FecharEstadosAbertos(pagina);
        var desenho = XGraphics.FromPdfPage(pagina, XGraphicsPdfPageOptions.Append);
        desenho.TranslateTransform(esquerda, topo);

        // Página girada: o desenho é feito no sistema "em pé" do leitor, para o texto não sair de lado.
        var giro = ((pagina.Rotate % 360) + 360) % 360;
        (larguraVista, alturaVista) = giro is 90 or 270 ? (altura, largura) : (largura, altura);
        switch (giro)
        {
            case 90:
                desenho.TranslateTransform(0, altura);
                desenho.RotateTransform(-90);
                break;
            case 180:
                desenho.TranslateTransform(largura, altura);
                desenho.RotateTransform(180);
                break;
            case 270:
                desenho.TranslateTransform(largura, 0);
                desenho.RotateTransform(90);
                break;
        }

        return desenho;
    }

    private static PdfRectangle EmOrdem(PdfRectangle caixa) => new(
        new XPoint(Math.Min(caixa.X1, caixa.X2), Math.Min(caixa.Y1, caixa.Y2)),
        new XPoint(Math.Max(caixa.X1, caixa.X2), Math.Max(caixa.Y1, caixa.Y2)));

    /// <summary>
    /// Um conteúdo mal formado pode abrir um estado gráfico ("q") e não fechá-lo ("Q"); o desenho
    /// herdaria a escala e a posição que estivessem valendo. Aqui os "Q" que faltam são acrescentados.
    /// </summary>
    private static void FecharEstadosAbertos(PdfPage pagina)
    {
        try
        {
            var abertos = 0;
            var sobrando = 0;
            foreach (var item in ContentReader.ReadContent(pagina))
            {
                if (item is COperator operador)
                {
                    if (operador.OpCode.OpCodeName == OpCodeName.q)
                    {
                        abertos++;
                    }
                    else if (operador.OpCode.OpCodeName == OpCodeName.Q)
                    {
                        if (abertos > 0)
                        {
                            abertos--;
                        }
                        else
                        {
                            sobrando++;
                        }
                    }
                }
            }

            // Um "Q" sem "q" antes desfaria a proteção que o PDFsharp põe em volta do conteúdo.
            if (sobrando > 0)
            {
                pagina.Contents.PrependContent().CreateStream(System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("q ", sobrando))));
            }

            if (abertos > 0)
            {
                pagina.Contents.AppendContent().CreateStream(System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("Q ", abertos))));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Conteúdo que o leitor não entende: a página segue como está.
        }
    }
}

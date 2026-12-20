using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core;

/// <summary>Canto ou centro da página em que o número é escrito.</summary>
public enum PosicaoNumero
{
    InferiorEsquerda,
    InferiorCentro,
    InferiorDireita,
    SuperiorEsquerda,
    SuperiorCentro,
    SuperiorDireita,
}

/// <summary>Texto escrito em cada página.</summary>
public enum FormatoNumero
{
    /// <summary>"3"</summary>
    Numero,

    /// <summary>"3 de 10"</summary>
    NumeroDeTotal,

    /// <summary>"Página 3"</summary>
    PaginaNumero,

    /// <summary>"Página 3 de 10"</summary>
    PaginaNumeroDeTotal,
}

/// <summary>Como numerar. Tamanho da fonte e margem são em pontos (72 pontos = 1 polegada; 28 pontos ≈ 1 cm).</summary>
/// <param name="PrimeiroNumero">Número escrito na primeira página numerada.</param>
/// <param name="APartirDaPagina">Primeira página do documento que recebe número; as anteriores (capa, por exemplo) ficam sem.</param>
public sealed record OpcoesNumeracao(
    PosicaoNumero Posicao = PosicaoNumero.InferiorCentro,
    FormatoNumero Formato = FormatoNumero.Numero,
    int PrimeiroNumero = 1,
    int APartirDaPagina = 1,
    double TamanhoFonte = 10,
    double Margem = 28);

/// <summary>
/// Ferramenta Numerar páginas. Escreve o número por cima do conteúdo, em preto, e grava um
/// arquivo novo; o original não é alterado.
/// </summary>
public static class NumeradorPdf
{
    /// <summary>Numera as páginas e devolve quantas receberam número.</summary>
    public static int Numerar(ArquivoPdf entrada, OpcoesNumeracao opcoes, string saida) => OrganizadorPdf.Executar(() =>
    {
        if (opcoes.TamanhoFonte is < 6 or > 72 || double.IsNaN(opcoes.TamanhoFonte))
        {
            throw new ErroPdfException("O tamanho da letra precisa ficar entre 6 e 72.");
        }

        if (opcoes.Margem is < 0 or > 300 || double.IsNaN(opcoes.Margem))
        {
            throw new ErroPdfException("A distância da borda precisa ficar entre 0 e 300 pontos.");
        }

        if (opcoes.PrimeiroNumero is < 0 or > 999_999)
        {
            throw new ErroPdfException("O primeiro número precisa ficar entre 0 e 999999.");
        }

        return DesenhoPdf.Aplicar(
            entrada,
            saida,
            documento =>
            {
                var total = documento.PageCount;
                var numeradas = total - opcoes.APartirDaPagina + 1;
                var ultimo = opcoes.PrimeiroNumero + numeradas - 1;
                var fonte = DesenhoPdf.NovaFonte(opcoes.TamanhoFonte);
                for (var i = opcoes.APartirDaPagina - 1; i < total; i++)
                {
                    var numero = opcoes.PrimeiroNumero + (i - (opcoes.APartirDaPagina - 1));
                    Escrever(documento.Pages[i], Texto(opcoes.Formato, numero, ultimo), fonte, opcoes);
                }

                return numeradas;
            },
            total =>
            {
                if (opcoes.APartirDaPagina < 1 || opcoes.APartirDaPagina > total)
                {
                    throw new ErroPdfException($"A página {opcoes.APartirDaPagina} não existe. O documento tem {total} página(s).");
                }
            });
    });

    internal static string Texto(FormatoNumero formato, int numero, int ultimo) => formato switch
    {
        FormatoNumero.NumeroDeTotal => $"{numero} de {ultimo}",
        FormatoNumero.PaginaNumero => $"Página {numero}",
        FormatoNumero.PaginaNumeroDeTotal => $"Página {numero} de {ultimo}",
        _ => $"{numero}",
    };

    private static void Escrever(PdfPage pagina, string texto, XFont fonte, OpcoesNumeracao opcoes)
    {
        using var desenho = DesenhoPdf.Abrir(pagina, out var larguraVista, out var alturaVista);
        var medida = desenho.MeasureString(texto, fonte);
        var x = opcoes.Posicao switch
        {
            PosicaoNumero.InferiorEsquerda or PosicaoNumero.SuperiorEsquerda => opcoes.Margem,
            PosicaoNumero.InferiorDireita or PosicaoNumero.SuperiorDireita => larguraVista - opcoes.Margem - medida.Width,
            _ => (larguraVista - medida.Width) / 2,
        };

        // "y" é a linha de base do texto.
        var noTopo = opcoes.Posicao is PosicaoNumero.SuperiorEsquerda or PosicaoNumero.SuperiorCentro or PosicaoNumero.SuperiorDireita;
        var y = noTopo ? opcoes.Margem + (fonte.Size * 0.75) : alturaVista - opcoes.Margem;
        desenho.DrawString(texto, fonte, XBrushes.Black, x, y);
    }
}
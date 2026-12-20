using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core;

/// <summary>Cor do texto da marca d'água.</summary>
public enum CorMarca
{
    Cinza,
    Vermelho,
    Azul,
    Preto,
    Verde,
}

/// <summary>Como escrever a marca d'água.</summary>
/// <param name="Texto">O que escrever, em uma linha (por exemplo, "CÓPIA" ou "CONFIDENCIAL").</param>
/// <param name="Diagonal">Verdadeiro: de um canto de baixo ao canto oposto de cima. Falso: deitado, no meio da página.</param>
/// <param name="Opacidade">De 0,05 (quase invisível) a 1 (cobre o que estiver embaixo).</param>
/// <param name="Tamanho">Quanto da página o texto ocupa, de 0,2 a 0,95: fração da diagonal ou da largura.</param>
public sealed record OpcoesMarcaDagua(
    string Texto,
    bool Diagonal = true,
    double Opacidade = 0.25,
    CorMarca Cor = CorMarca.Cinza,
    double Tamanho = 0.7);

/// <summary>
/// Ferramenta Marca d'água. Escreve um texto grande e translúcido por cima de todas as páginas e
/// grava um arquivo novo; o original não é alterado.
/// </summary>
public static class MarcaDaguaPdf
{
    /// <summary>Quanto da largura e da altura da página o texto inteiro pode ocupar, para nenhuma letra ser cortada na borda.</summary>
    private const double Folga = 0.93;

    /// <summary>Confere o texto e os limites sem abrir arquivo nenhum; lança <see cref="ErroPdfException"/> com o motivo.</summary>
    public static void Validar(OpcoesMarcaDagua opcoes) => Conferir(opcoes);

    private static string Conferir(OpcoesMarcaDagua opcoes)
    {
        var texto = DesenhoPdf.Limpar(opcoes.Texto);
        if (texto.Length == 0)
        {
            throw new ErroPdfException("Escreva o texto da marca d'água.");
        }

        DesenhoPdf.ValidarTexto(texto, "da marca d'água", 60, negrito: true);
        if (double.IsNaN(opcoes.Opacidade) || opcoes.Opacidade is < 0.05 or > 1)
        {
            throw new ErroPdfException("A transparência da marca d'água está fora do limite.");
        }

        if (double.IsNaN(opcoes.Tamanho) || opcoes.Tamanho is < 0.2 or > 0.95)
        {
            throw new ErroPdfException("O tamanho da marca d'água está fora do limite.");
        }

        return texto;
    }

    /// <summary>Aplica a marca em todas as páginas e devolve quantas a receberam.</summary>
    public static int Aplicar(ArquivoPdf entrada, OpcoesMarcaDagua opcoes, string saida) => OrganizadorPdf.Executar(() =>
    {
        var texto = Conferir(opcoes);
        var tinta = new XSolidBrush(XColor.FromArgb((int)Math.Round(opcoes.Opacidade * 255), Tom(opcoes.Cor)));

        return DesenhoPdf.Aplicar(entrada, saida, documento =>
        {
            if (opcoes.Opacidade < 1)
            {
                DesenhoPdf.PermitirTransparencia(documento);
            }

            foreach (var pagina in documento.Pages.Cast<PdfPage>())
            {
                Escrever(pagina, texto, tinta, opcoes);
            }

            return documento.PageCount;
        });
    });

    internal static XColor Tom(CorMarca cor) => cor switch
    {
        CorMarca.Vermelho => XColor.FromArgb(200, 30, 30),
        CorMarca.Azul => XColor.FromArgb(30, 70, 180),
        CorMarca.Verde => XColor.FromArgb(20, 130, 60),
        CorMarca.Preto => XColor.FromArgb(0, 0, 0),
        _ => XColor.FromArgb(128, 128, 128),
    };

    private static void Escrever(PdfPage pagina, string texto, XBrush tinta, OpcoesMarcaDagua opcoes)
    {
        using var desenho = DesenhoPdf.Abrir(pagina, out var largura, out var altura);

        // O texto corre pela diagonal (ou pela largura) e ocupa a fração pedida desse comprimento.
        var comprimento = opcoes.Diagonal ? Math.Sqrt((largura * largura) + (altura * altura)) : largura;
        var modelo = DesenhoPdf.NovaFonte(100, negrito: true);
        var medida = desenho.MeasureString(texto, modelo);
        if (medida.Width <= 0)
        {
            throw new ErroPdfException("O texto da marca d'água não tem nada que possa ser escrito.");
        }

        // Além disso, a letra só cresce até o texto inteiro, já inclinado, caber na página: texto
        // curto teria letras enormes, cortadas nas bordas.
        var metrica = modelo.Metrics;
        var larguraPorPonto = medida.Width / 100;
        var alturaPorPonto = (double)(metrica.Ascent + metrica.Descent) / metrica.UnitsPerEm;
        var angulo = opcoes.Diagonal ? Math.Atan2(altura, largura) : 0;
        var (cosseno, seno) = (Math.Cos(angulo), Math.Sin(angulo));
        var cabe = Math.Min(
            Folga * largura / ((larguraPorPonto * cosseno) + (alturaPorPonto * seno)),
            Folga * altura / ((larguraPorPonto * seno) + (alturaPorPonto * cosseno)));
        var tamanho = Math.Max(0.5, Math.Min(comprimento * opcoes.Tamanho / larguraPorPonto, cabe));
        var fonte = DesenhoPdf.NovaFonte(tamanho, negrito: true);

        desenho.TranslateTransform(largura / 2, altura / 2);
        if (opcoes.Diagonal)
        {
            // Sobe da esquerda para a direita, no ângulo da diagonal da própria página.
            desenho.RotateTransform(-angulo * 180 / Math.PI);
        }

        desenho.DrawString(texto, fonte, tinta, new XPoint(0, 0), XStringFormats.Center);
    }
}

using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core;

/// <summary>Onde o carimbo fica na página.</summary>
public enum PosicaoCarimbo
{
    SuperiorEsquerda,
    SuperiorCentro,
    SuperiorDireita,
    Centro,
    InferiorEsquerda,
    InferiorCentro,
    InferiorDireita,
}

/// <summary>Quais páginas recebem o carimbo.</summary>
public enum PaginasCarimbo
{
    Primeira,
    Ultima,
    Todas,
}

/// <summary>Como carimbar. Tamanho e margem em pontos (28 pontos ≈ 1 cm).</summary>
/// <param name="Texto">O dizer do carimbo, em letras grandes ("PAGO", "RECEBIDO").</param>
/// <param name="SegundaLinha">Linha menor embaixo do dizer (data, nome); vazia para não ter.</param>
/// <param name="TamanhoFonte">Altura da letra do dizer.</param>
/// <param name="Inclinado">Levemente girado, como um carimbo batido à mão.</param>
public sealed record OpcoesCarimbo(
    string Texto,
    string SegundaLinha = "",
    CorMarca Cor = CorMarca.Vermelho,
    PosicaoCarimbo Posicao = PosicaoCarimbo.SuperiorDireita,
    PaginasCarimbo Paginas = PaginasCarimbo.Primeira,
    double TamanhoFonte = 22,
    bool Inclinado = true,
    double Margem = 36);

/// <summary>
/// Ferramenta Carimbar. Desenha um carimbo (moldura com um dizer e, se pedido, uma segunda linha)
/// por cima do conteúdo e grava um arquivo novo; o original não é alterado.
/// </summary>
public static class CarimboPdf
{
    private const double Inclinacao = 8;

    /// <summary>O carimbo é quase opaco: aparece bem, mas deixa ver o que ficou embaixo.</summary>
    private const int Alfa = 215;

    /// <summary>Confere os textos e os limites sem abrir arquivo nenhum; lança <see cref="ErroPdfException"/> com o motivo.</summary>
    public static void Validar(OpcoesCarimbo opcoes) => Conferir(opcoes);

    private static (string Texto, string Segunda) Conferir(OpcoesCarimbo opcoes)
    {
        var texto = DesenhoPdf.Limpar(opcoes.Texto);
        var segunda = DesenhoPdf.Limpar(opcoes.SegundaLinha);
        if (texto.Length == 0)
        {
            throw new ErroPdfException("Escreva o dizer do carimbo.");
        }

        DesenhoPdf.ValidarTexto(texto, "do carimbo", 40, negrito: true);
        DesenhoPdf.ValidarTexto(segunda, "da segunda linha do carimbo", 60);
        if (double.IsNaN(opcoes.TamanhoFonte) || opcoes.TamanhoFonte is < 8 or > 96)
        {
            throw new ErroPdfException("O tamanho do carimbo está fora do limite.");
        }

        if (double.IsNaN(opcoes.Margem) || opcoes.Margem is < 0 or > 300)
        {
            throw new ErroPdfException("A distância da borda precisa ficar entre 0 e 300 pontos.");
        }

        return (texto, segunda);
    }

    /// <summary>Carimba as páginas pedidas e devolve quantas receberam o carimbo.</summary>
    public static int Aplicar(ArquivoPdf entrada, OpcoesCarimbo opcoes, string saida) => OrganizadorPdf.Executar(() =>
    {
        var (texto, segunda) = Conferir(opcoes);
        var cor = XColor.FromArgb(Alfa, MarcaDaguaPdf.Tom(opcoes.Cor));

        return DesenhoPdf.Aplicar(entrada, saida, documento =>
        {
            DesenhoPdf.PermitirTransparencia(documento);
            var total = documento.PageCount;
            var paginas = opcoes.Paginas switch
            {
                PaginasCarimbo.Primeira => [0],
                PaginasCarimbo.Ultima => [total - 1],
                _ => Enumerable.Range(0, total).ToArray(),
            };
            foreach (var indice in paginas)
            {
                Desenhar(documento.Pages[indice], texto, segunda, cor, opcoes);
            }

            return paginas.Length;
        });
    });

    private static void Desenhar(PdfPage pagina, string texto, string segunda, XColor cor, OpcoesCarimbo opcoes)
    {
        using var desenho = DesenhoPdf.Abrir(pagina, out var largura, out var altura);

        // Medidas do carimbo com a letra pedida; depois tudo encolhe junto se não couber na página.
        var letra = opcoes.TamanhoFonte;
        var (larguraCaixa, alturaCaixa) = Medir(desenho, texto, segunda, letra);
        var angulo = opcoes.Inclinado ? Inclinacao * Math.PI / 180 : 0;
        var (cosseno, seno) = (Math.Cos(angulo), Math.Sin(angulo));
        double Ocupa(double l, double a) => (l * cosseno) + (a * seno);

        var margem = Math.Min(opcoes.Margem, Math.Min(largura, altura) / 4);
        for (var volta = 0; volta < 8; volta++)
        {
            var cabe = Math.Min(
                (largura - (2 * margem)) / Ocupa(larguraCaixa, alturaCaixa),
                (altura - (2 * margem)) / Ocupa(alturaCaixa, larguraCaixa));
            if (cabe >= 1)
            {
                break;
            }

            // O traço da moldura tem espessura mínima, então uma redução só pode não bastar.
            letra *= cabe * 0.98;
            (larguraCaixa, alturaCaixa) = Medir(desenho, texto, segunda, letra);
        }

        // Centro do carimbo, contando o espaço que ele ocupa depois de inclinado.
        var (meiaLargura, meiaAltura) = (Ocupa(larguraCaixa, alturaCaixa) / 2, Ocupa(alturaCaixa, larguraCaixa) / 2);
        var x = opcoes.Posicao switch
        {
            PosicaoCarimbo.SuperiorEsquerda or PosicaoCarimbo.InferiorEsquerda => margem + meiaLargura,
            PosicaoCarimbo.SuperiorDireita or PosicaoCarimbo.InferiorDireita => largura - margem - meiaLargura,
            _ => largura / 2,
        };
        var y = opcoes.Posicao switch
        {
            PosicaoCarimbo.SuperiorEsquerda or PosicaoCarimbo.SuperiorCentro or PosicaoCarimbo.SuperiorDireita => margem + meiaAltura,
            PosicaoCarimbo.InferiorEsquerda or PosicaoCarimbo.InferiorCentro or PosicaoCarimbo.InferiorDireita => altura - margem - meiaAltura,
            _ => altura / 2,
        };

        desenho.TranslateTransform(x, y);
        if (opcoes.Inclinado)
        {
            desenho.RotateTransform(-Inclinacao);
        }

        var traco = Traco(letra);
        var moldura = new XRect(-(larguraCaixa - traco) / 2, -(alturaCaixa - traco) / 2, larguraCaixa - traco, alturaCaixa - traco);
        desenho.DrawRoundedRectangle(new XPen(cor, traco), moldura, new XSize(letra * 0.5, letra * 0.5));

        var tinta = new XSolidBrush(cor);
        var negrito = DesenhoPdf.NovaFonte(letra, negrito: true);
        if (segunda.Length == 0)
        {
            desenho.DrawString(texto, negrito, tinta, new XPoint(0, 0), XStringFormats.Center);
        }
        else
        {
            var miuda = DesenhoPdf.NovaFonte(LetraMiuda(letra));
            var miolo = (letra * 1.15) + (LetraMiuda(letra) * 1.25);
            desenho.DrawString(texto, negrito, tinta, new XRect(-larguraCaixa / 2, -miolo / 2, larguraCaixa, letra * 1.15), XStringFormats.Center);
            desenho.DrawString(segunda, miuda, tinta, new XRect(-larguraCaixa / 2, (-miolo / 2) + (letra * 1.15), larguraCaixa, LetraMiuda(letra) * 1.25), XStringFormats.Center);
        }
    }

    private static double LetraMiuda(double letra) => letra * 0.5;

    private static double Traco(double letra) => Math.Max(0.5, letra * 0.09);

    /// <summary>Largura e altura da moldura, por fora, para uma dada altura de letra.</summary>
    private static (double Largura, double Altura) Medir(XGraphics desenho, string texto, string segunda, double letra)
    {
        var maior = desenho.MeasureString(texto, DesenhoPdf.NovaFonte(letra, negrito: true)).Width;
        var miolo = letra * 1.15;
        if (segunda.Length > 0)
        {
            maior = Math.Max(maior, desenho.MeasureString(segunda, DesenhoPdf.NovaFonte(LetraMiuda(letra))).Width);
            miolo += LetraMiuda(letra) * 1.25;
        }

        var respiro = letra * 0.55;
        return (maior + (2 * respiro) + (2 * Traco(letra)), miolo + respiro + (2 * Traco(letra)));
    }
}

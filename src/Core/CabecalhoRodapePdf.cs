using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core;

/// <summary>
/// Os textos do cabeçalho (em cima) e do rodapé (embaixo), cada um em três posições. Texto vazio
/// não escreve nada. Dentro do texto, estes códigos são trocados em cada página:
/// {pagina} pelo número da página, {total} pelo total de páginas, {data} pela data e {arquivo}
/// pelo nome do arquivo.
/// </summary>
/// <param name="Data">Data escrita no lugar de {data}.</param>
/// <param name="APartirDaPagina">Primeira página que recebe os textos; as anteriores (capa, por exemplo) ficam sem.</param>
/// <param name="TamanhoFonte">Em pontos.</param>
/// <param name="Margem">Distância da borda, em pontos (28 pontos ≈ 1 cm).</param>
public sealed record OpcoesCabecalhoRodape(
    string CabecalhoEsquerda = "",
    string CabecalhoCentro = "",
    string CabecalhoDireita = "",
    string RodapeEsquerda = "",
    string RodapeCentro = "",
    string RodapeDireita = "",
    DateOnly Data = default,
    int APartirDaPagina = 1,
    double TamanhoFonte = 10,
    double Margem = 28);

/// <summary>
/// Ferramenta Cabeçalho e rodapé. Escreve os textos por cima do conteúdo, em preto, e grava um
/// arquivo novo; o original não é alterado.
/// </summary>
public static class CabecalhoRodapePdf
{
    public const string CodigoPagina = "{pagina}";

    /// <summary>O mesmo código escrito com acento, que também é aceito.</summary>
    public const string CodigoPaginaComAcento = "{página}";

    public const string CodigoTotal = "{total}";
    public const string CodigoData = "{data}";
    public const string CodigoArquivo = "{arquivo}";

    private const int MaximoDeCaracteres = 150;

    /// <summary>Espaço mínimo, em pontos, entre dois textos da mesma linha.</summary>
    private const double Folga = 12;

    private const double MenorLetra = 4;

    /// <summary>Confere os textos e os limites sem abrir arquivo nenhum; lança <see cref="ErroPdfException"/> com o motivo.</summary>
    public static void Validar(OpcoesCabecalhoRodape opcoes) => Conferir(opcoes);

    private static string[] Conferir(OpcoesCabecalhoRodape opcoes)
    {
        string[] textos =
        [
            opcoes.CabecalhoEsquerda, opcoes.CabecalhoCentro, opcoes.CabecalhoDireita,
            opcoes.RodapeEsquerda, opcoes.RodapeCentro, opcoes.RodapeDireita,
        ];
        textos = textos.Select(DesenhoPdf.Limpar).ToArray();
        if (textos.All(t => t.Length == 0))
        {
            throw new ErroPdfException("Escreva pelo menos um texto de cabeçalho ou de rodapé.");
        }

        foreach (var texto in textos)
        {
            DesenhoPdf.ValidarTexto(texto, "do cabeçalho ou rodapé", MaximoDeCaracteres);
        }

        if (opcoes.TamanhoFonte is < 6 or > 72 || double.IsNaN(opcoes.TamanhoFonte))
        {
            throw new ErroPdfException("O tamanho da letra precisa ficar entre 6 e 72.");
        }

        if (opcoes.Margem is < 0 or > 300 || double.IsNaN(opcoes.Margem))
        {
            throw new ErroPdfException("A distância da borda precisa ficar entre 0 e 300 pontos.");
        }

        return textos;
    }

    /// <summary>Escreve cabeçalho e rodapé e devolve quantas páginas os receberam.</summary>
    public static int Aplicar(ArquivoPdf entrada, OpcoesCabecalhoRodape opcoes, string saida) => OrganizadorPdf.Executar(() =>
    {
        var textos = Conferir(opcoes);
        var data = (opcoes.Data == default ? DateOnly.FromDateTime(DateTime.Today) : opcoes.Data)
            .ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var arquivo = Path.GetFileNameWithoutExtension(entrada.Caminho).Normalize();
        if (textos.Any(t => t.Contains(CodigoArquivo, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                DesenhoPdf.ValidarTexto(arquivo, "do nome do arquivo", 260);
            }
            catch (ErroPdfException ex)
            {
                throw new ErroPdfException("O nome do arquivo tem um símbolo que não pode ser escrito na página. Tire o código {arquivo} do texto ou mude o nome do arquivo.", ex);
            }
        }

        return DesenhoPdf.Aplicar(
            entrada,
            saida,
            documento =>
            {
                var total = documento.PageCount;
                for (var i = opcoes.APartirDaPagina - 1; i < total; i++)
                {
                    var prontos = textos.Select(t => Preencher(t, i + 1, total, data, arquivo)).ToArray();
                    Escrever(documento.Pages[i], prontos, opcoes);
                }

                return total - opcoes.APartirDaPagina + 1;
            },
            total =>
            {
                if (opcoes.APartirDaPagina < 1 || opcoes.APartirDaPagina > total)
                {
                    throw new ErroPdfException($"A página {opcoes.APartirDaPagina} não existe. O documento tem {total} página(s).");
                }
            });
    });

    /// <summary>Troca os códigos de um texto pelos valores de uma página.</summary>
    public static string Preencher(string texto, int pagina, int total, string data, string arquivo)
    {
        // Uma passada só: o que entra no lugar de um código não é examinado de novo (um arquivo
        // chamado "{total}" continua sendo só um nome).
        (string Codigo, string Valor)[] trocas =
        [
            (CodigoPagina, pagina.ToString(CultureInfo.InvariantCulture)),
            (CodigoPaginaComAcento, pagina.ToString(CultureInfo.InvariantCulture)),
            (CodigoTotal, total.ToString(CultureInfo.InvariantCulture)),
            (CodigoData, data),
            (CodigoArquivo, arquivo),
        ];
        var pronto = new System.Text.StringBuilder(texto.Length + 16);
        for (var i = 0; i < texto.Length;)
        {
            var troca = trocas.FirstOrDefault(t => Comeca(texto, i, t.Codigo));
            if (troca.Codigo is null)
            {
                pronto.Append(texto[i++]);
            }
            else
            {
                pronto.Append(troca.Valor);
                i += troca.Codigo.Length;
            }
        }

        return pronto.ToString();
    }

    private static bool Comeca(string texto, int posicao, string codigo) =>
        string.Compare(texto, posicao, codigo, 0, codigo.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private static void Escrever(PdfPage pagina, string[] textos, OpcoesCabecalhoRodape opcoes)
    {
        using var desenho = DesenhoPdf.Abrir(pagina, out var largura, out var altura);
        var util = Math.Max(1, largura - (2 * opcoes.Margem));

        for (var linha = 0; linha < 2; linha++)
        {
            var (esquerda, centro, direita) = (textos[linha * 3], textos[(linha * 3) + 1], textos[(linha * 3) + 2]);
            if (esquerda.Length + centro.Length + direita.Length == 0)
            {
                continue;
            }

            // A letra diminui, na linha inteira, até os textos caberem sem encostar um no outro.
            var tamanho = opcoes.TamanhoFonte;
            var fonte = DesenhoPdf.NovaFonte(tamanho);
            for (var tentativa = 0; tentativa < 3; tentativa++)
            {
                var fator = Aperto(desenho, fonte, esquerda, centro, direita, util);
                if (fator >= 1 || tamanho <= MenorLetra)
                {
                    break;
                }

                tamanho = Math.Max(MenorLetra, tamanho * fator * 0.99);
                fonte = DesenhoPdf.NovaFonte(tamanho);
            }

            if (Aperto(desenho, fonte, esquerda, centro, direita, util) < 0.999)
            {
                throw new ErroPdfException($"O texto do {(linha == 0 ? "cabeçalho" : "rodapé")} é comprido demais para a página: não cabe nem com a menor letra. Encurte o texto.");
            }

            // "y" é a linha de base do texto.
            var y = linha == 0 ? opcoes.Margem + (tamanho * 0.75) : altura - opcoes.Margem;
            if (esquerda.Length > 0)
            {
                desenho.DrawString(esquerda, fonte, XBrushes.Black, opcoes.Margem, y);
            }

            if (centro.Length > 0)
            {
                desenho.DrawString(centro, fonte, XBrushes.Black, (largura - desenho.MeasureString(centro, fonte).Width) / 2, y);
            }

            if (direita.Length > 0)
            {
                desenho.DrawString(direita, fonte, XBrushes.Black, largura - opcoes.Margem - desenho.MeasureString(direita, fonte).Width, y);
            }
        }
    }

    /// <summary>Por quanto a letra precisa ser multiplicada para a linha caber: 1 ou mais se já cabe.</summary>
    private static double Aperto(XGraphics desenho, XFont fonte, string esquerda, string centro, string direita, double util)
    {
        double Largura(string texto) => texto.Length == 0 ? 0 : desenho.MeasureString(texto, fonte).Width;
        var (e, c, d) = (Largura(esquerda), Largura(centro), Largura(direita));

        // Com texto no centro, cada lado só dispõe da metade que sobra dele; sem, os lados dividem a linha.
        double necessario;
        if (c > 0)
        {
            var lado = Math.Max(e, d);
            necessario = c + (lado > 0 ? 2 * (lado + Folga) : 0);
        }
        else
        {
            necessario = e + d + (e > 0 && d > 0 ? Folga : 0);
        }

        return necessario <= 0 ? 1 : util / necessario;
    }
}

using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core;

/// <summary>Tamanho das páginas do PDF criado a partir de imagens.</summary>
public enum TamanhoPagina
{
    /// <summary>210 × 297 mm.</summary>
    A4,

    /// <summary>Carta (8,5 × 11 polegadas).</summary>
    Carta,

    /// <summary>Cada página fica do tamanho da própria imagem, sem margem.</summary>
    DaImagem,
}

/// <summary>Orientação das páginas A4 ou Carta.</summary>
public enum OrientacaoPagina
{
    /// <summary>Em pé para imagem alta, deitada para imagem larga.</summary>
    Automatica,
    Retrato,
    Paisagem,
}

/// <summary>Como montar o PDF. A margem é em pontos (28 pontos ≈ 1 cm) e não vale para <see cref="TamanhoPagina.DaImagem"/>.</summary>
public sealed record OpcoesImagemParaPdf(
    TamanhoPagina Tamanho = TamanhoPagina.A4,
    OrientacaoPagina Orientacao = OrientacaoPagina.Automatica,
    double Margem = 28);

/// <summary>Tamanho de uma imagem, já considerando o giro registrado pela câmera.</summary>
public sealed record InfoImagem(int Largura, int Altura);

/// <summary>
/// Ferramenta Imagem em PDF: cada imagem vira uma página, na ordem dada. As imagens não são
/// recomprimidas, então não perdem qualidade. Os arquivos originais não são alterados.
/// </summary>
public static class ImagemParaPdf
{
    /// <summary>Extensões aceitas, em minúsculas e com ponto.</summary>
    public static IReadOnlyList<string> Extensoes { get; } = [".jpg", ".jpeg", ".png", ".bmp"];

    public static bool Aceita(string caminho) =>
        Extensoes.Contains(Path.GetExtension(caminho), StringComparer.OrdinalIgnoreCase);

    /// <summary>Abre a imagem para conferir que ela é legível e informa o tamanho, em pontos de imagem.</summary>
    public static InfoImagem Inspecionar(string caminho) => OrganizadorPdf.Executar(() =>
    {
        using var aberta = Abrir(caminho);
        return aberta.Deitada
            ? new InfoImagem(aberta.Imagem.PixelHeight, aberta.Imagem.PixelWidth)
            : new InfoImagem(aberta.Imagem.PixelWidth, aberta.Imagem.PixelHeight);
    });

    /// <summary>Cria o PDF com uma página por imagem.</summary>
    public static void Converter(IReadOnlyList<string> imagens, OpcoesImagemParaPdf opcoes, string saida) => OrganizadorPdf.Executar(() =>
    {
        if (imagens.Count == 0)
        {
            throw new ErroPdfException("Escolha pelo menos uma imagem.");
        }

        if (opcoes.Margem is < 0 or > 200 || double.IsNaN(opcoes.Margem))
        {
            throw new ErroPdfException("A margem precisa ficar entre 0 e 200 pontos.");
        }

        OrganizadorPdf.RecusarSaidaIgualAEntrada(saida, imagens);

        // As imagens ficam abertas até o fim da gravação, como os PDFs nas outras ferramentas.
        var abertas = new List<Aberta>();
        try
        {
            using var documento = new PdfDocument();
            foreach (var caminho in imagens)
            {
                var aberta = Abrir(caminho);
                abertas.Add(aberta);
                try
                {
                    AdicionarPagina(documento, aberta, opcoes);
                }
                catch (Exception ex) when (ex is not (ErroPdfException or OutOfMemoryException))
                {
                    // O PDFsharp só interpreta os pontos da imagem na hora de desenhar.
                    throw new ErroPdfException($"Não foi possível usar a imagem \"{Path.GetFileName(caminho)}\". Abra a imagem e salve de novo como PNG ou JPG comum.", ex);
                }

                // A imagem já está no documento; só o arquivo continua aberto, como trava.
                aberta.SoltarImagem();
            }

            OrganizadorPdf.Gravar(documento, saida);
        }
        finally
        {
            abertas.ForEach(a => a.Dispose());
        }

        return 0;
    });

    private static void AdicionarPagina(PdfDocument documento, Aberta aberta, OpcoesImagemParaPdf opcoes)
    {
        var imagem = aberta.Imagem;

        // Tamanho da imagem como ela deve ser vista (depois do giro da câmera), em pontos.
        var (larguraVista, alturaVista) = aberta.Deitada
            ? (imagem.PointHeight, imagem.PointWidth)
            : (imagem.PointWidth, imagem.PointHeight);
        if (larguraVista <= 0 || alturaVista <= 0)
        {
            throw new ErroPdfException($"\"{Path.GetFileName(aberta.Caminho)}\" não tem tamanho válido.");
        }

        var pagina = documento.AddPage();
        double x, y, largura, altura;
        if (opcoes.Tamanho == TamanhoPagina.DaImagem)
        {
            // O formato PDF limita a página a 14.400 pontos (5 metros) de lado.
            var reducao = Math.Min(1, 14_400 / Math.Max(larguraVista, alturaVista));
            (largura, altura) = (larguraVista * reducao, alturaVista * reducao);
            pagina.Width = XUnit.FromPoint(largura);
            pagina.Height = XUnit.FromPoint(altura);
            (x, y) = (0, 0);
        }
        else
        {
            var (lado, comprimento) = opcoes.Tamanho == TamanhoPagina.Carta ? (612.0, 792.0) : (595.0, 842.0);
            var paisagem = opcoes.Orientacao == OrientacaoPagina.Paisagem
                || (opcoes.Orientacao == OrientacaoPagina.Automatica && larguraVista > alturaVista);
            var (larguraPagina, alturaPagina) = paisagem ? (comprimento, lado) : (lado, comprimento);
            pagina.Width = XUnit.FromPoint(larguraPagina);
            pagina.Height = XUnit.FromPoint(alturaPagina);

            // A imagem ocupa o maior espaço possível dentro das margens, sem deformar.
            var escala = Math.Min((larguraPagina - (2 * opcoes.Margem)) / larguraVista, (alturaPagina - (2 * opcoes.Margem)) / alturaVista);
            (largura, altura) = (larguraVista * escala, alturaVista * escala);
            (x, y) = ((larguraPagina - largura) / 2, (alturaPagina - altura) / 2);
        }

        using var desenho = XGraphics.FromPdfPage(pagina);
        if (aberta.Giro == 0 && !aberta.Espelhada)
        {
            desenho.DrawImage(imagem, x, y, largura, altura);
            return;
        }

        // Gira em torno do centro do espaço reservado; deitada, a imagem é desenhada com os lados trocados.
        desenho.TranslateTransform(x + (largura / 2), y + (altura / 2));
        desenho.RotateTransform(aberta.Giro);
        if (aberta.Espelhada)
        {
            // Aplicado por último, o espelho age primeiro: a imagem é espelhada e depois girada.
            desenho.ScaleTransform(-1, 1);
        }

        var (l, a) = aberta.Deitada ? (altura, largura) : (largura, altura);
        desenho.DrawImage(imagem, -l / 2, -a / 2, l, a);
    }

    /// <summary>Uma imagem aberta e o arquivo dela, mantido aberto para leitura até o descarte.</summary>
    private sealed class Aberta(string caminho, FileStream fluxo, XImage imagem, int giro, bool espelhada) : IDisposable
    {
        public string Caminho { get; } = caminho;

        public XImage Imagem { get; } = imagem;

        /// <summary>Giro, em graus no sentido horário, para a imagem ficar em pé como foi fotografada.</summary>
        public int Giro { get; } = giro;

        /// <summary>A câmera gravou a imagem espelhada; ela é desespelhada antes do giro.</summary>
        public bool Espelhada { get; } = espelhada;

        public bool Deitada => Giro is 90 or 270;

        private bool _imagemSolta;

        /// <summary>Libera a memória da imagem, mantendo o arquivo aberto.</summary>
        public void SoltarImagem()
        {
            if (!_imagemSolta)
            {
                _imagemSolta = true;
                Imagem.Dispose();
            }
        }

        public void Dispose()
        {
            SoltarImagem();
            fluxo.Dispose();
        }
    }

    private static Aberta Abrir(string caminho)
    {
        var nome = Path.GetFileName(caminho);
        if (!Aceita(caminho))
        {
            throw new ErroPdfException($"\"{nome}\" não é uma imagem aceita. Use arquivos JPG, PNG ou BMP.");
        }

        var fluxo = ArquivoSeguro.Travar(caminho);
        try
        {
            var (giro, espelhada) = GiroDaCamera(fluxo);
            fluxo.Position = 0;
            var inicio = new byte[64];
            var lidos = fluxo.ReadAtLeast(inicio, inicio.Length, throwOnEndOfStream: false);
            fluxo.Position = 0;
            RecusarPngQueNaoELido(inicio.AsSpan(0, lidos), nome);
            var imagem = XImage.FromStream(Ajustada(fluxo, inicio.AsSpan(0, lidos)) ?? (Stream)fluxo);
            if (imagem.PixelWidth <= 0 || imagem.PixelHeight <= 0)
            {
                imagem.Dispose();
                throw new ErroPdfException($"\"{nome}\" não tem tamanho válido.");
            }

            return new Aberta(caminho, fluxo, imagem, giro, espelhada);
        }
        catch (ErroPdfException)
        {
            fluxo.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            fluxo.Dispose();
            throw new ErroPdfException($"Não foi possível ler a imagem \"{nome}\". O arquivo pode estar danificado ou não ser uma imagem JPG, PNG ou BMP.", ex);
        }
    }

    /// <summary>
    /// Fotos de celular são gravadas "deitadas" com uma anotação (EXIF) dizendo como girá-las.
    /// Devolve esse giro em graus no sentido horário (0, 90, 180 ou 270) e se a imagem está
    /// espelhada. Imagem sem a anotação: 0 e não espelhada.
    /// </summary>
    internal static (int Giro, bool Espelhada) GiroDaCamera(Stream fluxo)
    {
        try
        {
            var leitor = new BinaryReader(fluxo, System.Text.Encoding.Latin1, leaveOpen: true);
            if (fluxo.Length < 4 || leitor.ReadByte() != 0xFF || leitor.ReadByte() != 0xD8)
            {
                return (0, false);
            }

            // Percorre os blocos do JPEG até achar o EXIF (APP1) ou chegar aos dados da imagem.
            while (fluxo.Position + 4 <= fluxo.Length)
            {
                if (leitor.ReadByte() != 0xFF)
                {
                    return (0, false);
                }

                var marcador = leitor.ReadByte();
                if (marcador is 0xDA or 0xD9)
                {
                    return (0, false);
                }

                var tamanho = (leitor.ReadByte() << 8) | leitor.ReadByte();
                if (tamanho < 2 || fluxo.Position + tamanho - 2 > fluxo.Length)
                {
                    return (0, false);
                }

                if (marcador != 0xE1)
                {
                    fluxo.Position += tamanho - 2;
                    continue;
                }

                var bloco = leitor.ReadBytes(tamanho - 2);
                if (bloco.Length < 14 || bloco[0] != 'E' || bloco[1] != 'x' || bloco[2] != 'i' || bloco[3] != 'f')
                {
                    continue;
                }

                return GiroDoExif(bloco.AsSpan(6));
            }

            return (0, false);
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ArgumentException)
        {
            return (0, false);
        }
    }

    private static (int Giro, bool Espelhada) GiroDoExif(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
        {
            return (0, false);
        }

        var invertido = tiff[0] == 'M';
        int Curto(ReadOnlySpan<byte> d, int p) => invertido ? (d[p] << 8) | d[p + 1] : d[p] | (d[p + 1] << 8);
        long Longo(ReadOnlySpan<byte> d, int p) => invertido
            ? ((long)d[p] << 24) | ((long)d[p + 1] << 16) | ((long)d[p + 2] << 8) | d[p + 3]
            : d[p] | ((long)d[p + 1] << 8) | ((long)d[p + 2] << 16) | ((long)d[p + 3] << 24);

        var lista = Longo(tiff, 4);
        if (lista < 8 || lista + 2 > tiff.Length)
        {
            return (0, false);
        }

        var entradas = Curto(tiff, (int)lista);
        for (var i = 0; i < entradas; i++)
        {
            var posicao = (int)lista + 2 + (i * 12);
            if (posicao + 12 > tiff.Length)
            {
                return (0, false);
            }

            // Etiqueta 0x0112: orientação.
            if (Curto(tiff, posicao) == 0x0112)
            {
                return Curto(tiff, posicao + 8) switch
                {
                    2 => (0, true),
                    3 => (180, false),
                    4 => (180, true),
                    5 => (270, true),
                    6 => (90, false),
                    7 => (90, true),
                    8 => (270, false),
                    _ => (0, false),
                };
            }
        }

        return (0, false);
    }

    /// <summary>
    /// Alguns tipos de PNG o leitor de imagens não entende, e um deles (entrelaçado em tons de
    /// cinza) sairia embaralhado sem aviso. Esses são recusados com uma orientação clara.
    /// </summary>
    private static void RecusarPngQueNaoELido(ReadOnlySpan<byte> inicio, string nome)
    {
        ReadOnlySpan<byte> assinatura = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (inicio.Length < 29 || !inicio[..8].SequenceEqual(assinatura))
        {
            return;
        }

        var (profundidade, tipoDeCor, entrelacado) = (inicio[24], inicio[25], inicio[28] == 1);
        var emCinza = tipoDeCor == 0;
        if (profundidade == 16 || profundidade == 2 || (emCinza && profundidade < 8) || (entrelacado && (emCinza || profundidade < 8)))
        {
            throw new ErroPdfException(
                $"\"{nome}\" está num tipo de PNG que o app não lê (preto e branco de 1 bit, 16 bits por cor ou entrelaçado). Abra a imagem e salve de novo como PNG comum ou JPG.");
        }
    }

    /// <summary>
    /// Devolve uma cópia corrigida, em memória, de arquivos válidos que o leitor de imagens
    /// interpretaria errado, ou nulo se o arquivo pode ser lido como está:
    /// JPEG sem o bloco inicial de costume (comum em arquivos da Adobe e de alguns scanners);
    /// BMP com paleta de cores sem a contagem preenchida; BMP gravado de cima para baixo.
    /// </summary>
    private static MemoryStream? Ajustada(FileStream fluxo, ReadOnlySpan<byte> inicio)
    {
        var jpegSemBlocoInicial = inicio.Length >= 4 && inicio[0] == 0xFF && inicio[1] == 0xD8 && inicio[2] == 0xFF && inicio[3] is not (0xE0 or 0xE1 or 0xE2);
        var bmp = inicio.Length >= 54 && inicio[0] == 'B' && inicio[1] == 'M' && BitConverter.ToUInt32(inicio[14..]) >= 40;
        var bits = bmp ? BitConverter.ToUInt16(inicio[28..]) : 0;
        var altura = bmp ? BitConverter.ToInt32(inicio[22..]) : 0;
        var semCompressao = bmp && BitConverter.ToUInt32(inicio[30..]) is 0 or 3;
        var paletaSemContagem = bmp && bits is > 0 and <= 8 && BitConverter.ToUInt32(inicio[46..]) == 0;
        var deCimaParaBaixo = bmp && altura < 0 && altura != int.MinValue && semCompressao;
        if (!jpegSemBlocoInicial && !paletaSemContagem && !deCimaParaBaixo)
        {
            return null;
        }

        var dados = new byte[fluxo.Length];
        fluxo.Position = 0;
        fluxo.ReadExactly(dados);
        fluxo.Position = 0;

        if (jpegSemBlocoInicial)
        {
            ReadOnlySpan<byte> blocoInicial = [0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00];
            var completo = new MemoryStream(dados.Length + blocoInicial.Length);
            completo.Write(dados.AsSpan(0, 2));
            completo.Write(blocoInicial);
            completo.Write(dados.AsSpan(2));
            completo.Position = 0;
            return completo;
        }

        if (paletaSemContagem)
        {
            BitConverter.TryWriteBytes(dados.AsSpan(46), (uint)(1 << bits));
        }

        if (deCimaParaBaixo)
        {
            var linhas = -altura;
            var largura = BitConverter.ToInt32(dados.AsSpan(18));
            var primeira = BitConverter.ToUInt32(dados.AsSpan(10));
            var tamanhoDaLinha = (((long)largura * bits) + 31) / 32 * 4;
            if (largura > 0 && tamanhoDaLinha > 0 && primeira + (tamanhoDaLinha * linhas) <= dados.Length)
            {
                var passo = (int)tamanhoDaLinha;
                var troca = new byte[passo];
                for (int cima = (int)primeira, baixo = (int)primeira + ((linhas - 1) * passo); cima < baixo; cima += passo, baixo -= passo)
                {
                    dados.AsSpan(cima, passo).CopyTo(troca);
                    dados.AsSpan(baixo, passo).CopyTo(dados.AsSpan(cima));
                    troca.CopyTo(dados.AsSpan(baixo));
                }

                BitConverter.TryWriteBytes(dados.AsSpan(22), linhas);
            }
        }

        return new MemoryStream(dados);
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Text;
using MultitarefaPdf.Core;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace MultitarefaPdf.Core.Tests;

/// <summary>
/// Testes de Numerar páginas e Imagem em PDF. A posição do que foi desenhado é medida pelo
/// Ghostscript (dispositivo "bbox"), que precisa da pasta ".tools\motores".
/// </summary>
public sealed class NumerarEImagemTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public NumerarEImagemTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    // Numerar -----------------------------------------------------------------------------

    [Fact]
    public void Escreve_o_numero_em_cada_pagina_no_formato_pedido()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0, 0, 0]);
        var antes = File.ReadAllBytes(entrada);
        var saida = Caminho("s.pdf");

        var numeradas = NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(Formato: FormatoNumero.PaginaNumeroDeTotal), saida);

        Assert.Equal(3, numeradas);
        Assert.Equal(["Página 1 de 3", "Página 2 de 3", "Página 3 de 3"], TextoPorPagina(saida));
        Assert.Equal(antes, File.ReadAllBytes(entrada));
        Assert.Equal(["a.pdf", "s.pdf"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(FormatoNumero.Numero, "7")]
    [InlineData(FormatoNumero.NumeroDeTotal, "7 de 8")]
    [InlineData(FormatoNumero.PaginaNumero, "Página 7")]
    [InlineData(FormatoNumero.PaginaNumeroDeTotal, "Página 7 de 8")]
    public void Pula_a_capa_e_comeca_no_numero_pedido(FormatoNumero formato, string esperadoNaSegunda)
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0, 0, 0]);
        var saida = Caminho("s.pdf");

        var numeradas = NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(Formato: formato, PrimeiroNumero: 7, APartirDaPagina: 2), saida);

        Assert.Equal(2, numeradas);
        var textos = TextoPorPagina(saida);
        Assert.Equal("", textos[0]);
        Assert.Equal(esperadoNaSegunda, textos[1]);
        Assert.EndsWith("8" + (formato is FormatoNumero.NumeroDeTotal or FormatoNumero.PaginaNumeroDeTotal ? " de 8" : ""), textos[2]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void O_numero_fica_embaixo_e_no_centro_tambem_em_pagina_girada(int giro)
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [giro]);
        var saida = Caminho("s.pdf");

        NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(Formato: FormatoNumero.PaginaNumeroDeTotal), saida);

        // Página como o leitor mostra: 300 x 500 em pé, 500 x 300 quando girada de lado.
        var larguraVista = giro is 90 or 270 ? 500 : 300;
        var caixa = Caixas(saida).Single();
        Assert.InRange((caixa.X1 + caixa.X2) / 2, (larguraVista / 2.0) - 1.5, (larguraVista / 2.0) + 1.5);
        Assert.InRange(caixa.Y1, 25, 29);
        Assert.InRange(caixa.Y2, 33, 38);
        Assert.InRange(caixa.X2 - caixa.X1, 50, 75);
    }

    [Theory]
    [InlineData(PosicaoNumero.InferiorEsquerda, 0)]
    [InlineData(PosicaoNumero.InferiorDireita, 90)]
    [InlineData(PosicaoNumero.SuperiorEsquerda, 270)]
    [InlineData(PosicaoNumero.SuperiorCentro, 0)]
    [InlineData(PosicaoNumero.SuperiorDireita, 180)]
    public void Cada_posicao_respeita_a_margem(PosicaoNumero posicao, int giro)
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [giro]);
        var saida = Caminho("s.pdf");

        NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(posicao, FormatoNumero.NumeroDeTotal, PrimeiroNumero: 8, Margem: 40, TamanhoFonte: 12), saida);

        var (larguraVista, alturaVista) = giro is 90 or 270 ? (500.0, 300.0) : (300.0, 500.0);
        var caixa = Caixas(saida).Single();
        var noTopo = posicao is PosicaoNumero.SuperiorEsquerda or PosicaoNumero.SuperiorCentro or PosicaoNumero.SuperiorDireita;
        if (noTopo)
        {
            Assert.InRange(caixa.Y2, alturaVista - 43, alturaVista - 38);
        }
        else
        {
            Assert.InRange(caixa.Y1, 37, 41);
        }

        switch (posicao)
        {
            case PosicaoNumero.InferiorEsquerda or PosicaoNumero.SuperiorEsquerda:
                Assert.InRange(caixa.X1, 39, 43);
                break;
            case PosicaoNumero.InferiorDireita or PosicaoNumero.SuperiorDireita:
                Assert.InRange(caixa.X2, larguraVista - 43, larguraVista - 39);
                break;
            default:
                Assert.InRange((caixa.X1 + caixa.X2) / 2, (larguraVista / 2) - 1.5, (larguraVista / 2) + 1.5);
                break;
        }
    }

    [Fact]
    public void Numero_fica_dentro_da_area_visivel_quando_a_pagina_tem_recorte_e_origem_deslocada()
    {
        // Área total de 400 x 600 começando em (100, 200); só o recorte de 300 x 400 aparece no leitor.
        var entrada = CriarAMao("recorte.pdf", "/MediaBox [100 200 500 800] /CropBox [150 300 450 700]");
        var saida = Caminho("s.pdf");

        NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(PosicaoNumero.InferiorDireita, FormatoNumero.NumeroDeTotal, PrimeiroNumero: 8), saida);

        // Medido com a página recortada: 300 x 400, origem no canto inferior esquerdo do recorte.
        var caixa = Caixas(saida, usarRecorte: true).Single();
        Assert.InRange(caixa.X2, 300 - 31, 300 - 27);
        Assert.InRange(caixa.Y1, 25, 29);
    }

    [Fact]
    public void Numerar_mantem_titulo_e_conteudo_e_aceita_pdf_com_senha()
    {
        var livre = Caminho("livre.pdf");
        using (var documento = new PdfDocument())
        {
            documento.Info.Title = "Balancete de março";
            documento.AddPage();
            documento.AddPage();
            documento.Save(livre);
        }

        var protegido = Caminho("protegido.pdf");
        using (var documento = PdfReader.Open(livre, PdfDocumentOpenMode.Modify))
        {
            documento.SecuritySettings.UserPassword = "ação";
            documento.SecuritySettings.OwnerPassword = "dono";
            documento.Save(protegido);
        }

        NumeradorPdf.Numerar(new ArquivoPdf(livre), new OpcoesNumeracao(), Caminho("s1.pdf"));
        Assert.Throws<SenhaNecessariaException>(() => NumeradorPdf.Numerar(new ArquivoPdf(protegido), new OpcoesNumeracao(), Caminho("s2.pdf")));
        NumeradorPdf.Numerar(new ArquivoPdf(protegido, "ação"), new OpcoesNumeracao(), Caminho("s2.pdf"));

        using (var resultado = PdfReader.Open(Caminho("s1.pdf"), PdfDocumentOpenMode.Import))
        {
            Assert.Equal("Balancete de março", resultado.Info.Title);
        }

        Assert.Equal(["1", "2"], TextoPorPagina(Caminho("s1.pdf")));
        Assert.Equal(["1", "2"], TextoPorPagina(Caminho("s2.pdf")));
    }

    [Fact]
    public void Numerar_recusa_opcoes_invalidas_sem_gravar()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0, 0]);
        var saida = Caminho("s.pdf");

        Assert.Throws<ErroPdfException>(() => NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(APartirDaPagina: 3), saida));
        Assert.Throws<ErroPdfException>(() => NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(APartirDaPagina: 0), saida));
        Assert.Throws<ErroPdfException>(() => NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(TamanhoFonte: 2), saida));
        Assert.Throws<ErroPdfException>(() => NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(Margem: -1), saida));
        Assert.Throws<ErroPdfException>(() => NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(PrimeiroNumero: -1), saida));
        Assert.Throws<ErroPdfException>(() => NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(), entrada));
        Assert.False(File.Exists(saida));
    }

    // Imagem em PDF -----------------------------------------------------------------------

    [Fact]
    public void Cada_imagem_vira_uma_pagina_a4_na_ordem_dada()
    {
        var alta = CriarBmp("alta.bmp", 200, 400);
        var larga = CriarBmp("larga.bmp", 400, 100);
        var (png, jpg) = CriarPngEJpg();
        var antes = File.ReadAllBytes(jpg);
        var saida = Caminho("s.pdf");

        ImagemParaPdf.Converter([alta, larga, png, jpg], new OpcoesImagemParaPdf(), saida);

        Assert.Equal([(595, 842), (842, 595), (595, 842), (595, 842)], Tamanhos(saida));
        Assert.Equal(antes, File.ReadAllBytes(jpg));
        Assert.DoesNotContain(Directory.GetFiles(_pasta), f => f.EndsWith(".tmp"));

        // Imagem de 200 x 400 numa área útil de 539 x 786: ocupa a altura toda, centralizada.
        var caixas = Caixas(saida);
        Assert.InRange(caixas[0].Y1, 27, 29);
        Assert.InRange(caixas[0].Y2, 813, 815);
        Assert.InRange(caixas[0].X2 - caixas[0].X1, 392, 394);
        Assert.InRange((caixas[0].X1 + caixas[0].X2) / 2, 296.5, 298.5);

        // Imagem de 400 x 100 em página deitada: ocupa a largura toda.
        Assert.InRange(caixas[1].X1, 27, 29);
        Assert.InRange(caixas[1].X2, 813, 815);
        Assert.InRange(caixas[1].Y2 - caixas[1].Y1, 195.5, 197.5);
    }

    [Fact]
    public void Orientacao_forcada_e_tamanho_carta_sao_respeitados()
    {
        var larga = CriarBmp("larga.bmp", 400, 100);

        ImagemParaPdf.Converter([larga], new OpcoesImagemParaPdf(TamanhoPagina.A4, OrientacaoPagina.Retrato, Margem: 0), Caminho("retrato.pdf"));
        ImagemParaPdf.Converter([larga], new OpcoesImagemParaPdf(TamanhoPagina.Carta, OrientacaoPagina.Paisagem), Caminho("carta.pdf"));

        Assert.Equal([(595, 842)], Tamanhos(Caminho("retrato.pdf")));
        Assert.Equal([(792, 612)], Tamanhos(Caminho("carta.pdf")));
        var caixa = Caixas(Caminho("retrato.pdf")).Single();
        Assert.InRange(caixa.X1, -0.5, 1);
        Assert.InRange(caixa.X2, 594, 595.5);
    }

    [Fact]
    public void Pagina_do_tamanho_da_imagem_nao_tem_margem()
    {
        var (png, _) = CriarPngEJpg();
        var saida = Caminho("s.pdf");

        ImagemParaPdf.Converter([png], new OpcoesImagemParaPdf(TamanhoPagina.DaImagem), saida);

        // O PNG tem 300 x 500 pontos de imagem a 100 dpi: 216 x 360 pontos de página.
        Assert.Equal(new InfoImagem(300, 500), ImagemParaPdf.Inspecionar(png));
        Assert.Equal([(216, 360)], Tamanhos(saida));
        var caixa = Caixas(saida).Single();
        Assert.InRange(caixa.X2 - caixa.X1, 215, 217);
        Assert.InRange(caixa.Y2 - caixa.Y1, 359, 361);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(8, true)]
    [InlineData(3, false)]
    [InlineData(1, false)]
    public void Foto_de_celular_deitada_e_colocada_em_pe(int orientacaoExif, bool trocaOsLados)
    {
        var (_, jpg) = CriarPngEJpg();
        var foto = Caminho($"foto{orientacaoExif}.jpg");
        File.WriteAllBytes(foto, ComOrientacao(File.ReadAllBytes(jpg), orientacaoExif));
        var saida = Caminho("s.pdf");

        var info = ImagemParaPdf.Inspecionar(foto);
        ImagemParaPdf.Converter([foto], new OpcoesImagemParaPdf(Margem: 0), saida);

        // O arquivo guarda 300 x 500; com o giro de 90 graus a foto é vista como 500 x 300.
        Assert.Equal(trocaOsLados ? new InfoImagem(500, 300) : new InfoImagem(300, 500), info);
        Assert.Equal([trocaOsLados ? (842, 595) : (595, 842)], Tamanhos(saida));
        var caixa = Caixas(saida).Single();
        var (largura, altura) = (caixa.X2 - caixa.X1, caixa.Y2 - caixa.Y1);
        if (trocaOsLados)
        {
            Assert.InRange(largura, 841, 843);
            Assert.InRange(altura, 504, 506.5);
        }
        else
        {
            Assert.InRange(altura, 841, 843);
            Assert.InRange(largura, 504, 506.5);
        }
    }

    [Fact]
    public void Foto_girada_mostra_o_lado_certo_para_cima()
    {
        // Imagem com uma faixa escura na borda de cima do arquivo. Com a orientação 6 (girar 90
        // graus no sentido horário para ver), a faixa tem de aparecer na borda direita da página.
        var (_, jpg) = CriarPngEJpg(faixaNoTopo: true);
        var foto = Caminho("foto.jpg");
        File.WriteAllBytes(foto, ComOrientacao(File.ReadAllBytes(jpg), 6));
        var saida = Caminho("s.pdf");

        ImagemParaPdf.Converter([foto], new OpcoesImagemParaPdf(TamanhoPagina.DaImagem), saida);
        var imagens = ConversorPdf.ParaImagens(new ArquivoPdf(saida), Caminho("ver"), FormatoImagem.Png, 72);
        var texto = ConversorPdf.ParaImagens(new ArquivoPdf(CriarAMao("ref.pdf", "/MediaBox [0 0 360 216]", "0 0 0 rg 324 0 36 216 re f")), Caminho("ref"), FormatoImagem.Png, 72);

        Assert.Equal([(360, 216)], Tamanhos(saida));
        Assert.Equal(TamanhoDoPng(texto[0]), TamanhoDoPng(imagens[0]));
        Assert.True(MetadeDireitaMaisEscura(saida), "a faixa escura deveria estar na metade direita da página");
    }

    [Fact]
    public void Imagem_invalida_da_erro_com_o_nome_e_nada_e_gravado()
    {
        var boa = CriarBmp("boa.bmp", 100, 100);
        var falsa = Caminho("falsa.jpg");
        File.WriteAllText(falsa, "isto não é uma imagem");
        var saida = Caminho("s.pdf");

        var erro = Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Converter([boa, falsa], new OpcoesImagemParaPdf(), saida));
        Assert.Contains("falsa.jpg", erro.Message);
        Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Converter([], new OpcoesImagemParaPdf(), saida));
        Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Converter([Caminho("nao-existe.png")], new OpcoesImagemParaPdf(), saida));
        Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Converter([CriarEmBranco("doc.pdf", 100, 100, [0])], new OpcoesImagemParaPdf(), saida));
        Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Converter([boa], new OpcoesImagemParaPdf(Margem: 500), saida));
        Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Inspecionar(falsa));
        Assert.False(File.Exists(saida));
        Assert.True(ImagemParaPdf.Aceita("FOTO.JPEG"));
        Assert.False(ImagemParaPdf.Aceita("foto.tiff"));
    }

    [Theory]
    [InlineData("/MediaBox [0 0 300 500] /CropBox [-50 -50 350 550]", "")]
    [InlineData("/MediaBox [0 0 300 500] /CropBox [0 -100 300 400]", "")]
    [InlineData("/MediaBox [0 500 300 0]", "")]
    [InlineData("/MediaBox [300 500 0 0]", "")]
    [InlineData("/MediaBox [0 0 300 500]", "0.5 0 0 0.5 100 100 cm q")]
    public void Numero_sai_no_lugar_em_paginas_com_caixas_ou_conteudo_fora_do_comum(string caixas, string conteudo)
    {
        // Recorte maior que a página, cantos invertidos e estado gráfico deixado aberto: em todos
        // o número tem de ficar embaixo, no centro, a 28 pontos da borda de uma página de 300 x 500.
        var entrada = CriarAMao("estranha.pdf", caixas, conteudo);
        var saida = Caminho("s.pdf");

        Assert.Equal(1, NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(), saida));

        var caixa = Caixas(saida).Single();
        Assert.InRange(caixa.Y1, 26, 30);
        Assert.InRange((caixa.X1 + caixa.X2) / 2, 147, 153);
        Assert.InRange(caixa.Y2 - caixa.Y1, 6, 9);
    }

    [Fact]
    public void Recorte_invertido_e_entendido()
    {
        var entrada = CriarAMao("invertido.pdf", "/MediaBox [100 200 500 800] /CropBox [450 700 150 300]");
        var saida = Caminho("s.pdf");

        NumeradorPdf.Numerar(new ArquivoPdf(entrada), new OpcoesNumeracao(PosicaoNumero.InferiorDireita), saida);

        var caixa = Caixas(saida, usarRecorte: true).Single();
        Assert.InRange(caixa.X2, 300 - 31, 300 - 27);
        Assert.InRange(caixa.Y1, 25, 30);
    }

    [Theory]
    [InlineData(1, "cima-esquerda", false)]
    [InlineData(2, "cima-direita", false)]
    [InlineData(3, "baixo-direita", false)]
    [InlineData(4, "baixo-esquerda", false)]
    [InlineData(5, "cima-esquerda", true)]
    [InlineData(6, "cima-direita", true)]
    [InlineData(7, "baixo-direita", true)]
    [InlineData(8, "baixo-esquerda", true)]
    public void Cada_orientacao_da_camera_inclusive_as_espelhadas_poe_a_imagem_do_lado_certo(int orientacao, string cantoEsperado, bool trocaOsLados)
    {
        // A imagem gravada tem um quadrado preto no canto de cima, à esquerda.
        var foto = Caminho("foto.jpg");
        File.WriteAllBytes(foto, ComOrientacao(File.ReadAllBytes(JpgComMarcaNoCanto()), orientacao));
        var saida = Caminho("s.pdf");

        ImagemParaPdf.Converter([foto], new OpcoesImagemParaPdf(TamanhoPagina.DaImagem), saida);

        Assert.Equal([trocaOsLados ? (360, 216) : (216, 360)], Tamanhos(saida));
        Assert.Equal(cantoEsperado, CantoMaisEscuro(saida));
    }

    [Fact]
    public void Jpeg_sem_o_bloco_inicial_de_costume_e_aceito()
    {
        // Como os arquivos da Adobe e de alguns scanners: depois do início vem direto outro bloco.
        var original = File.ReadAllBytes(JpgComMarcaNoCanto());
        var fimDoPrimeiro = 4 + ((original[4] << 8) | original[5]);
        var foto = Caminho("sem-jfif.jpg");
        File.WriteAllBytes(foto, [.. original[..2], .. original[fimDoPrimeiro..]]);
        var saida = Caminho("s.pdf");

        Assert.Equal(new InfoImagem(300, 500), ImagemParaPdf.Inspecionar(foto));
        ImagemParaPdf.Converter([foto], new OpcoesImagemParaPdf(), saida);

        Assert.Equal([(595, 842)], Tamanhos(saida));
        Assert.Equal("cima-esquerda", CantoMaisEscuro(saida));
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(4, false)]
    [InlineData(1, false)]
    [InlineData(24, true)]
    [InlineData(8, true)]
    public void Bmp_com_paleta_sem_contagem_ou_gravado_de_cima_para_baixo_sai_certo(int bits, bool deCimaParaBaixo)
    {
        var imagem = CriarBmpComMarca($"marca{bits}.bmp", bits, deCimaParaBaixo);
        var saida = Caminho("s.pdf");

        ImagemParaPdf.Converter([imagem], new OpcoesImagemParaPdf(TamanhoPagina.DaImagem), saida);

        Assert.Equal([(200, 120)], Tamanhos(saida));
        Assert.Equal("cima-esquerda", CantoMaisEscuro(saida));
    }

    [Fact]
    public void Png_de_um_bit_e_recusado_com_orientacao_e_nao_como_arquivo_danificado()
    {
        var pdf = CriarAMao("pb.pdf", "/MediaBox [0 0 100 100]", "0 g 0 0 50 50 re f");
        var png = Caminho("pb.png");
        Ghostscript("-sDEVICE=pngmono", "-r72", "-sOutputFile=" + png, pdf);
        Assert.Equal(1, File.ReadAllBytes(png)[24]);

        var erro = Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Converter([png], new OpcoesImagemParaPdf(), Caminho("s.pdf")));

        Assert.Contains("pb.png", erro.Message);
        Assert.Contains("salve de novo", erro.Message);
        Assert.DoesNotContain("danificado", erro.Message);
        Assert.Throws<ErroPdfException>(() => ImagemParaPdf.Inspecionar(png));
        Assert.False(File.Exists(Caminho("s.pdf")));
    }

    // Apoio -------------------------------------------------------------------------------

    private string Caminho(string nome) => Path.Combine(_pasta, nome);

    private string CriarEmBranco(string nome, int largura, int altura, int[] giros)
    {
        var caminho = Caminho(nome);
        using var documento = new PdfDocument();
        foreach (var giro in giros)
        {
            var pagina = documento.AddPage();
            pagina.Width = XUnit.FromPoint(largura);
            pagina.Height = XUnit.FromPoint(altura);
            pagina.Rotate = giro;
        }

        documento.Save(caminho);
        return caminho;
    }

    /// <summary>PDF de uma página escrito à mão, para controlar as caixas da página e o desenho.</summary>
    private string CriarAMao(string nome, string caixas, string conteudo = "")
    {
        var objetos = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R {caixas} /Resources << >> /Contents 4 0 R >>",
            $"<< /Length {conteudo.Length} >>\nstream\n{conteudo}\nendstream",
        };
        using var arquivo = new MemoryStream();
        void Escrever(string texto) => arquivo.Write(Encoding.Latin1.GetBytes(texto));

        Escrever("%PDF-1.4\n");
        var posicoes = new List<long>();
        for (var i = 0; i < objetos.Length; i++)
        {
            posicoes.Add(arquivo.Position);
            Escrever($"{i + 1} 0 obj\n{objetos[i]}\nendobj\n");
        }

        var tabela = arquivo.Position;
        Escrever($"xref\n0 {objetos.Length + 1}\n0000000000 65535 f \n");
        posicoes.ForEach(p => Escrever($"{p:D10} 00000 n \n"));
        Escrever($"trailer\n<< /Size {objetos.Length + 1} /Root 1 0 R >>\nstartxref\n{tabela}\n%%EOF\n");
        var caminho = Caminho(nome);
        File.WriteAllBytes(caminho, arquivo.ToArray());
        return caminho;
    }

    /// <summary>BMP de 24 bits, cinza, a 72 dpi (um ponto de imagem por ponto de página).</summary>
    private string CriarBmp(string nome, int largura, int altura)
    {
        var linha = ((largura * 3) + 3) / 4 * 4;
        var dados = new byte[54 + (linha * altura)];
        Array.Fill(dados, (byte)0x80, 54, dados.Length - 54);
        using (var escritor = new BinaryWriter(new MemoryStream(dados)))
        {
            escritor.Write((byte)'B');
            escritor.Write((byte)'M');
            escritor.Write(dados.Length);
            escritor.Write(0);
            escritor.Write(54);
            escritor.Write(40);
            escritor.Write(largura);
            escritor.Write(altura);
            escritor.Write((short)1);
            escritor.Write((short)24);
            escritor.Write(0);
            escritor.Write(linha * altura);
            escritor.Write(2835);
            escritor.Write(2835);
            escritor.Write(0);
            escritor.Write(0);
        }

        var caminho = Caminho(nome);
        File.WriteAllBytes(caminho, dados);
        return caminho;
    }

    /// <summary>
    /// PNG e JPG de 300 x 500 pontos de imagem a 100 dpi, feitos pelo próprio app a partir de uma
    /// página cinza de 216 x 360 pontos (com uma faixa preta em cima, se pedido).
    /// </summary>
    private (string Png, string Jpg) CriarPngEJpg(bool faixaNoTopo = false)
    {
        var pasta = Caminho("img-" + Guid.NewGuid().ToString("N")[..8]);
        var desenho = "0.6 g 0 0 216 360 re f" + (faixaNoTopo ? " 0 g 0 324 216 36 re f" : "");
        var pdf = CriarAMao(Path.GetFileName(pasta) + ".pdf", "/MediaBox [0 0 216 360]", desenho);
        var png = ConversorPdf.ParaImagens(new ArquivoPdf(pdf), pasta, FormatoImagem.Png, 100).Single();
        var jpg = ConversorPdf.ParaImagens(new ArquivoPdf(pdf), pasta, FormatoImagem.Jpg, 100).Single();
        Assert.Equal((300, 500), TamanhoDoPng(png));
        return (png, jpg);
    }

    /// <summary>Insere no JPEG a anotação EXIF de orientação, como as câmeras de celular fazem.</summary>
    private static byte[] ComOrientacao(byte[] jpeg, int orientacao)
    {
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22,
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 0x2A, 0, 0, 0, 8,
            0, 1,
            0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientacao, 0, 0,
            0, 0, 0, 0,
        ];

        // Depois do primeiro bloco (JFIF), que guarda a resolução e precisa continuar em primeiro.
        Assert.Equal([0xFF, 0xE0], jpeg[2..4]);
        var fimDoPrimeiro = 4 + ((jpeg[4] << 8) | jpeg[5]);
        return [.. jpeg[..fimDoPrimeiro], .. exif, .. jpeg[fimDoPrimeiro..]];
    }

    private static (int Largura, int Altura) TamanhoDoPng(string caminho)
    {
        var bytes = File.ReadAllBytes(caminho);
        int Ler(int p) => (bytes[p] << 24) | (bytes[p + 1] << 16) | (bytes[p + 2] << 8) | bytes[p + 3];
        return (Ler(16), Ler(20));
    }

    private static List<(int Largura, int Altura)> Tamanhos(string pdf)
    {
        using var documento = PdfReader.Open(pdf, PdfDocumentOpenMode.Import);
        return documento.Pages.Cast<PdfPage>()
            .Select(p => ((int)Math.Round(p.Rotate is 90 or 270 ? p.Height.Point : p.Width.Point), (int)Math.Round(p.Rotate is 90 or 270 ? p.Width.Point : p.Height.Point)))
            .ToList();
    }

    private List<string> TextoPorPagina(string pdf)
    {
        var txt = Caminho("texto-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        try
        {
            ConversorPdf.ParaTexto(new ArquivoPdf(pdf), txt);
        }
        catch (ErroPdfException ex) when (ex.Message.Contains("OCR"))
        {
            return [];
        }

        var texto = File.ReadAllText(txt);
        File.Delete(txt);
        if (!texto.Contains("====="))
        {
            return [texto.Trim()];
        }

        return texto.Split("=====", StringSplitOptions.None)
            .Where((_, i) => i > 0 && i % 2 == 0)
            .Select(t => t.Trim())
            .ToList();
    }

    /// <summary>Verdadeiro se a metade direita da página tem tinta mais escura que a esquerda (medido em escala de cinza).</summary>
    private bool MetadeDireitaMaisEscura(string pdf)
    {
        // Converte cada metade num PGM (cinza, sem compressão) de 1 ponto por polegada e compara as médias.
        double Media(string recorte)
        {
            var saida = Caminho("m-" + Guid.NewGuid().ToString("N")[..8] + ".pgm");
            Ghostscript("-sDEVICE=pgmraw", "-r18", "-dDEVICEWIDTHPOINTS=180", "-dDEVICEHEIGHTPOINTS=216", "-dFIXEDMEDIA", "-sOutputFile=" + saida, "-c", recorte, "-f", pdf);
            var bytes = File.ReadAllBytes(saida);
            File.Delete(saida);
            return bytes[^(45 * 54)..].Average(b => (double)b);
        }

        var esquerda = Media("<</PageOffset [0 0]>> setpagedevice");
        var direita = Media("<</PageOffset [-180 0]>> setpagedevice");
        return direita < esquerda - 5;
    }

    /// <summary>JPG de 300 x 500 a 100 dpi (216 x 360 pontos), cinza, com um quadrado preto em cima, à esquerda.</summary>
    private string JpgComMarcaNoCanto()
    {
        var pasta = Caminho("marca-" + Guid.NewGuid().ToString("N")[..8]);
        var pdf = CriarAMao(Path.GetFileName(pasta) + ".pdf", "/MediaBox [0 0 216 360]", "0.7 g 0 0 216 360 re f 0 g 0 270 90 90 re f");
        return ConversorPdf.ParaImagens(new ArquivoPdf(pdf), pasta, FormatoImagem.Jpg, 100).Single();
    }

    /// <summary>
    /// BMP de 200 x 120 a 72 dpi, claro, com um retângulo preto em cima, à esquerda. Com paleta
    /// (1, 4 ou 8 bits), a contagem de cores fica em zero, como vários programas gravam.
    /// </summary>
    private string CriarBmpComMarca(string nome, int bits, bool deCimaParaBaixo)
    {
        const int largura = 200, altura = 120;
        var cores = bits <= 8 ? 1 << bits : 0;
        var linha = ((largura * bits) + 31) / 32 * 4;
        var inicio = 54 + (cores * 4);
        var dados = new byte[inicio + (linha * altura)];
        using (var escritor = new BinaryWriter(new MemoryStream(dados)))
        {
            escritor.Write((byte)'B');
            escritor.Write((byte)'M');
            escritor.Write(dados.Length);
            escritor.Write(0);
            escritor.Write(inicio);
            escritor.Write(40);
            escritor.Write(largura);
            escritor.Write(deCimaParaBaixo ? -altura : altura);
            escritor.Write((short)1);
            escritor.Write((short)bits);
            escritor.Write(0);
            escritor.Write(linha * altura);
            escritor.Write(2835);
            escritor.Write(2835);
            escritor.Write(0);
            escritor.Write(0);
            if (cores > 0)
            {
                // Cor 0 = branco, cor 1 = preto: o contrário da ordem mais comum, de propósito.
                escritor.Write(0x00FFFFFF);
                escritor.Write(0x00000000);
            }
        }

        for (var y = 0; y < altura; y++)
        {
            // y conta de cima para baixo na imagem vista; no arquivo comum a primeira linha é a de baixo.
            var noArquivo = deCimaParaBaixo ? y : altura - 1 - y;
            var posicao = inicio + (noArquivo * linha);
            for (var x = 0; x < largura; x++)
            {
                var preto = x < 80 && y < 50;
                switch (bits)
                {
                    case 24:
                        dados[posicao + (x * 3)] = dados[posicao + (x * 3) + 1] = dados[posicao + (x * 3) + 2] = preto ? (byte)0 : (byte)0xE0;
                        break;
                    case 8:
                        dados[posicao + x] = preto ? (byte)1 : (byte)0;
                        break;
                    case 4:
                        dados[posicao + (x / 2)] |= (byte)((preto ? 1 : 0) << (x % 2 == 0 ? 4 : 0));
                        break;
                    default:
                        dados[posicao + (x / 8)] |= (byte)((preto ? 1 : 0) << (7 - (x % 8)));
                        break;
                }
            }
        }

        var caminho = Caminho(nome);
        File.WriteAllBytes(caminho, dados);
        return caminho;
    }

    /// <summary>Em qual dos quatro cantos da primeira página há mais tinta escura.</summary>
    private string CantoMaisEscuro(string pdf)
    {
        // Página inteira num PGM (cinza, sem compressão) a 18 dpi; o fim do arquivo são os pontos.
        var (largura, altura) = Tamanhos(pdf)[0];
        var (l, a) = ((int)Math.Round(largura / 4.0), (int)Math.Round(altura / 4.0));
        var saida = Caminho("c-" + Guid.NewGuid().ToString("N")[..8] + ".pgm");
        Ghostscript("-sDEVICE=pgmraw", "-r18", "-dFirstPage=1", "-dLastPage=1", "-sOutputFile=" + saida, pdf);
        var pontos = File.ReadAllBytes(saida)[^(l * a)..];
        File.Delete(saida);

        double Media(int x0, int y0) => Enumerable.Range(y0, a / 2).SelectMany(y => Enumerable.Range(x0, l / 2).Select(x => (double)pontos[(y * l) + x])).Average();
        var cantos = new (string Nome, double Media)[]
        {
            ("cima-esquerda", Media(0, 0)),
            ("cima-direita", Media(l - (l / 2), 0)),
            ("baixo-esquerda", Media(0, a - (a / 2))),
            ("baixo-direita", Media(l - (l / 2), a - (a / 2))),
        };
        var ordenados = cantos.OrderBy(c => c.Media).ToArray();
        Assert.True(ordenados[0].Media < ordenados[1].Media - 10, "nenhum canto se destaca: " + string.Join(", ", cantos.Select(c => $"{c.Nome}={c.Media:0}")));
        return ordenados[0].Nome;
    }

    private sealed record Caixa(double X1, double Y1, double X2, double Y2);

    /// <summary>A caixa que envolve tudo o que foi desenhado em cada página, em pontos, como o leitor mostra.</summary>
    private List<Caixa> Caixas(string pdf, bool usarRecorte = false)
    {
        // 300 dpi bastam para a folga dos testes; a resolução padrão do "bbox" é lenta com imagens.
        var saida = usarRecorte ? Ghostscript("-sDEVICE=bbox", "-r300", "-dUseCropBox", pdf) : Ghostscript("-sDEVICE=bbox", "-r300", pdf);
        return saida.Split('\n')
            .Where(l => l.StartsWith("%%HiResBoundingBox:", StringComparison.Ordinal))
            .Select(l => l["%%HiResBoundingBox:".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray())
            .Select(n => new Caixa(n[0], n[1], n[2], n[3]))
            .ToList();
    }

    private static string Ghostscript(params string[] argumentos)
    {
        var inicio = new ProcessStartInfo(MotoresExternos.Ghostscript)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argumento in (string[])["-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER", .. argumentos])
        {
            inicio.ArgumentList.Add(argumento);
        }

        using var processo = Process.Start(inicio)!;
        var erro = processo.StandardError.ReadToEndAsync();
        var saida = processo.StandardOutput.ReadToEnd();
        processo.WaitForExit();
        return saida + "\n" + erro.Result.Replace("\r", "");
    }
}

using System.Diagnostics;
using System.Globalization;
using MultitarefaPdf.Core;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace MultitarefaPdf.Core.Tests;

/// <summary>
/// Testes de Marca d'água e de Cabeçalho e rodapé. A posição do que foi desenhado é medida pelo
/// Ghostscript (dispositivo "bbox"), que precisa da pasta ".tools\motores".
/// </summary>
public sealed class MarcaECabecalhoTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public MarcaECabecalhoTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    // Marca d'água ------------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Marca_diagonal_fica_centrada_e_dentro_da_pagina_tambem_girada(int giro)
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [giro, giro]);
        var antes = File.ReadAllBytes(entrada);
        var saida = Caminho("s.pdf");

        Assert.Equal(2, MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua("CONFIDENCIAL"), saida));

        var (largura, altura) = giro is 90 or 270 ? (500, 300) : (300, 500);
        var caixas = Caixas(saida);
        Assert.Equal(2, caixas.Count);
        foreach (var caixa in caixas)
        {
            Assert.InRange((caixa.X1 + caixa.X2) / 2, (largura / 2) - 6, (largura / 2) + 6);
            Assert.InRange((caixa.Y1 + caixa.Y2) / 2, (altura / 2) - 6, (altura / 2) + 6);
            Assert.True(caixa.X1 >= 0 && caixa.Y1 >= 0 && caixa.X2 <= largura && caixa.Y2 <= altura, $"fora da página: {caixa}");

            // Ocupa perto de 70% da diagonal: mais da metade de cada lado da página.
            Assert.InRange(caixa.X2 - caixa.X1, largura * 0.55, largura * 0.9);
            Assert.InRange(caixa.Y2 - caixa.Y1, altura * 0.55, altura * 0.9);
        }

        Assert.Equal(antes, File.ReadAllBytes(entrada));
    }

    [Theory]
    [InlineData(0, 300, 0.7)]
    [InlineData(90, 500, 0.7)]
    [InlineData(0, 300, 0.4)]
    public void Marca_deitada_ocupa_a_fracao_pedida_da_largura(int giro, int larguraVista, double tamanho)
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [giro]);
        var saida = Caminho("s.pdf");

        MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua("Cópia não válida", Diagonal: false, Tamanho: tamanho), saida);

        var caixa = Caixas(saida).Single();
        Assert.InRange(caixa.X2 - caixa.X1, larguraVista * tamanho * 0.93, larguraVista * tamanho * 1.02);
        Assert.InRange((caixa.X1 + caixa.X2) / 2, (larguraVista / 2) - 4, (larguraVista / 2) + 4);
        Assert.Contains("Cópia não válida", TextoPorPagina(saida).Single());
    }

    [Fact]
    public void Marca_translucida_nao_esconde_o_que_esta_embaixo_e_a_opaca_esconde()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);

        MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua("XXXX", Cor: CorMarca.Preto, Opacidade: 0.25), Caminho("leve.pdf"));
        MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua("XXXX", Cor: CorMarca.Preto, Opacidade: 1), Caminho("forte.pdf"));
        MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua("XXXX", Cor: CorMarca.Vermelho, Opacidade: 1), Caminho("vermelha.pdf"));

        // Preto a 25% sobre branco dá um cinza claro (perto de 191 em 255); a 100%, preto.
        Assert.InRange(TomMaisEscuro(Caminho("leve.pdf")), 170, 215);
        Assert.InRange(TomMaisEscuro(Caminho("forte.pdf")), 0, 40);
        Assert.InRange(TomMaisEscuro(Caminho("vermelha.pdf")), 50, 120);
    }

    [Fact]
    public void Marca_vai_em_paginas_de_tamanhos_diferentes_e_em_pdf_com_senha()
    {
        var livre = Caminho("livre.pdf");
        using (var documento = new PdfDocument())
        {
            documento.Info.Title = "Contrato social";
            foreach (var (l, a) in ((int, int)[])[(300, 500), (842, 595), (100, 100)])
            {
                var pagina = documento.AddPage();
                pagina.Width = XUnit.FromPoint(l);
                pagina.Height = XUnit.FromPoint(a);
            }

            documento.Save(livre);
        }

        var protegido = Caminho("protegido.pdf");
        using (var documento = PdfReader.Open(livre, PdfDocumentOpenMode.Modify))
        {
            documento.SecuritySettings.UserPassword = "ação";
            documento.Save(protegido);
        }

        MarcaDaguaPdf.Aplicar(new ArquivoPdf(livre), new OpcoesMarcaDagua("RASCUNHO"), Caminho("s1.pdf"));
        Assert.Throws<SenhaNecessariaException>(() => MarcaDaguaPdf.Aplicar(new ArquivoPdf(protegido), new OpcoesMarcaDagua("RASCUNHO"), Caminho("s2.pdf")));
        Assert.Equal(3, MarcaDaguaPdf.Aplicar(new ArquivoPdf(protegido, "ação"), new OpcoesMarcaDagua("RASCUNHO"), Caminho("s2.pdf")));

        foreach (var saida in (string[])[Caminho("s1.pdf"), Caminho("s2.pdf")])
        {
            var caixas = Caixas(saida);
            Assert.Equal(3, caixas.Count);
            Assert.InRange(caixas[0].X2 - caixas[0].X1, 165, 270);
            Assert.InRange(caixas[1].X2 - caixas[1].X1, 460, 760);
            Assert.InRange(caixas[2].X2 - caixas[2].X1, 55, 90);
        }

        using var resultado = PdfReader.Open(Caminho("s1.pdf"), PdfDocumentOpenMode.Import);
        Assert.Equal("Contrato social", resultado.Info.Title);
    }

    [Fact]
    public void Marca_recusa_opcoes_invalidas_sem_gravar()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        var saida = Caminho("s.pdf");
        var arquivo = new ArquivoPdf(entrada);

        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("   "), saida));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua(new string('A', 61)), saida));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("duas\nlinhas"), saida));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("ok 😀"), saida));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("ok", Opacidade: 0), saida));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("ok", Opacidade: double.NaN), saida));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("ok", Tamanho: 1.5), saida));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("ok"), entrada));
        Assert.False(File.Exists(saida));
    }

    // Cabeçalho e rodapé ------------------------------------------------------------------

    [Fact]
    public void Codigos_sao_trocados_em_cada_pagina()
    {
        var entrada = CriarEmBranco("Balancete 2026.pdf", 400, 500, [0, 0, 0]);
        var antes = File.ReadAllBytes(entrada);
        var saida = Caminho("s.pdf");
        var opcoes = new OpcoesCabecalhoRodape(
            CabecalhoEsquerda: "{arquivo}",
            CabecalhoDireita: "Emitido em {data}",
            RodapeCentro: "Página {pagina} de {total}",
            Data: new DateOnly(2026, 3, 9));

        Assert.Equal(3, CabecalhoRodapePdf.Aplicar(new ArquivoPdf(entrada), opcoes, saida));

        var textos = TextoPorPagina(saida);
        Assert.Equal(3, textos.Count);
        for (var i = 0; i < 3; i++)
        {
            Assert.Contains("Balancete 2026", textos[i]);
            Assert.Contains("Emitido em 09/03/2026", textos[i]);
            Assert.Contains($"Página {i + 1} de 3", textos[i]);
        }

        Assert.Equal(antes, File.ReadAllBytes(entrada));
    }

    [Fact]
    public void Troca_de_codigos_ignora_maiusculas_e_nao_reexamina_o_que_entrou()
    {
        Assert.Equal("3/9 - 01/02/2026 - {total}", CabecalhoRodapePdf.Preencher("{PAGINA}/{Total} - {data} - {arquivo}", 3, 9, "01/02/2026", "{total}"));
        Assert.Equal("{outra} {pagina", CabecalhoRodapePdf.Preencher("{outra} {pagina", 3, 9, "", ""));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(270)]
    public void Cada_texto_fica_no_seu_canto_respeitando_a_margem(int giro)
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [giro]);
        var (largura, altura) = giro is 90 or 270 ? (500, 300) : (300, 500);

        Caixa So(OpcoesCabecalhoRodape opcoes)
        {
            var saida = Caminho("s-" + Guid.NewGuid().ToString("N")[..8] + ".pdf");
            CabecalhoRodapePdf.Aplicar(new ArquivoPdf(entrada), opcoes, saida);
            return Caixas(saida).Single();
        }

        var cimaEsquerda = So(new OpcoesCabecalhoRodape(CabecalhoEsquerda: "HHH"));
        Assert.InRange(cimaEsquerda.X1, 27, 31);
        Assert.InRange(cimaEsquerda.Y2, altura - 31, altura - 26);

        var cimaDireita = So(new OpcoesCabecalhoRodape(CabecalhoDireita: "HHH"));
        Assert.InRange(cimaDireita.X2, largura - 31, largura - 27);

        var cimaCentro = So(new OpcoesCabecalhoRodape(CabecalhoCentro: "HHH"));
        Assert.InRange((cimaCentro.X1 + cimaCentro.X2) / 2, (largura / 2) - 2, (largura / 2) + 2);

        var baixoDireita = So(new OpcoesCabecalhoRodape(RodapeDireita: "HHH", Margem: 50));
        Assert.InRange(baixoDireita.X2, largura - 53, largura - 49);
        Assert.InRange(baixoDireita.Y1, 49, 52);

        var tudo = So(new OpcoesCabecalhoRodape("HHH", "HHH", "HHH", "HHH", "HHH", "HHH"));
        Assert.InRange(tudo.X1, 27, 31);
        Assert.InRange(tudo.X2, largura - 31, largura - 27);
        Assert.InRange(tudo.Y1, 27, 30);
        Assert.InRange(tudo.Y2, altura - 31, altura - 26);
    }

    [Fact]
    public void Texto_comprido_tem_a_letra_reduzida_para_caber_entre_as_margens()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        var saida = Caminho("s.pdf");
        var comprido = string.Join(" ", Enumerable.Repeat("Escritório Contábil", 5));

        CabecalhoRodapePdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCabecalhoRodape(RodapeEsquerda: comprido, RodapeDireita: "Página {pagina}"), saida);

        var caixa = Caixas(saida).Single();
        Assert.InRange(caixa.X1, 26.5, 31);
        Assert.InRange(caixa.X2, 300 - 31, 300 - 26.5);
        Assert.InRange(caixa.Y2 - caixa.Y1, 1.5, 6);
        Assert.Contains("Página 1", TextoPorPagina(saida).Single());
    }

    [Fact]
    public void Pula_a_capa_quando_pedido()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0, 0, 0]);
        var saida = Caminho("s.pdf");

        Assert.Equal(2, CabecalhoRodapePdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCabecalhoRodape(RodapeCentro: "{pagina}/{total}", APartirDaPagina: 2), saida));

        Assert.Equal(["", "2/3", "3/3"], TextoPorPagina(saida));
    }

    [Fact]
    public void Cabecalho_recusa_opcoes_invalidas_sem_gravar()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0, 0]);
        var saida = Caminho("s.pdf");
        var arquivo = new ArquivoPdf(entrada);

        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(), saida));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: "  "), saida));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: new string('A', 151)), saida));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: "a\nb"), saida));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: "a", APartirDaPagina: 3), saida));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: "a", APartirDaPagina: 0), saida));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: "a", TamanhoFonte: 2), saida));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: "a", Margem: -1), saida));
        Assert.False(File.Exists(saida));
    }

    [Fact]
    public void Marca_continua_translucida_em_pdf_de_versao_antiga()
    {
        // Como os arquivos de muitos geradores de boleto e nota: versão 1.3, que não conhece transparência.
        var entrada = Caminho("antigo.pdf");
        using (var documento = new PdfDocument())
        {
            documento.Version = 13;
            var pagina = documento.AddPage();
            pagina.Width = XUnit.FromPoint(300);
            pagina.Height = XUnit.FromPoint(500);
            documento.Save(entrada);
        }

        Assert.StartsWith("%PDF-1.3", File.ReadAllText(entrada)[..8]);
        var saida = Caminho("s.pdf");

        MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua("XXXX", Cor: CorMarca.Preto, Opacidade: 0.25), saida);

        Assert.StartsWith("%PDF-1.4", File.ReadAllText(saida)[..8]);
        Assert.InRange(TomMaisEscuro(saida), 170, 215);
    }

    [Theory]
    [InlineData("PAGO", true, 0.9, 300, 500)]
    [InlineData("CÓPIA", true, 0.9, 300, 500)]
    [InlineData("X", true, 0.7, 283, 142)]
    [InlineData("Ág", false, 0.9, 283, 142)]
    [InlineData("CÓPIA", true, 0.7, 227, 1700)]
    [InlineData("CONFIDENCIAL", true, 0.9, 500, 300)]
    public void Marca_com_texto_curto_nao_e_cortada_nas_bordas(string texto, bool diagonal, double tamanho, int largura, int altura)
    {
        // A página visível é um recorte no meio de uma área maior, para a tinta que passar da
        // borda poder ser medida em vez de sumir.
        var entrada = Caminho("recorte.pdf");
        using (var documento = new PdfDocument())
        {
            var pagina = documento.AddPage();
            pagina.MediaBox = new PdfRectangle(new XPoint(0, 0), new XPoint(largura + 800, altura + 800));
            pagina.CropBox = new PdfRectangle(new XPoint(400, 400), new XPoint(400 + largura, 400 + altura));
            documento.Save(entrada);
        }

        var saida = Caminho("s.pdf");
        MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua(texto, diagonal, Tamanho: tamanho), saida);

        var caixa = Caixas(saida).Single();
        Assert.True(caixa.X1 >= 400 && caixa.Y1 >= 400 && caixa.X2 <= 400 + largura && caixa.Y2 <= 400 + altura, $"tinta fora da página visível: {caixa}");
        Assert.InRange((caixa.X1 + caixa.X2) / 2, 400 + (largura / 2) - 12, 400 + (largura / 2) + 12);
    }

    [Fact]
    public void Marca_cresce_com_a_pagina_grande()
    {
        var entrada = CriarEmBranco("a0.pdf", 2384, 3370, [0]);
        var saida = Caminho("s.pdf");

        MarcaDaguaPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesMarcaDagua("CÓPIA", Diagonal: false, Tamanho: 0.7), saida);

        var caixa = Caixas(saida).Single();
        Assert.InRange(caixa.X2 - caixa.X1, 2384 * 0.6, 2384 * 0.72);
    }

    [Fact]
    public void Texto_colado_e_arrumado_e_simbolo_que_a_letra_nao_tem_e_recusado()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        var arquivo = new ArquivoPdf(entrada);
        var saida = Caminho("s.pdf");

        // Tabulação vira espaço, o espaço invisível some e o acento separado se junta à letra.
        MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("CO\u0301PIA\tNA\u0303O\u200B VALE", Diagonal: false), saida);
        Assert.Equal("CÓPIA NÃO VALE", TextoPorPagina(saida).Single());
        File.Delete(saida);

        var erro = Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Aplicar(arquivo, new OpcoesMarcaDagua("PAGO ✔"), saida));
        Assert.Contains("✔", erro.Message);
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Validar(new OpcoesMarcaDagua("机密")));
        Assert.Throws<ErroPdfException>(() => MarcaDaguaPdf.Validar(new OpcoesMarcaDagua("\u200B\u200B")));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Validar(new OpcoesCabecalhoRodape(RodapeCentro: "Visto ☑")));
        Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(arquivo, new OpcoesCabecalhoRodape(RodapeCentro: "C\uFFFDPIA"), saida));
        Assert.False(File.Exists(saida));

        // Os símbolos comuns em documentos brasileiros continuam aceitos.
        MarcaDaguaPdf.Validar(new OpcoesMarcaDagua("Nº 1ª via – R$ 10,00 § 2º ½ €"));
        CabecalhoRodapePdf.Validar(new OpcoesCabecalhoRodape(CabecalhoCentro: "Ação “entre aspas” — 100% · ©"));
    }

    [Fact]
    public void Codigo_da_pagina_tambem_vale_com_acento()
    {
        Assert.Equal("Página 3 de 9", CabecalhoRodapePdf.Preencher("Página {página} de {total}", 3, 9, "", ""));
        Assert.Equal("3", CabecalhoRodapePdf.Preencher("{PÁGINA}", 3, 9, "", ""));
    }

    [Fact]
    public void Nome_de_arquivo_com_emoji_so_atrapalha_quando_o_nome_e_pedido()
    {
        var entrada = CriarEmBranco("Relatório 😀.pdf", 300, 500, [0]);
        var saida = Caminho("s.pdf");

        CabecalhoRodapePdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCabecalhoRodape(RodapeCentro: "Página {pagina}"), saida);
        Assert.Equal("Página 1", TextoPorPagina(saida).Single());
        File.Delete(saida);

        var erro = Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCabecalhoRodape(RodapeCentro: "{ARQUIVO}"), saida));
        Assert.Contains("{arquivo}", erro.Message);
        Assert.False(File.Exists(saida));
    }

    [Fact]
    public void Texto_que_nao_cabe_nem_com_a_menor_letra_e_recusado_sem_gravar()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        var saida = Caminho("s.pdf");
        var enorme = new string('W', 150);

        var erro = Assert.Throws<ErroPdfException>(() => CabecalhoRodapePdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCabecalhoRodape(enorme, enorme, enorme), saida));

        Assert.Contains("cabeçalho", erro.Message);
        Assert.False(File.Exists(saida));
    }

    [Fact]
    public void Reconhece_arquivo_que_se_declara_pdf_a()
    {
        var comum = CriarEmBranco("comum.pdf", 300, 500, [0]);
        var arquivado = Caminho("arquivado.pdf");
        File.WriteAllBytes(arquivado, [.. File.ReadAllBytes(comum), .. "\n% <pdfaid:part>1</pdfaid:part>\n"u8]);

        // A marca cai exatamente na emenda entre dois blocos de leitura de 1 MB.
        var naEmenda = Caminho("emenda.pdf");
        File.WriteAllBytes(naEmenda, [.. new byte[(1 << 20) - 5], .. "pdfaid:part"u8, .. new byte[100]]);

        Assert.False(PdfA.Declarado(comum));
        Assert.True(PdfA.Declarado(arquivado));
        Assert.True(PdfA.Declarado(naEmenda));
        Assert.False(PdfA.Declarado(Caminho("nao-existe.pdf")));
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

    private List<string> TextoPorPagina(string pdf)
    {
        var txt = Caminho("texto-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        ConversorPdf.ParaTexto(new ArquivoPdf(pdf), txt);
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

    /// <summary>O ponto mais escuro da primeira página, de 0 (preto) a 255 (branco).</summary>
    private int TomMaisEscuro(string pdf)
    {
        var saida = Caminho("t-" + Guid.NewGuid().ToString("N")[..8] + ".pgm");
        Ghostscript("-sDEVICE=pgmraw", "-r72", "-dFirstPage=1", "-dLastPage=1", "-sOutputFile=" + saida, pdf);
        var pontos = File.ReadAllBytes(saida)[^(300 * 500)..];
        File.Delete(saida);
        return pontos.Min();
    }

    private sealed record Caixa(double X1, double Y1, double X2, double Y2);

    /// <summary>A caixa que envolve tudo o que foi desenhado em cada página, em pontos, como o leitor mostra.</summary>
    private List<Caixa> Caixas(string pdf) =>
        Ghostscript("-sDEVICE=bbox", "-r300", pdf).Split('\n')
            .Where(l => l.StartsWith("%%HiResBoundingBox:", StringComparison.Ordinal))
            .Select(l => l["%%HiResBoundingBox:".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray())
            .Select(n => new Caixa(n[0], n[1], n[2], n[3]))
            .ToList();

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

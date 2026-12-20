using MultitarefaPdf.Core;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Security;

namespace MultitarefaPdf.Core.Tests;

/// <summary>
/// Cada página dos PDFs de teste tem uma largura diferente (100 + número da página),
/// o que permite conferir quais páginas foram parar no resultado e em que ordem.
/// </summary>
public sealed class OrganizadorPdfTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public OrganizadorPdfTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    [Fact]
    public void Conta_paginas()
    {
        Assert.Equal(7, OrganizadorPdf.ContarPaginas(new ArquivoPdf(Criar("a.pdf", 7))));
    }

    [Fact]
    public void Junta_na_ordem_dada()
    {
        var a = Criar("a.pdf", 2);
        var b = Criar("b.pdf", 3, primeiraLargura: 201);
        var saida = Caminho("junto.pdf");

        OrganizadorPdf.Juntar([new ArquivoPdf(b), new ArquivoPdf(a)], saida);

        Assert.Equal([201, 202, 203, 101, 102], Larguras(saida));
    }

    [Fact]
    public void Juntar_exige_dois_arquivos()
    {
        var a = Criar("a.pdf", 2);
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Juntar([new ArquivoPdf(a)], Caminho("s.pdf")));
    }

    [Fact]
    public void Extrai_paginas_na_ordem_pedida()
    {
        var saida = Caminho("extraido.pdf");
        OrganizadorPdf.Extrair(new ArquivoPdf(Criar("a.pdf", 5)), [4, 1, 1], saida);
        Assert.Equal([104, 101, 101], Larguras(saida));
    }

    [Fact]
    public void Extrair_recusa_pagina_inexistente()
    {
        var a = Criar("a.pdf", 3);
        var erro = Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Extrair(new ArquivoPdf(a), [4], Caminho("s.pdf")));
        Assert.Contains("página 4", erro.Message);
        Assert.False(File.Exists(Caminho("s.pdf")));
    }

    [Fact]
    public void Reordena_paginas()
    {
        var saida = Caminho("reordenado.pdf");
        OrganizadorPdf.Reordenar(new ArquivoPdf(Criar("a.pdf", 3)), [3, 1, 2], saida);
        Assert.Equal([103, 101, 102], Larguras(saida));
    }

    [Theory]
    [InlineData(new[] { 1, 2 })]
    [InlineData(new[] { 1, 1, 2 })]
    public void Reordenar_exige_todas_as_paginas_uma_vez(int[] ordem)
    {
        var a = Criar("a.pdf", 3);
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Reordenar(new ArquivoPdf(a), ordem, Caminho("s.pdf")));
    }

    [Fact]
    public void Exclui_paginas()
    {
        var saida = Caminho("sem.pdf");
        OrganizadorPdf.Excluir(new ArquivoPdf(Criar("a.pdf", 5)), [2, 5], saida);
        Assert.Equal([101, 103, 104], Larguras(saida));
    }

    [Fact]
    public void Excluir_recusa_remover_tudo()
    {
        var a = Criar("a.pdf", 2);
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Excluir(new ArquivoPdf(a), [1, 2], Caminho("s.pdf")));
    }

    [Fact]
    public void Divide_a_cada_n_paginas()
    {
        var partes = OrganizadorPdf.DividirACada(new ArquivoPdf(Criar("doc.pdf", 5)), 2, Caminho("partes"));

        Assert.Equal(["doc_parte01.pdf", "doc_parte02.pdf", "doc_parte03.pdf"], partes.Select(Path.GetFileName));
        Assert.Equal([101, 102], Larguras(partes[0]));
        Assert.Equal([103, 104], Larguras(partes[1]));
        Assert.Equal([105], Larguras(partes[2]));
    }

    [Fact]
    public void Divide_por_intervalos()
    {
        var partes = OrganizadorPdf.DividirPorIntervalos(new ArquivoPdf(Criar("doc.pdf", 5)), ["1-2", "4-"], Caminho("partes"));

        Assert.Equal(2, partes.Count);
        Assert.Equal([101, 102], Larguras(partes[0]));
        Assert.Equal([104, 105], Larguras(partes[1]));
    }

    [Fact]
    public void Dividir_por_intervalo_invalido_da_erro_legivel()
    {
        var a = Criar("doc.pdf", 3);
        var erro = Assert.Throws<ErroPdfException>(() => OrganizadorPdf.DividirPorIntervalos(new ArquivoPdf(a), ["1-9"], Caminho("partes")));
        Assert.Contains("página 9", erro.Message);
    }

    [Fact]
    public void Gira_so_as_paginas_pedidas()
    {
        var saida = Caminho("girado.pdf");
        OrganizadorPdf.Girar(new ArquivoPdf(Criar("a.pdf", 3)), [2], 90, saida);
        Assert.Equal([0, 90, 0], Rotacoes(saida));
    }

    [Fact]
    public void Gira_o_documento_inteiro_e_acumula_giros()
    {
        var primeiro = Caminho("g1.pdf");
        var segundo = Caminho("g2.pdf");
        OrganizadorPdf.Girar(new ArquivoPdf(Criar("a.pdf", 2)), null, 270, primeiro);
        OrganizadorPdf.Girar(new ArquivoPdf(primeiro), null, 180, segundo);
        Assert.Equal([90, 90], Rotacoes(segundo));
    }

    [Fact]
    public void Girar_recusa_angulo_invalido()
    {
        var a = Criar("a.pdf", 1);
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Girar(new ArquivoPdf(a), null, 45, Caminho("s.pdf")));
    }

    [Fact]
    public void Nao_grava_por_cima_da_entrada()
    {
        var a = Criar("a.pdf", 3);
        var antes = File.ReadAllBytes(a);

        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Girar(new ArquivoPdf(a), null, 90, a));

        Assert.Equal(antes, File.ReadAllBytes(a));
    }

    [Fact]
    public void Arquivo_que_nao_e_pdf_da_erro_legivel()
    {
        var falso = Caminho("falso.pdf");
        File.WriteAllText(falso, "isto não é um PDF");

        var erro = Assert.Throws<ErroPdfException>(() => OrganizadorPdf.ContarPaginas(new ArquivoPdf(falso)));
        Assert.IsNotType<SenhaNecessariaException>(erro);
    }

    [Fact]
    public void Arquivo_inexistente_da_erro_legivel()
    {
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.ContarPaginas(new ArquivoPdf(Caminho("nao-existe.pdf"))));
    }

    [Fact]
    public void Pdf_protegido_pede_senha_e_abre_com_a_senha_certa()
    {
        var protegido = Criar("protegido.pdf", 2, senha: "segredo");

        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.ContarPaginas(new ArquivoPdf(protegido)));
        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.ContarPaginas(new ArquivoPdf(protegido, "errada")));
        Assert.Equal(2, OrganizadorPdf.ContarPaginas(new ArquivoPdf(protegido, "segredo")));
    }

    [Fact]
    public void Nao_deixa_arquivo_temporario_na_pasta()
    {
        var saida = Caminho("limpo", "s.pdf");
        OrganizadorPdf.Extrair(new ArquivoPdf(Criar("a.pdf", 2)), [1], saida);
        Assert.Equal(["s.pdf"], Directory.GetFiles(Path.GetDirectoryName(saida)!).Select(Path.GetFileName));
    }

    [Fact]
    public void Pdf_cortado_pela_metade_da_erro_legivel()
    {
        var inteiro = File.ReadAllBytes(Criar("a.pdf", 3));
        var cortado = Caminho("cortado.pdf");
        File.WriteAllBytes(cortado, inteiro[..(inteiro.Length / 2)]);
        var soCabecalho = Caminho("cabecalho.pdf");
        File.WriteAllText(soCabecalho, "%PDF-1.4\n");
        var vazio = Caminho("vazio.pdf");
        File.WriteAllBytes(vazio, []);

        foreach (var arquivo in new[] { cortado, soCabecalho, vazio })
        {
            Assert.Throws<ErroPdfException>(() => OrganizadorPdf.ContarPaginas(new ArquivoPdf(arquivo)));
            Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Extrair(new ArquivoPdf(arquivo), [1], Caminho("s.pdf")));
        }
    }

    [Fact]
    public void Extrair_nao_leva_escondidas_as_paginas_apontadas_por_links()
    {
        // Página 1 com um link interno para a página 2, como num sumário.
        var entrada = Caminho("sumario.pdf");
        using (var documento = new PdfDocument())
        {
            var primeira = documento.AddPage();
            var segunda = documento.AddPage();
            documento.AddPage();

            var link = new PdfDictionary(documento);
            link.Elements["/Type"] = new PdfName("/Annot");
            link.Elements["/Subtype"] = new PdfName("/Link");
            link.Elements["/Rect"] = new PdfRectangle(new PdfSharp.Drawing.XRect(10, 10, 50, 20));
            link.Elements["/Dest"] = new PdfArray(documento, segunda.Reference!, new PdfName("/Fit"));
            documento.Internals.AddObject(link);
            primeira.Elements["/Annots"] = new PdfArray(documento, link.Reference!);
            documento.Save(entrada);
        }

        Assert.Equal(1, Links(entrada));

        var extraido = Caminho("so-a-primeira.pdf");
        var semAUltima = Caminho("sem-a-ultima.pdf");
        OrganizadorPdf.Extrair(new ArquivoPdf(entrada), [1], extraido);
        OrganizadorPdf.Excluir(new ArquivoPdf(entrada), [3], semAUltima);

        Assert.Equal(1, PaginasGravadasNoArquivo(extraido));
        Assert.Equal(0, Links(extraido));

        // Quando a página de destino também vai para o resultado, o link continua.
        Assert.Equal(2, PaginasGravadasNoArquivo(semAUltima));
        Assert.Equal(1, Links(semAUltima));
    }

    [Fact]
    public void Dividir_nao_substitui_arquivos_existentes_sem_autorizacao()
    {
        var pasta = Caminho("partes");
        var doc = new ArquivoPdf(Criar("doc.pdf", 4));
        OrganizadorPdf.DividirACada(doc, 2, pasta);
        var antes = File.ReadAllBytes(Path.Combine(pasta, "doc_parte01.pdf"));

        var erro = Assert.Throws<ArquivosExistentesException>(() => OrganizadorPdf.DividirACada(doc, 1, pasta));

        Assert.Equal(2, erro.Arquivos.Count);
        Assert.Equal(antes, File.ReadAllBytes(Path.Combine(pasta, "doc_parte01.pdf")));
        Assert.Equal(2, Directory.GetFiles(pasta).Length);

        var partes = OrganizadorPdf.DividirACada(doc, 1, pasta, sobrescrever: true);
        Assert.Equal(4, partes.Count);
        Assert.Equal([101], Larguras(partes[0]));
        Assert.Equal(4, Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public void Dividir_com_numero_enorme_gera_uma_parte_so()
    {
        var partes = OrganizadorPdf.DividirACada(new ArquivoPdf(Criar("doc.pdf", 3)), int.MaxValue, Caminho("partes"));
        Assert.Single(partes);
        Assert.Equal([101, 102, 103], Larguras(partes[0]));
    }

    [Fact]
    public void Nao_grava_por_cima_da_entrada_por_outro_caminho_para_o_mesmo_arquivo()
    {
        var a = Criar("a.pdf", 3);
        var antes = File.ReadAllBytes(a);
        var outroNome = @"\\?\" + a;

        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Extrair(new ArquivoPdf(a), [1], outroNome));
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Girar(new ArquivoPdf(a), null, 90, outroNome));
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.Juntar([new ArquivoPdf(Criar("b.pdf", 1)), new ArquivoPdf(a)], outroNome));

        Assert.Equal(antes, File.ReadAllBytes(a));
        Assert.DoesNotContain(Directory.GetFiles(_pasta), f => f.EndsWith(".tmp"));
    }

    [Fact]
    public void Girar_e_reordenar_preservam_titulo_e_marcadores()
    {
        var entrada = Caminho("balancete.pdf");
        using (var documento = new PdfDocument())
        {
            for (var i = 0; i < 3; i++)
            {
                documento.AddPage().Width = PdfSharp.Drawing.XUnit.FromPoint(101 + i);
            }

            documento.Info.Title = "Balancete 2026";
            documento.Outlines.Add("Ativo", documento.Pages[1]);
            documento.Save(entrada);
        }

        var girado = Caminho("girado.pdf");
        var reordenado = Caminho("reordenado.pdf");
        OrganizadorPdf.Girar(new ArquivoPdf(entrada), [1], 90, girado);
        OrganizadorPdf.Reordenar(new ArquivoPdf(entrada), [3, 1, 2], reordenado);

        foreach (var saida in new[] { girado, reordenado })
        {
            using var documento = PdfReader.Open(saida, PdfDocumentOpenMode.Modify);
            Assert.Equal("Balancete 2026", documento.Info.Title);
            Assert.Single(documento.Outlines);
        }

        Assert.Equal([90, 0, 0], Rotacoes(girado));
        Assert.Equal([103, 101, 102], Larguras(reordenado));
    }

    [Fact]
    public void Extrair_leva_o_titulo_do_documento()
    {
        var entrada = Caminho("titulo.pdf");
        using (var documento = new PdfDocument())
        {
            documento.AddPage();
            documento.AddPage();
            documento.Info.Title = "Contrato social";
            documento.Save(entrada);
        }

        var saida = Caminho("s.pdf");
        OrganizadorPdf.Extrair(new ArquivoPdf(entrada), [2], saida);

        using var resultado = PdfReader.Open(saida, PdfDocumentOpenMode.Import);
        Assert.Equal("Contrato social", resultado.Info.Title);
    }

    [Fact]
    public void Inspecionar_informa_se_o_arquivo_e_protegido()
    {
        Assert.Equal(new InfoPdf(2, false), OrganizadorPdf.Inspecionar(new ArquivoPdf(Criar("livre.pdf", 2))));
        Assert.Equal(new InfoPdf(2, true), OrganizadorPdf.Inspecionar(new ArquivoPdf(Criar("protegido.pdf", 2, senha: "segredo"), "segredo")));
    }

    [Fact]
    public void Girar_e_reordenar_funcionam_em_pdf_protegido_com_a_senha()
    {
        var protegido = new ArquivoPdf(Criar("protegido.pdf", 2, senha: "segredo"), "segredo");
        var girado = Caminho("girado.pdf");
        var reordenado = Caminho("reordenado.pdf");

        OrganizadorPdf.Girar(protegido, [2], 180, girado);
        OrganizadorPdf.Reordenar(protegido, [2, 1], reordenado);

        Assert.Equal([0, 180], Rotacoes(girado));
        Assert.Equal([102, 101], Larguras(reordenado));
    }

    [Fact]
    public void Pdf_so_com_restricoes_exige_a_senha_do_autor()
    {
        var restrito = Caminho("restrito.pdf");
        using (var documento = new PdfDocument())
        {
            documento.AddPage();
            documento.AddPage();
            documento.SecuritySettings.OwnerPassword = "autor";
            documento.SecuritySettings.PermitPrint = false;
            documento.Save(restrito);
        }

        var semSenha = Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.ContarPaginas(new ArquivoPdf(restrito)));
        Assert.True(semSenha.SoRestricoes);
        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Extrair(new ArquivoPdf(restrito), [1], Caminho("s.pdf")));
        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Girar(new ArquivoPdf(restrito, "errada"), null, 90, Caminho("s.pdf")));
        Assert.False(File.Exists(Caminho("s.pdf")));

        Assert.Equal(new InfoPdf(2, true), OrganizadorPdf.Inspecionar(new ArquivoPdf(restrito, "autor")));
        OrganizadorPdf.Extrair(new ArquivoPdf(restrito, "autor"), [2], Caminho("s.pdf"));
        Assert.Equal(1, OrganizadorPdf.ContarPaginas(new ArquivoPdf(Caminho("s.pdf"))));
    }

    [Fact]
    public void Grava_arquivo_com_nome_longo()
    {
        var saida = Caminho(new string('n', 225) + ".pdf");
        OrganizadorPdf.Extrair(new ArquivoPdf(Criar("a.pdf", 2)), [1], saida);
        Assert.Equal([101], Larguras(saida));
    }

    /// <summary>Conta os objetos de página gravados no arquivo, inclusive os que nenhum leitor mostra.</summary>
    private static int PaginasGravadasNoArquivo(string caminho)
    {
        var bruto = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(caminho));
        return System.Text.RegularExpressions.Regex.Matches(bruto, @"/Type\s*/Page(?![a-zA-Z])").Count;
    }

    private static int Links(string caminho)
    {
        using var documento = PdfReader.Open(caminho, PdfDocumentOpenMode.Import);
        var anotacoes = documento.Pages[0].Elements.GetArray("/Annots");
        return anotacoes?.Elements.Count ?? 0;
    }

    private string Caminho(params string[] partes) => Path.Combine([_pasta, .. partes]);

    private string Criar(string nome, int paginas, int primeiraLargura = 101, string? senha = null)
    {
        var caminho = Caminho(nome);
        using var documento = new PdfDocument();
        for (var i = 0; i < paginas; i++)
        {
            var pagina = documento.AddPage();
            pagina.Width = PdfSharp.Drawing.XUnit.FromPoint(primeiraLargura + i);
            pagina.Height = PdfSharp.Drawing.XUnit.FromPoint(300);
        }

        if (senha is not null)
        {
            documento.SecuritySettings.UserPassword = senha;
            documento.SecuritySettings.OwnerPassword = senha + "-dono";
            documento.SecurityHandler.SetEncryption(PdfDefaultEncryption.V5);
        }

        documento.Save(caminho);
        return caminho;
    }

    private static int[] Larguras(string caminho)
    {
        using var documento = PdfReader.Open(caminho, PdfDocumentOpenMode.Import);
        return documento.Pages.Cast<PdfPage>().Select(p => (int)Math.Round(p.Width.Point)).ToArray();
    }

    private static int[] Rotacoes(string caminho)
    {
        using var documento = PdfReader.Open(caminho, PdfDocumentOpenMode.Import);
        return documento.Pages.Cast<PdfPage>().Select(p => p.Rotate).ToArray();
    }
}

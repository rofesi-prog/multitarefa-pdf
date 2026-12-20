using MultitarefaPdf.Core;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core.Tests;

/// <summary>
/// Testes das ferramentas que usam Ghostscript e QPDF. Precisam da pasta ".tools\motores"
/// na raiz do repositório (ela não vai para o git).
/// </summary>
public sealed class MotoresTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public MotoresTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    [Fact]
    public void Comprime_pdf_com_imagem_e_mantem_as_paginas()
    {
        var entrada = CriarComImagem("digitalização.pdf", paginas: 2);
        var antes = File.ReadAllBytes(entrada);
        var saida = Caminho("saída comprimida.pdf");

        var resultado = CompressorPdf.Comprimir(new ArquivoPdf(entrada), saida, NivelCompressao.Forte);

        Assert.True(resultado.Reduziu);
        Assert.Equal(antes.Length, resultado.TamanhoOriginal);
        Assert.Equal(new FileInfo(saida).Length, resultado.TamanhoFinal);
        Assert.True(resultado.TamanhoFinal < resultado.TamanhoOriginal / 2, $"{resultado.TamanhoOriginal} -> {resultado.TamanhoFinal}");
        Assert.Equal(2, OrganizadorPdf.ContarPaginas(new ArquivoPdf(saida)));
        Assert.Equal(antes, File.ReadAllBytes(entrada));
        Assert.DoesNotContain(Directory.GetFiles(_pasta), f => f.EndsWith(".tmp"));
    }

    [Fact]
    public void Comprime_pdf_protegido_com_senha_acentuada_sem_perder_paginas()
    {
        var entrada = Caminho("protegido.pdf");
        using (var documento = PdfSharp.Pdf.IO.PdfReader.Open(CriarComImagem("livre.pdf", paginas: 2), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify))
        {
            documento.SecuritySettings.UserPassword = "ação";
            documento.SecuritySettings.OwnerPassword = "dono";
            documento.SecurityHandler.SetEncryptionToV4UsingAES();
            documento.Save(entrada);
        }

        var saida = Caminho("s.pdf");
        var resultado = CompressorPdf.Comprimir(new ArquivoPdf(entrada, "ação"), saida, NivelCompressao.Forte);

        Assert.True(resultado.Reduziu);
        Assert.Equal(2, OrganizadorPdf.ContarPaginas(new ArquivoPdf(saida)));
        Assert.True(resultado.TamanhoFinal > 20_000, $"{resultado.TamanhoFinal} bytes: pequeno demais para duas páginas com imagem");
    }

    [Fact]
    public void Comprime_ate_o_tamanho_pedido_com_a_melhor_qualidade_que_couber()
    {
        var entrada = CriarComImagem("grande.pdf", paginas: 1);
        var original = new FileInfo(entrada).Length;
        var folgado = Caminho("folgado.pdf");
        var apertado = Caminho("apertado.pdf");

        var comFolga = CompressorPdf.ComprimirAte(new ArquivoPdf(entrada), folgado, original * 3 / 4);
        var comAperto = CompressorPdf.ComprimirAte(new ArquivoPdf(entrada), apertado, original / 20);

        Assert.True(comFolga.AtingiuAlvo);
        Assert.True(comFolga.TamanhoFinal <= original * 3 / 4);
        Assert.True(comAperto.Resolucao < comFolga.Resolucao, $"{comFolga.Resolucao} dpi e {comAperto.Resolucao} dpi");
        Assert.True(comAperto.TamanhoFinal < comFolga.TamanhoFinal);
    }

    [Fact]
    public void Alvo_impossivel_grava_o_menor_resultado_e_avisa()
    {
        var entrada = CriarComImagem("grande.pdf", paginas: 1);
        var saida = Caminho("s.pdf");

        var resultado = CompressorPdf.ComprimirAte(new ArquivoPdf(entrada), saida, alvoEmBytes: 100);

        Assert.True(resultado.Reduziu);
        Assert.False(resultado.AtingiuAlvo);
        Assert.True(File.Exists(saida));
    }

    [Fact]
    public void Arquivo_que_ja_cabe_no_alvo_nao_e_regravado()
    {
        var entrada = CriarComImagem("pequeno.pdf", paginas: 1);
        var saida = Caminho("s.pdf");

        var resultado = CompressorPdf.ComprimirAte(new ArquivoPdf(entrada), saida, long.MaxValue);

        Assert.False(resultado.Reduziu);
        Assert.True(resultado.AtingiuAlvo);
        Assert.False(File.Exists(saida));
    }

    [Fact]
    public void Pdf_sem_o_que_comprimir_nao_gera_arquivo_maior()
    {
        var entrada = Caminho("vazio.pdf");
        using (var documento = new PdfDocument())
        {
            documento.AddPage();
            documento.Save(entrada);
        }

        var saida = Caminho("s.pdf");
        var resultado = CompressorPdf.Comprimir(new ArquivoPdf(entrada), saida, NivelCompressao.Media);

        Assert.Equal(resultado.Reduziu, File.Exists(saida));
        Assert.True(resultado.TamanhoFinal <= resultado.TamanhoOriginal);
    }

    [Fact]
    public void Comprimir_recusa_gravar_por_cima_da_entrada_e_arquivo_que_nao_e_pdf()
    {
        var entrada = CriarComImagem("a.pdf", paginas: 1);
        var falso = Caminho("falso.pdf");
        File.WriteAllText(falso, "isto não é um PDF");

        Assert.Throws<ErroPdfException>(() => CompressorPdf.Comprimir(new ArquivoPdf(entrada), entrada, NivelCompressao.Media));
        Assert.Throws<ErroPdfException>(() => CompressorPdf.Comprimir(new ArquivoPdf(falso), Caminho("s.pdf"), NivelCompressao.Media));
        Assert.False(File.Exists(Caminho("s.pdf")));
    }

    [Fact]
    public void Repara_pdf_sem_a_tabela_final()
    {
        var inteiro = CriarComImagem("inteiro.pdf", paginas: 3);
        var bytes = File.ReadAllBytes(inteiro);
        var texto = System.Text.Encoding.Latin1.GetString(bytes);
        var quebrado = Caminho("quebrado.pdf");
        File.WriteAllBytes(quebrado, bytes[..texto.LastIndexOf("xref", StringComparison.Ordinal)]);
        Assert.Throws<ErroPdfException>(() => OrganizadorPdf.ContarPaginas(new ArquivoPdf(quebrado)));

        var saida = Caminho("reparado.pdf");
        var resultado = ReparadorPdf.Reparar(new ArquivoPdf(quebrado), saida);

        Assert.Equal(3, resultado.Paginas);
        Assert.True(resultado.HaviaProblemas);
        Assert.Equal(3, OrganizadorPdf.ContarPaginas(new ArquivoPdf(saida)));
        Assert.DoesNotContain(Directory.GetFiles(_pasta), f => f.EndsWith(".tmp"));
    }

    [Fact]
    public void Reparar_arquivo_integro_nao_relata_problemas()
    {
        var resultado = ReparadorPdf.Reparar(new ArquivoPdf(CriarComImagem("ok.pdf", paginas: 1)), Caminho("s.pdf"));

        Assert.Equal(1, resultado.Paginas);
        Assert.False(resultado.HaviaProblemas);
    }

    [Fact]
    public void Reparar_o_que_nao_e_pdf_da_erro_legivel_e_nao_grava_nada()
    {
        var falso = Caminho("falso.pdf");
        File.WriteAllText(falso, "isto não é um PDF");

        Assert.Throws<ErroPdfException>(() => ReparadorPdf.Reparar(new ArquivoPdf(falso), Caminho("s.pdf")));
        Assert.Equal(["falso.pdf"], Directory.GetFiles(_pasta).Select(Path.GetFileName));
    }

    private string Caminho(string nome) => Path.Combine(_pasta, nome);

    /// <summary>PDF com uma imagem grande e cheia de detalhe em cada página, como uma digitalização.</summary>
    private string CriarComImagem(string nome, int paginas)
    {
        var caminho = Caminho(nome);
        using var documento = new PdfDocument();
        for (var p = 0; p < paginas; p++)
        {
            var pagina = documento.AddPage();
            using var imagem = XImage.FromStream(new MemoryStream(Bitmap(1200, 1600, semente: p + 1)));
            using var desenho = XGraphics.FromPdfPage(pagina);
            desenho.DrawImage(imagem, 0, 0, pagina.Width.Point, pagina.Height.Point);
        }

        documento.Save(caminho);
        return caminho;
    }

    /// <summary>Arquivo BMP de 24 bits com um degradê e ruído, que não comprime bem sem perda.</summary>
    private static byte[] Bitmap(int largura, int altura, int semente)
    {
        var linha = (largura * 3 + 3) / 4 * 4;
        var dados = new byte[54 + linha * altura];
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

        var acaso = new Random(semente);
        for (var y = 0; y < altura; y++)
        {
            for (var x = 0; x < largura; x++)
            {
                var i = 54 + y * linha + x * 3;
                var ruido = acaso.Next(48);
                dados[i] = (byte)((x * 255 / largura + ruido) & 0xFF);
                dados[i + 1] = (byte)((y * 255 / altura + ruido) & 0xFF);
                dados[i + 2] = (byte)(((x + y) * 255 / (largura + altura) + ruido) & 0xFF);
            }
        }

        return dados;
    }
}

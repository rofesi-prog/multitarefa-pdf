using MultitarefaPdf.Core;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace MultitarefaPdf.Core.Tests;

/// <summary>Caminhos longos no reparo e senhas antigas que o QPDF não consegue usar.</summary>
public sealed class PendenciasTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public PendenciasTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(@"\\?\" + _pasta, recursive: true);

    private string Caminho(string nome) => Path.Combine(_pasta, nome);

    private string Criar(string nome, int paginas, string? senha = null, bool moderno = false)
    {
        var caminho = Caminho(nome);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        using var documento = new PdfDocument();
        for (var i = 0; i < paginas; i++)
        {
            documento.AddPage();
        }

        if (senha is not null)
        {
            if (moderno)
            {
                documento.SecurityHandler.SetEncryptionToV5();
            }

            documento.SecuritySettings.UserPassword = senha;
        }

        documento.Save(caminho);
        return caminho;
    }

    [Fact]
    public void Reparar_funciona_com_caminho_longo_na_entrada_e_na_saida()
    {
        var funda = Path.Combine(Enumerable.Repeat(new string('p', 60), 5).ToArray());
        var entrada = Criar(Path.Combine(funda, "original.pdf"), 3);
        var saida = Caminho(Path.Combine(funda, "reparado.pdf"));
        Assert.True(entrada.Length > 260);

        var resultado = ReparadorPdf.Reparar(new ArquivoPdf(entrada), saida);

        Assert.Equal(3, resultado.Paginas);
        Assert.Equal(3, OrganizadorPdf.Inspecionar(new ArquivoPdf(saida)).Paginas);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(saida)!, "*.tmp"));
    }

    [Fact]
    public void Reparar_e_converter_aceitam_senha_que_os_leitores_uniformizam()
    {
        var entrada = Criar("moderno.pdf", 2, "senhaª", moderno: true);

        Assert.Equal(2, ReparadorPdf.Reparar(new ArquivoPdf(entrada, "senhaª"), Caminho("r.pdf")).Paginas);

        // As páginas estão em branco: chegar ao aviso de "sem texto" prova que a senha abriu o arquivo.
        var erro = Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaTexto(new ArquivoPdf(entrada, "senhaª"), Caminho("t.txt")));
        Assert.Contains("não tem texto", erro.Message);
    }

    [Fact]
    public void Comprimir_explica_quando_a_senha_antiga_tem_simbolo_que_o_motor_nao_usa()
    {
        var entrada = Criar("antigo.pdf", 1, "preço€");

        var erro = Assert.Throws<ErroPdfException>(() => CompressorPdf.Comprimir(new ArquivoPdf(entrada, "preço€"), Caminho("c.pdf"), NivelCompressao.Media));

        Assert.Contains("símbolo", erro.Message);
        Assert.False(File.Exists(Caminho("c.pdf")));
    }

    private string ComTexto(string nome, int paginas, Action<PdfDocument>? proteger = null)
    {
        var caminho = Caminho(nome);
        using var documento = new PdfDocument();
        for (var i = 0; i < paginas; i++)
        {
            using var desenho = PdfSharp.Drawing.XGraphics.FromPdfPage(documento.AddPage());
            desenho.DrawString(string.Join(' ', Enumerable.Repeat($"Texto da página {i + 1}.", 40)), new PdfSharp.Drawing.XFont("Arial", 9), PdfSharp.Drawing.XBrushes.Black, 40, 80);
        }

        proteger?.Invoke(documento);
        documento.Save(caminho);
        return caminho;
    }

    private static (int Codigo, string Texto) Qpdf(params string[] argumentos)
    {
        var inicio = new System.Diagnostics.ProcessStartInfo(MotoresExternos.Qpdf) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argumento in argumentos)
        {
            inicio.ArgumentList.Add(argumento);
        }

        using var processo = System.Diagnostics.Process.Start(inicio)!;
        var erro = processo.StandardError.ReadToEndAsync();
        var saida = processo.StandardOutput.ReadToEnd();
        processo.WaitForExit();
        return (processo.ExitCode, saida + erro.Result);
    }

    [Fact]
    public void Reparar_mantem_as_restricoes_do_autor_sem_pedir_a_senha_dele()
    {
        var entrada = ComTexto("restrito.pdf", 2, documento =>
        {
            documento.SecuritySettings.OwnerPassword = "dono-9";
            documento.SecuritySettings.PermitPrint = false;
        });

        var resultado = ReparadorPdf.Reparar(new ArquivoPdf(entrada), Caminho("r.pdf"));

        Assert.Equal(2, resultado.Paginas);
        var erro = Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Inspecionar(new ArquivoPdf(Caminho("r.pdf"))));
        Assert.True(erro.SoRestricoes);
        Assert.Equal(2, OrganizadorPdf.Inspecionar(new ArquivoPdf(Caminho("r.pdf"), "dono-9")).Paginas);
    }

    [Fact]
    public void Reparar_arquivo_que_perdeu_o_final_entrega_um_pdf_sem_defeito()
    {
        var inteiro = File.ReadAllBytes(ComTexto("inteiro.pdf", 3));
        File.WriteAllBytes(Caminho("cortado.pdf"), inteiro[..^300]);

        var resultado = ReparadorPdf.Reparar(new ArquivoPdf(Caminho("cortado.pdf")), Caminho("r.pdf"));

        Assert.True(resultado.HaviaProblemas);
        Assert.Equal(3, resultado.Paginas);
        var (codigo, texto) = Qpdf("--check", Caminho("r.pdf"));
        Assert.True(codigo == 0, texto);
    }

    [Fact]
    public void Reparar_recusa_arquivo_com_senha_que_perdeu_o_final_em_vez_de_entregar_paginas_ilegiveis()
    {
        var inteiro = File.ReadAllBytes(ComTexto("secreto.pdf", 3, documento =>
        {
            documento.SecurityHandler.SetEncryptionToV5();
            documento.SecuritySettings.UserPassword = "abre-9";
        }));
        File.WriteAllBytes(Caminho("cortado.pdf"), inteiro[..^300]);

        var erro = Assert.Throws<ErroPdfException>(() => ReparadorPdf.Reparar(new ArquivoPdf(Caminho("cortado.pdf"), "abre-9"), Caminho("r.pdf")));

        Assert.Contains("perdeu o final", erro.Message);
        Assert.False(File.Exists(Caminho("r.pdf")));
    }

    [Fact]
    public void Reparar_explica_a_senha_antiga_com_simbolo_e_ainda_pede_a_senha_quando_ela_falta()
    {
        var entrada = Criar("antigo2.pdf", 1, "preço€");

        var erro = Assert.Throws<ErroPdfException>(() => ReparadorPdf.Reparar(new ArquivoPdf(entrada, "preço€"), Caminho("r.pdf")));
        Assert.IsNotType<SenhaNecessariaException>(erro);
        Assert.Contains("símbolo", erro.Message);

        Assert.Throws<SenhaNecessariaException>(() => ReparadorPdf.Reparar(new ArquivoPdf(entrada), Caminho("r.pdf")));
        Assert.Throws<SenhaNecessariaException>(() => ReparadorPdf.Reparar(new ArquivoPdf(entrada, "errada"), Caminho("r.pdf")));
    }
}

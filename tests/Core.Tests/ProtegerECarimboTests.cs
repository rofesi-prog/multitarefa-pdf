using System.Diagnostics;
using System.Globalization;
using System.Text;
using MultitarefaPdf.Core;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace MultitarefaPdf.Core.Tests;

/// <summary>
/// Testes de Proteger com senha (QPDF) e de Carimbar. Precisam da pasta ".tools\motores".
/// </summary>
public sealed class ProtegerECarimboTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public ProtegerECarimboTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    // Proteger ----------------------------------------------------------------------------

    [Fact]
    public void Protege_com_aes_256_e_so_abre_com_a_senha()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0, 0, 0]);
        var antes = File.ReadAllBytes(entrada);
        var saida = Caminho("s.pdf");

        Assert.Equal(3, ProtetorPdf.Proteger(new ArquivoPdf(entrada), new OpcoesProtecao("ação é 日本"), saida));

        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Inspecionar(new ArquivoPdf(saida)));
        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Inspecionar(new ArquivoPdf(saida, "acao e 日本")));
        Assert.Equal(new InfoPdf(3, true), OrganizadorPdf.Inspecionar(new ArquivoPdf(saida, "ação é 日本")));
        var protecao = Qpdf("--show-encryption", "--password=ação é 日本", saida);
        Assert.Contains("R = 6", protecao);
        Assert.Contains("AESv3", protecao);
        Assert.Contains("print high resolution: allowed", protecao);
        Assert.Contains("modify anything: allowed", protecao);
        Assert.Equal(antes, File.ReadAllBytes(entrada));
        Assert.Equal(["a.pdf", "s.pdf"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Restricoes_valem_e_so_a_senha_do_autor_as_libera()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0, 0]);
        var soRestricoes = Caminho("restrito.pdf");
        var comAsDuas = Caminho("duas.pdf");

        ProtetorPdf.Proteger(new ArquivoPdf(entrada), new OpcoesProtecao("", "dono", PermitirImprimir: false, PermitirCopiar: false), soRestricoes);
        ProtetorPdf.Proteger(new ArquivoPdf(entrada), new OpcoesProtecao("abre", "dono", PermitirAlterar: false), comAsDuas);

        // Abre sem senha em qualquer leitor, mas o app só mexe nele com a senha do autor.
        var semSenha = Qpdf("--show-encryption", soRestricoes);
        Assert.Contains("R = 6", semSenha);
        Assert.Contains("print high resolution: not allowed", semSenha);
        Assert.Contains("extract for any purpose: not allowed", semSenha);
        Assert.Contains("modify anything: allowed", semSenha);
        var erro = Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Inspecionar(new ArquivoPdf(soRestricoes)));
        Assert.True(erro.SoRestricoes);
        Assert.Equal(2, OrganizadorPdf.Inspecionar(new ArquivoPdf(soRestricoes, "dono")).Paginas);

        var comSenha = Qpdf("--show-encryption", "--password=abre", comAsDuas);
        Assert.Contains("Supplied password is user password", comSenha);
        Assert.Contains("modify anything: not allowed", comSenha);
        Assert.Contains("print high resolution: allowed", comSenha);
        Assert.Contains("Incorrect password", Qpdf("--show-encryption", comAsDuas));
        Assert.Contains("Supplied password is owner password", Qpdf("--show-encryption", "--password=dono", comAsDuas));
    }

    [Fact]
    public void Arquivo_ja_protegido_exige_a_senha_antiga_e_recebe_a_nova()
    {
        var livre = CriarEmBranco("livre.pdf", 300, 500, [0, 0]);
        var antigo = Caminho("antigo.pdf");
        using (var documento = PdfReader.Open(livre, PdfDocumentOpenMode.Modify))
        {
            documento.SecuritySettings.UserPassword = "ação";
            documento.SecuritySettings.OwnerPassword = "dono antigo";
            documento.Save(antigo);
        }

        var saida = Caminho("s.pdf");
        Assert.Throws<SenhaNecessariaException>(() => ProtetorPdf.Proteger(new ArquivoPdf(antigo), new OpcoesProtecao("nova"), saida));
        Assert.Throws<SenhaNecessariaException>(() => ProtetorPdf.Proteger(new ArquivoPdf(antigo, "errada"), new OpcoesProtecao("nova"), saida));
        Assert.False(File.Exists(saida));

        Assert.Equal(2, ProtetorPdf.Proteger(new ArquivoPdf(antigo, "ação"), new OpcoesProtecao("nova"), saida));

        Assert.Equal(2, OrganizadorPdf.Inspecionar(new ArquivoPdf(saida, "nova")).Paginas);
        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Inspecionar(new ArquivoPdf(saida, "ação")));
        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Inspecionar(new ArquivoPdf(saida, "dono antigo")));
    }

    [Fact]
    public void Senha_com_acento_separado_abre_com_a_letra_acentuada_e_nome_dificil_nao_atrapalha()
    {
        var pasta = Caminho(string.Join("-", Enumerable.Repeat("pasta comprida", 12)));
        Directory.CreateDirectory(pasta);
        var entrada = Path.Combine(pasta, "Relatório 😀 & cia.pdf");
        File.Copy(CriarEmBranco("a.pdf", 300, 500, [0]), entrada);
        var saida = Path.Combine(pasta, "Protegido 😀.pdf");

        ProtetorPdf.Proteger(new ArquivoPdf(entrada), new OpcoesProtecao("café @arquivo --x \"y\""), saida);

        Assert.Equal(1, OrganizadorPdf.Inspecionar(new ArquivoPdf(saida, "café @arquivo --x \"y\"")).Paginas);
    }

    [Fact]
    public void Proteger_recusa_opcoes_invalidas_sem_gravar()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        var arquivo = new ArquivoPdf(entrada);
        var saida = Caminho("s.pdf");

        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao(""), saida));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao("", "dono"), saida));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao("abre", PermitirImprimir: false), saida));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao("igual", "igual", PermitirCopiar: false), saida));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao(" espaço"), saida));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao("duas\nlinhas"), saida));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao(new string('ç', 64)), saida));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(arquivo, new OpcoesProtecao("ok"), entrada));
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(new ArquivoPdf(Caminho("nao-existe.pdf")), new OpcoesProtecao("ok"), saida));
        ProtetorPdf.Validar(new OpcoesProtecao(new string('a', 127)));
        Assert.False(File.Exists(saida));
        Assert.Equal(["a.pdf"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName));
    }

    [Fact]
    public void Proteger_cancelado_nao_deixa_nada()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        using var cancelamento = new CancellationTokenSource();
        cancelamento.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ProtetorPdf.Proteger(new ArquivoPdf(entrada), new OpcoesProtecao("ok"), Caminho("s.pdf"), cancelamento.Token));

        Assert.Equal(["a.pdf"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("--")]
    [InlineData("-x")]
    [InlineData("--print=none")]
    [InlineData("@arquivo")]
    [InlineData("a b#c\\d\"e%f")]
    public void Senha_com_cara_de_opcao_do_motor_e_so_uma_senha(string senha)
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        var saida = Caminho("s.pdf");

        ProtetorPdf.Proteger(new ArquivoPdf(entrada), new OpcoesProtecao(senha, "dono-1", PermitirCopiar: false), saida);

        var protecao = Qpdf("--show-encryption", "--password=" + senha, saida);
        Assert.Contains("Supplied password is user password", protecao);
        Assert.Contains("print high resolution: allowed", protecao);
        Assert.Contains("extract for any purpose: not allowed", protecao);
        Assert.Equal(1, OrganizadorPdf.Inspecionar(new ArquivoPdf(saida, "dono-1")).Paginas);
    }

    [Theory]
    [InlineData("senhaª", "ª")]
    [InlineData("1º andar", "º")]
    [InlineData("x²", "²")]
    [InlineData("a\u00A0b", "espaço especial")]
    [InlineData("abc\u200Bdef", "invisível")]
    [InlineData("senha\u00ADforte", "invisível")]
    [InlineData("😀2026", "emoji")]
    public void Senha_que_nao_funciona_igual_em_todos_os_leitores_e_recusada_antes_de_gravar(string senha, string trechoDaMensagem)
    {
        var erro = Assert.Throws<ErroPdfException>(() => ProtetorPdf.Validar(new OpcoesProtecao(senha)));
        Assert.Contains(trechoDaMensagem, erro.Message);
        Assert.Throws<ErroPdfException>(() => ProtetorPdf.Validar(new OpcoesProtecao("abre", senha, PermitirImprimir: false)));
        ProtetorPdf.Validar(new OpcoesProtecao("Ação-2026 é R$ 10,00 – “ok” 日本"));
    }

    [Fact]
    public void Senha_antiga_com_simbolo_especial_e_aceita_ou_explicada()
    {
        var livre = CriarEmBranco("livre.pdf", 300, 500, [0]);

        // Proteção nova (256 bits) com "ª": os leitores uniformizam a senha, e o app faz o mesmo.
        var moderno = Caminho("moderno.pdf");
        using (var documento = PdfReader.Open(livre, PdfDocumentOpenMode.Modify))
        {
            documento.SecurityHandler.SetEncryptionToV5();
            documento.SecuritySettings.UserPassword = "senhaª";
            documento.Save(moderno);
        }

        Assert.Equal(1, ProtetorPdf.Proteger(new ArquivoPdf(moderno, "senhaª"), new OpcoesProtecao("nova"), Caminho("s1.pdf")));
        Assert.Equal(1, OrganizadorPdf.Inspecionar(new ArquivoPdf(Caminho("s1.pdf"), "nova")).Paginas);

        // Proteção antiga com símbolo fora do alfabeto ocidental: o motor não consegue usar a senha.
        var antigo = Caminho("antigo.pdf");
        using (var documento = PdfReader.Open(livre, PdfDocumentOpenMode.Modify))
        {
            documento.SecuritySettings.UserPassword = "preço€";
            documento.Save(antigo);
        }

        var erro = Assert.Throws<ErroPdfException>(() => ProtetorPdf.Proteger(new ArquivoPdf(antigo, "preço€"), new OpcoesProtecao("nova"), Caminho("s2.pdf")));
        Assert.IsNotType<SenhaNecessariaException>(erro);
        Assert.Contains("está certa", erro.Message);
        Assert.False(File.Exists(Caminho("s2.pdf")));
    }

    [Fact]
    public void Reconhece_arquivo_com_assinatura_digital()
    {
        var comum = CriarEmBranco("comum.pdf", 300, 500, [0]);
        var assinado = Caminho("assinado.pdf");
        File.WriteAllBytes(assinado, [.. File.ReadAllBytes(comum), .. "\n% /Type /Sig /ByteRange [0 100 200 300]\n"u8]);

        Assert.False(AssinaturaDigital.Presente(comum));
        Assert.True(AssinaturaDigital.Presente(assinado));
    }

    // Carimbar ----------------------------------------------------------------------------

    [Fact]
    public void Carimbo_padrao_vai_so_na_primeira_pagina_em_cima_a_direita()
    {
        var entrada = CriarEmBranco("a.pdf", 400, 600, [0, 0, 0]);
        var antes = File.ReadAllBytes(entrada);
        var saida = Caminho("s.pdf");

        Assert.Equal(1, CarimboPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCarimbo("PAGO"), saida));

        var caixas = Caixas(saida);
        Assert.Equal(3, caixas.Count);
        Assert.InRange(caixas[0].X2, 400 - 36 - 3, 400 - 36 + 0.5);
        Assert.InRange(caixas[0].Y2, 600 - 36 - 3, 600 - 36 + 0.5);
        Assert.InRange(caixas[0].X2 - caixas[0].X1, 70, 130);
        Assert.Equal(new Caixa(0, 0, 0, 0), caixas[1]);
        Assert.Equal(new Caixa(0, 0, 0, 0), caixas[2]);
        Assert.Equal(antes, File.ReadAllBytes(entrada));
    }

    [Theory]
    [InlineData(PosicaoCarimbo.SuperiorEsquerda, 0, false)]
    [InlineData(PosicaoCarimbo.SuperiorCentro, 0, true)]
    [InlineData(PosicaoCarimbo.SuperiorDireita, 90, false)]
    [InlineData(PosicaoCarimbo.Centro, 0, true)]
    [InlineData(PosicaoCarimbo.InferiorEsquerda, 270, true)]
    [InlineData(PosicaoCarimbo.InferiorCentro, 180, false)]
    [InlineData(PosicaoCarimbo.InferiorDireita, 0, true)]
    public void Cada_posicao_respeita_a_margem_com_e_sem_inclinacao(PosicaoCarimbo posicao, int giro, bool inclinado)
    {
        var entrada = CriarEmBranco("a.pdf", 400, 600, [giro]);
        var saida = Caminho("s.pdf");
        var (largura, altura) = giro is 90 or 270 ? (600, 400) : (400, 600);

        CarimboPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCarimbo("RECEBIDO", "20/12/2026", Posicao: posicao, Inclinado: inclinado), saida);

        var caixa = Caixas(saida).Single();
        var nome = posicao.ToString();
        if (nome.EndsWith("Esquerda", StringComparison.Ordinal))
        {
            Assert.InRange(caixa.X1, 35.5, 39);
        }
        else if (nome.EndsWith("Direita", StringComparison.Ordinal))
        {
            Assert.InRange(caixa.X2, largura - 39, largura - 35.5);
        }
        else
        {
            Assert.InRange((caixa.X1 + caixa.X2) / 2, (largura / 2) - 2, (largura / 2) + 2);
        }

        if (nome.StartsWith("Superior", StringComparison.Ordinal))
        {
            Assert.InRange(caixa.Y2, altura - 39, altura - 35.5);
        }
        else if (nome.StartsWith("Inferior", StringComparison.Ordinal))
        {
            Assert.InRange(caixa.Y1, 35.5, 39);
        }
        else
        {
            Assert.InRange((caixa.Y1 + caixa.Y2) / 2, (altura / 2) - 2, (altura / 2) + 2);
        }

        var texto = TextoDaPagina(saida);
        Assert.Contains("RECEBIDO", texto);
        Assert.Contains("20/12/2026", texto);
    }

    [Theory]
    [InlineData(PaginasCarimbo.Primeira, "100")]
    [InlineData(PaginasCarimbo.Ultima, "001")]
    [InlineData(PaginasCarimbo.Todas, "111")]
    public void Carimba_as_paginas_pedidas(PaginasCarimbo paginas, string esperado)
    {
        var entrada = CriarEmBranco("a.pdf", 400, 600, [0, 0, 0]);
        var saida = Caminho("s.pdf");

        Assert.Equal(esperado.Count(c => c == '1'), CarimboPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCarimbo("VISTO", Paginas: paginas), saida));

        Assert.Equal(esperado, string.Concat(Caixas(saida).Select(c => c.X2 > 0 ? '1' : '0')));
    }

    [Fact]
    public void Carimbo_grande_demais_encolhe_para_caber_na_pagina()
    {
        var entrada = CriarEmBranco("a.pdf", 150, 150, [0]);
        var saida = Caminho("s.pdf");

        CarimboPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCarimbo(new string('W', 40), new string('m', 60), Posicao: PosicaoCarimbo.InferiorEsquerda, TamanhoFonte: 96), saida);

        var caixa = Caixas(saida).Single();
        Assert.InRange(caixa.X1, 35, 40);
        Assert.InRange(caixa.X2, 100, 115.5);
        Assert.InRange(caixa.Y1, 35, 40);
    }

    [Fact]
    public void Carimbo_fica_quase_opaco_tambem_em_pdf_antigo_e_respeita_a_cor()
    {
        var entrada = Caminho("antigo.pdf");
        using (var documento = new PdfDocument())
        {
            documento.Version = 13;
            var pagina = documento.AddPage();
            pagina.Width = XUnit.FromPoint(300);
            pagina.Height = XUnit.FromPoint(500);
            documento.Save(entrada);
        }

        var saida = Caminho("s.pdf");
        CarimboPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCarimbo("APROVADO", Cor: CorMarca.Preto, Inclinado: false), saida);

        // Preto a 84% sobre branco: cinza bem escuro (perto de 40 em 255), não preto puro.
        Assert.StartsWith("%PDF-1.4", File.ReadAllText(saida)[..8]);
        Assert.InRange(TomMaisEscuro(saida), 25, 60);
    }

    [Fact]
    public void Carimbo_recusa_opcoes_invalidas_sem_gravar()
    {
        var entrada = CriarEmBranco("a.pdf", 300, 500, [0]);
        var arquivo = new ArquivoPdf(entrada);
        var saida = Caminho("s.pdf");

        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo("  "), saida));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo(new string('A', 41)), saida));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo("OK", new string('a', 61)), saida));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo("PAGO ✔"), saida));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo("OK", "linha\nnova"), saida));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo("OK", TamanhoFonte: 4), saida));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo("OK", Margem: -1), saida));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Aplicar(arquivo, new OpcoesCarimbo("OK"), entrada));
        Assert.Throws<ErroPdfException>(() => CarimboPdf.Validar(new OpcoesCarimbo("")));
        Assert.False(File.Exists(saida));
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

    private string TextoDaPagina(string pdf)
    {
        var txt = Caminho("texto-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        ConversorPdf.ParaTexto(new ArquivoPdf(pdf), txt);
        var texto = File.ReadAllText(txt);
        File.Delete(txt);
        return texto;
    }

    /// <summary>O ponto mais escuro da primeira página (de 300 x 500), de 0 (preto) a 255 (branco).</summary>
    private int TomMaisEscuro(string pdf)
    {
        var saida = Caminho("t-" + Guid.NewGuid().ToString("N")[..8] + ".pgm");
        Rodar(MotoresExternos.Ghostscript, "-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER", "-sDEVICE=pgmraw", "-r72", "-sOutputFile=" + saida, pdf);
        var pontos = File.ReadAllBytes(saida)[^(300 * 500)..];
        File.Delete(saida);
        return pontos.Min();
    }

    private sealed record Caixa(double X1, double Y1, double X2, double Y2);

    /// <summary>A caixa que envolve tudo o que foi desenhado em cada página, em pontos, como o leitor mostra.</summary>
    private static List<Caixa> Caixas(string pdf) =>
        Rodar(MotoresExternos.Ghostscript, "-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER", "-sDEVICE=bbox", "-r300", pdf).Split('\n')
            .Where(l => l.StartsWith("%%HiResBoundingBox:", StringComparison.Ordinal))
            .Select(l => l["%%HiResBoundingBox:".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray())
            .Select(n => new Caixa(n[0], n[1], n[2], n[3]))
            .ToList();

    private static string Qpdf(params string[] argumentos) => Rodar(MotoresExternos.Qpdf, argumentos);

    private static string Rodar(string programa, params string[] argumentos)
    {
        var inicio = new ProcessStartInfo(programa)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argumento in argumentos)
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

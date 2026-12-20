using System.Text;
using MultitarefaPdf.Core;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace MultitarefaPdf.Core.Tests;

/// <summary>
/// Testes de PDF em imagem e PDF em texto. Precisam da pasta ".tools\motores" na raiz do
/// repositório (ela não vai para o git).
/// </summary>
public sealed class ConversorPdfTests : IDisposable
{
    private static readonly byte[] AssinaturaPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public ConversorPdfTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    [Fact]
    public void Gera_um_png_por_pagina_no_tamanho_da_resolucao_pedida()
    {
        var entrada = CriarComTexto("relatório.pdf", paginas: 3);
        var antes = File.ReadAllBytes(entrada);
        var saida = Caminho("imagens");

        var criados = ConversorPdf.ParaImagens(new ArquivoPdf(entrada), saida, FormatoImagem.Png, resolucao: 100);

        Assert.Equal(["relatório_pag_001.png", "relatório_pag_002.png", "relatório_pag_003.png"], criados.Select(Path.GetFileName));
        Assert.Equal(criados.Order(), Directory.GetFiles(saida).Order());
        Assert.Empty(Directory.GetDirectories(saida));
        foreach (var arquivo in criados)
        {
            var bytes = File.ReadAllBytes(arquivo);
            Assert.Equal(AssinaturaPng, bytes[..8]);

            // A4 (595 x 842 pontos) a 100 dpi: 826 x 1169 pontos de imagem, com folga de arredondamento.
            Assert.InRange(InteiroBigEndian(bytes, 16), 825, 828);
            Assert.InRange(InteiroBigEndian(bytes, 20), 1168, 1171);
        }

        Assert.Equal(antes, File.ReadAllBytes(entrada));
    }

    [Fact]
    public void Imagens_diferentes_para_paginas_diferentes()
    {
        var entrada = CriarComTexto("a.pdf", paginas: 2);

        var criados = ConversorPdf.ParaImagens(new ArquivoPdf(entrada), _pasta, FormatoImagem.Png, 72);

        Assert.NotEqual(File.ReadAllBytes(criados[0]), File.ReadAllBytes(criados[1]));
    }

    [Fact]
    public void Converte_so_as_paginas_pedidas_e_usa_o_numero_delas_no_nome()
    {
        var entrada = CriarComTexto("a.pdf", paginas: 4);
        var saida = Caminho("jpg");

        var criados = ConversorPdf.ParaImagens(new ArquivoPdf(entrada), saida, FormatoImagem.Jpg, 72, paginas: [4, 2, 4]);

        Assert.Equal(["a_pag_002.jpg", "a_pag_004.jpg"], criados.Select(Path.GetFileName));
        Assert.All(criados, c => Assert.Equal([0xFF, 0xD8], File.ReadAllBytes(c)[..2]));
        Assert.Equal(2, Directory.GetFiles(saida).Length);
    }

    [Fact]
    public void Nao_substitui_imagens_existentes_sem_autorizacao()
    {
        var entrada = CriarComTexto("a.pdf", paginas: 2);
        var existente = Caminho("a_pag_002.png");
        File.WriteAllText(existente, "meu arquivo");

        var erro = Assert.Throws<ArquivosExistentesException>(() =>
            ConversorPdf.ParaImagens(new ArquivoPdf(entrada), _pasta, FormatoImagem.Png, 72));

        Assert.Equal([existente], erro.Arquivos);
        Assert.Equal("meu arquivo", File.ReadAllText(existente));
        Assert.False(File.Exists(Caminho("a_pag_001.png")));

        ConversorPdf.ParaImagens(new ArquivoPdf(entrada), _pasta, FormatoImagem.Png, 72, sobrescrever: true);
        Assert.Equal(AssinaturaPng, File.ReadAllBytes(existente)[..8]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Pagina_que_nao_existe_da_erro_e_nada_e_gravado(int pagina)
    {
        var entrada = CriarComTexto("a.pdf", paginas: 4);
        var saida = Caminho("s");

        Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaImagens(new ArquivoPdf(entrada), saida, FormatoImagem.Png, 72, paginas: [1, pagina]));
        Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaImagens(new ArquivoPdf(entrada), saida, FormatoImagem.Png, 72, paginas: []));
        Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaImagens(new ArquivoPdf(entrada), saida, FormatoImagem.Png, 10));
        Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaImagens(new ArquivoPdf(entrada), saida, FormatoImagem.Png, 5000));
        Assert.False(Directory.Exists(saida) && Directory.EnumerateFileSystemEntries(saida).Any());
    }

    [Fact]
    public void Funciona_em_pasta_com_porcentagem_e_acentos_no_nome()
    {
        var pasta = Caminho("100% conferido — março");
        Directory.CreateDirectory(pasta);
        var entrada = Path.Combine(pasta, "50% do relatório.pdf");
        File.Copy(CriarComTexto("base.pdf", paginas: 2), entrada);

        var imagens = ConversorPdf.ParaImagens(new ArquivoPdf(entrada), pasta, FormatoImagem.Png, 72);
        var texto = Path.Combine(pasta, "50% do texto.txt");
        ConversorPdf.ParaTexto(new ArquivoPdf(entrada), texto);
        var comprimido = Path.Combine(pasta, "50% menor.pdf");
        var compressao = CompressorPdf.Comprimir(new ArquivoPdf(entrada), comprimido, NivelCompressao.Media);

        Assert.Equal(["50% do relatório_pag_001.png", "50% do relatório_pag_002.png"], imagens.Select(Path.GetFileName));
        Assert.All(imagens, i => Assert.True(File.Exists(i)));
        Assert.Contains("Página 2", File.ReadAllText(texto));
        Assert.Equal(compressao.Reduziu, File.Exists(comprimido));
        Assert.Empty(Directory.GetDirectories(pasta));
        Assert.DoesNotContain(Directory.GetFiles(pasta), f => f.EndsWith(".tmp"));
    }

    [Fact]
    public void Extrai_o_texto_com_acentos_e_separa_as_paginas()
    {
        var entrada = CriarComTexto("contrato.pdf", paginas: 3);
        var saida = Caminho("contrato.txt");

        var resultado = ConversorPdf.ParaTexto(new ArquivoPdf(entrada), saida);

        Assert.Equal(new ResultadoTexto(3, 3), resultado);
        var bytes = File.ReadAllBytes(saida);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var texto = File.ReadAllText(saida);
        var linhas = texto.Split("\r\n");
        Assert.Equal("===== Página 1 =====", linhas[0]);
        Assert.Contains("Declaração de prestação de serviço nº 1", texto);
        Assert.Contains("Valor: R$ 1.234,56", texto);
        Assert.Contains("===== Página 3 =====", texto);
        Assert.Contains("serviço nº 3", texto);
        Assert.True(texto.IndexOf("serviço nº 2", StringComparison.Ordinal) < texto.IndexOf("===== Página 3", StringComparison.Ordinal));
        Assert.DoesNotContain("\n", texto.Replace("\r\n", ""));
        Assert.Equal(["contrato.pdf", "contrato.txt"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Documento_de_uma_pagina_sai_sem_cabecalho_de_pagina()
    {
        var saida = Caminho("s.txt");

        ConversorPdf.ParaTexto(new ArquivoPdf(CriarComTexto("a.pdf", paginas: 1)), saida);

        var texto = File.ReadAllText(saida);
        Assert.DoesNotContain("=====", texto);
        Assert.Contains("serviço nº 1", texto);
    }

    [Fact]
    public void Pdf_sem_texto_da_erro_que_fala_em_digitalizacao_e_nao_grava_nada()
    {
        var entrada = Caminho("digitalizado.pdf");
        using (var documento = new PdfDocument())
        {
            documento.AddPage();
            documento.AddPage();
            documento.Save(entrada);
        }

        var erro = Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaTexto(new ArquivoPdf(entrada), Caminho("s.txt")));

        Assert.Contains("OCR", erro.Message);
        Assert.Equal(["digitalizado.pdf"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName));
    }

    [Fact]
    public void Pagina_em_branco_no_meio_conta_como_pagina_sem_texto()
    {
        var comTexto = CriarComTexto("texto.pdf", paginas: 1);
        var entrada = Caminho("misto.pdf");
        using (var origem = PdfReader.Open(comTexto, PdfDocumentOpenMode.Import))
        using (var documento = new PdfDocument())
        {
            documento.AddPage(origem.Pages[0]);
            documento.AddPage();
            documento.Save(entrada);
        }

        var resultado = ConversorPdf.ParaTexto(new ArquivoPdf(entrada), Caminho("s.txt"));

        Assert.Equal(new ResultadoTexto(2, 1), resultado);
    }

    [Fact]
    public void Pdf_com_senha_exige_a_senha_e_converte_com_ela()
    {
        var entrada = Caminho("protegido.pdf");
        using (var documento = PdfReader.Open(CriarComTexto("livre.pdf", paginas: 2), PdfDocumentOpenMode.Modify))
        {
            documento.SecuritySettings.UserPassword = "abrir";
            documento.SecuritySettings.OwnerPassword = "dono";
            documento.Save(entrada);
        }

        Assert.Throws<SenhaNecessariaException>(() => ConversorPdf.ParaTexto(new ArquivoPdf(entrada), Caminho("s.txt")));
        Assert.Throws<SenhaNecessariaException>(() => ConversorPdf.ParaImagens(new ArquivoPdf(entrada, "errada"), Caminho("img"), FormatoImagem.Png, 72));

        var resultado = ConversorPdf.ParaTexto(new ArquivoPdf(entrada, "abrir"), Caminho("s.txt"));
        var imagens = ConversorPdf.ParaImagens(new ArquivoPdf(entrada, "abrir"), Caminho("img"), FormatoImagem.Png, 72);

        Assert.Equal(2, resultado.PaginasComTexto);
        Assert.Contains("serviço nº 2", File.ReadAllText(Caminho("s.txt")));
        Assert.Equal(2, imagens.Count);

        // Uma página só com fundo branco comprime para bem menos que uma com texto desenhado.
        Assert.All(imagens, i => Assert.True(new FileInfo(i).Length > 2500, $"{Path.GetFileName(i)}: {new FileInfo(i).Length} bytes"));
    }

    [Theory]
    [InlineData("ação")]
    [InlineData("senha com espaço")]
    [InlineData("a\"b\\ -dx")]
    public void Senha_com_acento_ou_simbolos_funciona_em_pdf_de_128_bits(string senha)
    {
        var entrada = Caminho("protegido.pdf");
        using (var documento = PdfReader.Open(CriarComTexto("livre.pdf", paginas: 2), PdfDocumentOpenMode.Modify))
        {
            documento.SecuritySettings.UserPassword = senha;
            documento.SecuritySettings.OwnerPassword = "dono";
            documento.SecurityHandler.SetEncryptionToV4UsingAES();
            documento.Save(entrada);
        }

        var resultado = ConversorPdf.ParaTexto(new ArquivoPdf(entrada, senha), Caminho("s.txt"));
        var imagens = ConversorPdf.ParaImagens(new ArquivoPdf(entrada, senha), Caminho("img"), FormatoImagem.Png, 72);

        Assert.Equal(new ResultadoTexto(2, 2), resultado);
        Assert.Contains("serviço nº 2", File.ReadAllText(Caminho("s.txt")));
        Assert.Equal(2, imagens.Count);
    }

    [Fact]
    public void Cada_imagem_da_selecao_e_a_da_pagina_que_o_nome_diz()
    {
        var entrada = CriarComTexto("a.pdf", paginas: 6);

        var todas = ConversorPdf.ParaImagens(new ArquivoPdf(entrada), Caminho("todas"), FormatoImagem.Png, 72);
        var algumas = ConversorPdf.ParaImagens(new ArquivoPdf(entrada), Caminho("algumas"), FormatoImagem.Png, 72, paginas: [5, 1, 2, 3]);

        Assert.Equal(["a_pag_001.png", "a_pag_002.png", "a_pag_003.png", "a_pag_005.png"], algumas.Select(Path.GetFileName));
        foreach (var imagem in algumas)
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(Caminho("todas"), Path.GetFileName(imagem))), File.ReadAllBytes(imagem));
        }

        Assert.Equal(6, todas.Select(t => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(t)))).Distinct().Count());
    }

    [Fact]
    public void Falha_ao_substituir_devolve_as_imagens_que_ja_existiam()
    {
        var entrada = CriarComTexto("a.pdf", paginas: 3);
        File.WriteAllText(Caminho("a_pag_001.png"), "antiga 1");
        File.WriteAllText(Caminho("a_pag_002.png"), "antiga 2");

        using (new FileStream(Caminho("a_pag_002.png"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<ErroPdfException>(() =>
                ConversorPdf.ParaImagens(new ArquivoPdf(entrada), _pasta, FormatoImagem.Png, 72, sobrescrever: true));
        }

        Assert.Equal("antiga 1", File.ReadAllText(Caminho("a_pag_001.png")));
        Assert.Equal("antiga 2", File.ReadAllText(Caminho("a_pag_002.png")));
        Assert.Equal(["a.pdf", "a_pag_001.png", "a_pag_002.png"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Funciona_com_pasta_de_saida_longa_e_nome_com_emoji()
    {
        var pasta = Caminho(Path.Combine(new string('p', 90), new string('q', 90)));
        Directory.CreateDirectory(pasta);
        Assert.True(pasta.Length > 225, $"pasta com {pasta.Length} caracteres");
        var entrada = Caminho("recibo 😀.pdf");
        File.Copy(CriarComTexto("base.pdf", paginas: 2), entrada);

        var imagens = ConversorPdf.ParaImagens(new ArquivoPdf(entrada), pasta, FormatoImagem.Jpg, 72);
        var texto = Path.Combine(pasta, "t.txt");
        var resultado = ConversorPdf.ParaTexto(new ArquivoPdf(entrada), texto);
        var comprimido = Path.Combine(pasta, "c.pdf");
        var compressao = CompressorPdf.Comprimir(new ArquivoPdf(entrada), comprimido, NivelCompressao.Media);

        Assert.Equal(["recibo 😀_pag_001.jpg", "recibo 😀_pag_002.jpg"], imagens.Select(Path.GetFileName));
        Assert.Equal(2, resultado.PaginasComTexto);
        Assert.Equal(compressao.Reduziu, File.Exists(comprimido));
        Assert.Equal(3 + (compressao.Reduziu ? 1 : 0), Directory.GetFileSystemEntries(pasta).Length);
    }

    [Fact]
    public void Cancelar_nao_deixa_arquivos_para_tras()
    {
        var entrada = CriarComTexto("a.pdf", paginas: 3);
        using var cancelamento = new CancellationTokenSource();
        cancelamento.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            ConversorPdf.ParaImagens(new ArquivoPdf(entrada), Caminho("img"), FormatoImagem.Png, 150, cancelamento: cancelamento.Token));
        Assert.Throws<OperationCanceledException>(() => ConversorPdf.ParaTexto(new ArquivoPdf(entrada), Caminho("s.txt"), cancelamento.Token));

        Assert.Empty(Directory.EnumerateFileSystemEntries(Caminho("img")));
        Assert.False(File.Exists(Caminho("s.txt")));
        Assert.Equal(["a.pdf", "img"], Directory.GetFileSystemEntries(_pasta).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void O_que_nao_e_pdf_e_saida_igual_a_entrada_dao_erro_legivel()
    {
        var falso = Caminho("falso.pdf");
        File.WriteAllText(falso, "isto não é um PDF");
        var entrada = CriarComTexto("a.pdf", paginas: 1);

        Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaTexto(new ArquivoPdf(falso), Caminho("s.txt")));
        Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaImagens(new ArquivoPdf(falso), Caminho("img"), FormatoImagem.Jpg, 72));
        Assert.Throws<ErroPdfException>(() => ConversorPdf.ParaTexto(new ArquivoPdf(entrada), entrada));
        Assert.Equal(1, OrganizadorPdf.ContarPaginas(new ArquivoPdf(entrada)));
    }

    private string Caminho(string nome) => Path.Combine(_pasta, nome);

    private static int InteiroBigEndian(byte[] bytes, int posicao) =>
        (bytes[posicao] << 24) | (bytes[posicao + 1] << 16) | (bytes[posicao + 2] << 8) | bytes[posicao + 3];

    /// <summary>
    /// PDF A4 escrito à mão, com duas linhas de texto por página em Helvetica (fonte padrão,
    /// sem depender das fontes instaladas na máquina).
    /// </summary>
    private string CriarComTexto(string nome, int paginas)
    {
        var latim = Encoding.Latin1;
        var objetos = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, paginas).Select(p => $"{4 + p * 2} 0 R"))}] /Count {paginas} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        for (var p = 0; p < paginas; p++)
        {
            var conteudo = $"BT /F1 16 Tf 72 720 Td (Declaração de prestação de serviço nº {p + 1}) Tj 0 -30 Td (Valor: R$ 1.234,56) Tj ET";
            objetos.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + p * 2} 0 R >>");
            objetos.Add($"<< /Length {latim.GetByteCount(conteudo)} >>\nstream\n{conteudo}\nendstream");
        }

        // "º" e as letras acentuadas têm o mesmo código em Latin-1 e em WinAnsi.
        var caminho = Caminho(nome);
        using var arquivo = new MemoryStream();
        void Escrever(string texto) => arquivo.Write(latim.GetBytes(texto));

        Escrever("%PDF-1.4\n");
        var posicoes = new List<long>();
        for (var i = 0; i < objetos.Count; i++)
        {
            posicoes.Add(arquivo.Position);
            Escrever($"{i + 1} 0 obj\n{objetos[i]}\nendobj\n");
        }

        var tabela = arquivo.Position;
        Escrever($"xref\n0 {objetos.Count + 1}\n0000000000 65535 f \n");
        posicoes.ForEach(p => Escrever($"{p:D10} 00000 n \n"));
        Escrever($"trailer\n<< /Size {objetos.Count + 1} /Root 1 0 R >>\nstartxref\n{tabela}\n%%EOF\n");
        File.WriteAllBytes(caminho, arquivo.ToArray());
        return caminho;
    }
}

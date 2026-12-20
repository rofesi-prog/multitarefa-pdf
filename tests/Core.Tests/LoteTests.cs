using MultitarefaPdf.Core;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core.Tests;

public sealed class LoteTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public LoteTests()
    {
        Directory.CreateDirectory(_pasta);
        PdfSharp.PdfSharpLicense.SetAgplLicense();
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    private string Caminho(string nome) => Path.Combine(_pasta, nome);

    private string Criar(string nome, int paginas)
    {
        var caminho = Caminho(nome);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        using var documento = new PdfDocument();
        for (var i = 0; i < paginas; i++)
        {
            documento.AddPage();
        }

        documento.Save(caminho);
        return caminho;
    }

    private static FeitoNoLote Carimbar(ArquivoPdf entrada, string saida, CancellationToken cancelamento)
    {
        CarimboPdf.Aplicar(entrada, new OpcoesCarimbo("PAGO"), saida);
        return new FeitoNoLote(true);
    }

    [Fact]
    public void Aplica_a_ferramenta_a_cada_arquivo_e_grava_na_pasta()
    {
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1)), new(Criar("b.pdf", 3))];
        var andamento = new List<ProgressoDoLote>();

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "_carimbado", ".pdf", Carimbar, progresso: new Imediato(andamento.Add));

        Assert.False(resultado.Cancelado);
        Assert.Equal([Caminho(@"saida\a_carimbado.pdf"), Caminho(@"saida\b_carimbado.pdf")], resultado.Itens.Select(i => i.Saida));
        Assert.Equal(3, OrganizadorPdf.Inspecionar(new ArquivoPdf(Caminho(@"saida\b_carimbado.pdf"))).Paginas);
        Assert.Equal([(0, "a.pdf"), (1, "b.pdf"), (2, "")], andamento.Select(p => (p.Feitos, p.Nome)));
    }

    [Fact]
    public void Arquivo_com_problema_nao_interrompe_os_outros()
    {
        var quebrado = Caminho("quebrado.pdf");
        File.WriteAllText(quebrado, "isto não é um PDF");
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1)), new(quebrado), new(Caminho("sumiu.pdf")), new(Criar("b.pdf", 2))];

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "_c", ".pdf", Carimbar);

        Assert.Equal(["a.pdf", "b.pdf"], resultado.Gravados.Select(i => i.Nome));
        Assert.Equal(["quebrado.pdf", "sumiu.pdf"], resultado.NaoGravados.Select(i => i.Nome));
        Assert.All(resultado.NaoGravados, i => Assert.False(string.IsNullOrWhiteSpace(i.Problema)));
        Assert.Equal(2, Directory.GetFiles(Caminho("saida")).Length);
    }

    [Fact]
    public void Nomes_iguais_de_pastas_diferentes_nao_se_sobrepoem()
    {
        ArquivoPdf[] entradas = [new(Criar(@"x\nota.pdf", 1)), new(Criar(@"y\nota.pdf", 2)), new(Criar(@"z\NOTA.pdf", 3))];

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "", ".pdf", Carimbar);

        Assert.Equal(["nota.pdf", "nota (2).pdf", "NOTA (3).pdf"], resultado.Itens.Select(i => Path.GetFileName(i.Saida)));
        Assert.Equal(2, OrganizadorPdf.Inspecionar(new ArquivoPdf(Caminho(@"saida\nota (2).pdf"))).Paginas);
    }

    [Fact]
    public void Nao_substitui_arquivo_existente_sem_autorizacao()
    {
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1)), new(Criar("b.pdf", 1))];
        Directory.CreateDirectory(Caminho("saida"));
        File.WriteAllText(Caminho(@"saida\b_c.pdf"), "antigo");

        var erro = Assert.Throws<ArquivosExistentesException>(() => LotePdf.Executar(entradas, Caminho("saida"), "_c", ".pdf", Carimbar));

        Assert.Single(erro.Arquivos);
        Assert.False(File.Exists(Caminho(@"saida\a_c.pdf")));
        Assert.Equal("antigo", File.ReadAllText(Caminho(@"saida\b_c.pdf")));

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "_c", ".pdf", Carimbar, sobrescrever: true);
        Assert.Equal(2, resultado.Gravados.Count);
    }

    [Fact]
    public void Resultado_nunca_cai_em_cima_de_um_arquivo_do_lote()
    {
        // O resultado de "a.pdf" se chamaria "a_c.pdf", que também foi escolhido.
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1)), new(Criar("a_c.pdf", 5))];

        var resultado = LotePdf.Executar(entradas, _pasta, "_c", ".pdf", Carimbar, sobrescrever: true);

        Assert.Null(resultado.Itens[0].Saida);
        Assert.Contains("a_c.pdf", resultado.Itens[0].Problema);
        Assert.Equal(Caminho("a_c_c.pdf"), resultado.Itens[1].Saida);
        Assert.Equal(5, OrganizadorPdf.Inspecionar(new ArquivoPdf(Caminho("a_c.pdf"))).Paginas);
    }

    [Fact]
    public void Cancelar_para_no_arquivo_atual_e_marca_os_restantes()
    {
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1)), new(Criar("b.pdf", 1)), new(Criar("c.pdf", 1))];
        using var fonte = new CancellationTokenSource();

        var resultado = LotePdf.Executar(
            entradas,
            Caminho("saida"),
            "_c",
            ".pdf",
            (entrada, saida, cancelamento) =>
            {
                var feito = Carimbar(entrada, saida, cancelamento);
                fonte.Cancel();
                return feito;
            },
            cancelamento: fonte.Token);

        Assert.True(resultado.Cancelado);
        Assert.Equal(["a.pdf"], resultado.Gravados.Select(i => i.Nome));
        Assert.Equal(2, resultado.NaoGravados.Count);
        Assert.All(resultado.NaoGravados, i => Assert.Contains("cancelada", i.Problema));
    }

    [Fact]
    public void Ferramenta_que_conclui_sem_gravar_nao_conta_como_problema()
    {
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1))];

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "_c", ".pdf", (_, _, _) => new FeitoNoLote(false, "já estava pequeno"));

        var item = Assert.Single(resultado.Itens);
        Assert.Null(item.Saida);
        Assert.Null(item.Problema);
        Assert.Equal("já estava pequeno", item.Detalhe);
    }

    [Fact]
    public void Proteger_em_lote_aplica_a_mesma_senha_a_todos()
    {
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1)), new(Criar("b.pdf", 2))];
        var opcoes = new OpcoesProtecao("lote-123");

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "_protegido", ".pdf", (entrada, saida, cancelamento) =>
        {
            ProtetorPdf.Proteger(entrada, opcoes, saida, cancelamento);
            return new FeitoNoLote(true);
        });

        Assert.Equal(2, resultado.Gravados.Count);
        Assert.Throws<SenhaNecessariaException>(() => OrganizadorPdf.Inspecionar(new ArquivoPdf(resultado.Itens[1].Saida!)));
        Assert.Equal(2, OrganizadorPdf.Inspecionar(new ArquivoPdf(resultado.Itens[1].Saida!, "lote-123")).Paginas);
    }

    [Fact]
    public void Nome_longo_e_encurtado_para_o_resultado_caber_no_limite_do_windows()
    {
        ArquivoPdf[] entradas = [new(Criar(new string('n', 246) + ".pdf", 1))];

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "_carimbado", ".pdf", Carimbar);

        var item = Assert.Single(resultado.Gravados);
        Assert.True(Path.GetFileName(item.Saida!).Length <= 255);
        Assert.EndsWith("_carimbado.pdf", item.Saida);
    }

    [Fact]
    public void Arquivo_antigo_que_nao_foi_substituido_e_apontado_no_resumo()
    {
        ArquivoPdf[] entradas = [new(Criar("a.pdf", 1))];
        Directory.CreateDirectory(Caminho("saida"));
        File.WriteAllText(Caminho(@"saida\a_c.pdf"), "antigo");

        var resultado = LotePdf.Executar(entradas, Caminho("saida"), "_c", ".pdf", (_, _, _) => new FeitoNoLote(false, "nada foi gravado."), sobrescrever: true);

        Assert.Contains("é de antes", Assert.Single(resultado.Itens).Detalhe);
        Assert.Equal("antigo", File.ReadAllText(Caminho(@"saida\a_c.pdf")));
    }

    private sealed class Imediato(Action<ProgressoDoLote> acao) : IProgress<ProgressoDoLote>
    {
        public void Report(ProgressoDoLote value) => acao(value);
    }
}

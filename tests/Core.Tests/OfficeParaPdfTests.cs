using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using MultitarefaPdf.Core;

namespace MultitarefaPdf.Core.Tests;

/// <summary>
/// Testes de Office em PDF. Usam o Word, o Excel e o PowerPoint instalados: num computador sem
/// Office eles terminam sem verificar nada. Os documentos de entrada são criados pelo próprio
/// Office, para serem arquivos de verdade.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class OfficeParaPdfTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));

    public OfficeParaPdfTests() => Directory.CreateDirectory(_pasta);

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    private static bool Tem(ProgramaOffice programa) => OperatingSystem.IsWindows() && OfficeParaPdf.Instalado(programa);

    [Fact]
    public void Reconhece_os_tipos_de_arquivo_pela_extensao()
    {
        Assert.Equal(ProgramaOffice.Word, OfficeParaPdf.Programa(@"C:\a\Contrato.DOCX"));
        Assert.Equal(ProgramaOffice.Word, OfficeParaPdf.Programa("carta.rtf"));
        Assert.Equal(ProgramaOffice.Excel, OfficeParaPdf.Programa("balancete.xls"));
        Assert.Equal(ProgramaOffice.Excel, OfficeParaPdf.Programa("extrato.csv"));
        Assert.Equal(ProgramaOffice.PowerPoint, OfficeParaPdf.Programa("reuniao.pptx"));
        Assert.Null(OfficeParaPdf.Programa("nota.pdf"));
        Assert.Null(OfficeParaPdf.Programa("foto.jpg"));
        Assert.Null(OfficeParaPdf.Programa("sem extensao"));
    }

    [Fact]
    public void Word_vira_pdf_sem_comentarios_e_o_original_fica_intacto()
    {
        if (!Tem(ProgramaOffice.Word))
        {
            return;
        }

        var entrada = CriarDocumento("Relatório mensal.docx", word =>
        {
            dynamic documento = word.Documents.Add();
            documento.Content.Text = "Balancete de novembro conferido.";
            documento.Comments.Add(documento.Paragraphs[1].Range, "COMENTARIO INTERNO SIGILOSO");
            return documento;
        });
        var antes = Hash(entrada);
        var saida = Path.Combine(_pasta, "saida", "Relatório mensal.pdf");

        var resultado = NaThreadDoOffice(conversor => conversor.Converter(entrada, saida));

        Assert.Equal(ProgramaOffice.Word, resultado.Programa);
        Assert.Equal(1, resultado.Paginas);
        Assert.Contains("comentários", resultado.Observacao);
        var texto = Texto(saida);
        Assert.Contains("Balancete de novembro conferido", texto);
        Assert.DoesNotContain("SIGILOSO", texto);
        Assert.Equal(antes, Hash(entrada));

        // Nada de arquivo de bloqueio (~$...) nem temporário deixado ao lado do original ou do PDF.
        Assert.Equal([entrada], Directory.GetFiles(_pasta, "*", SearchOption.TopDirectoryOnly));
        Assert.Equal([saida], Directory.GetFiles(Path.GetDirectoryName(saida)!));
    }

    [Fact]
    public void Excel_deixa_de_fora_a_planilha_oculta()
    {
        if (!Tem(ProgramaOffice.Excel))
        {
            return;
        }

        var entrada = CriarPlanilha("contas.xlsx", excel =>
        {
            dynamic pasta = excel.Workbooks.Add();
            dynamic primeira = pasta.Worksheets[1];
            primeira.Range["A1"].Value = "Fornecedores a pagar";
            dynamic segunda = pasta.Worksheets.Add(After: primeira);
            segunda.Range["A1"].Value = "SALARIOS DA DIRETORIA";
            segunda.Visible = 0;
            return pasta;
        });

        var saida = Path.Combine(_pasta, "contas.pdf");
        var resultado = NaThreadDoOffice(conversor => conversor.Converter(entrada, saida));

        Assert.Equal(1, resultado.Paginas);
        Assert.Equal("1 planilha oculta ficou de fora do PDF.", resultado.Observacao);
        var texto = Texto(saida);
        Assert.Contains("Fornecedores a pagar", texto);
        Assert.DoesNotContain("DIRETORIA", texto);
    }

    [Fact]
    public void Excel_na_largura_da_pagina_poe_todas_as_colunas_numa_pagina()
    {
        if (!Tem(ProgramaOffice.Excel))
        {
            return;
        }

        var entrada = CriarPlanilha("larga.xlsx", excel =>
        {
            dynamic pasta = excel.Workbooks.Add();
            dynamic planilha = pasta.Worksheets[1];
            for (var coluna = 1; coluna <= 40; coluna++)
            {
                planilha.Cells[1, coluna].Value = $"Coluna {coluna}";
            }

            return pasta;
        });
        var antes = Hash(entrada);

        var normal = NaThreadDoOffice(conversor => conversor.Converter(entrada, Path.Combine(_pasta, "normal.pdf")));
        var ajustada = NaThreadDoOffice(
            conversor => conversor.Converter(entrada, Path.Combine(_pasta, "ajustada.pdf")),
            new OpcoesOfficeParaPdf(PlanilhaNaLarguraDaPagina: true));

        Assert.True(normal.Paginas > 1, $"Sem ajuste, 40 colunas deveriam passar de uma página; foram {normal.Paginas}.");
        Assert.Equal(1, ajustada.Paginas);
        Assert.Equal(antes, Hash(entrada));
    }

    [Fact]
    public void Csv_brasileiro_separa_as_colunas_pelo_ponto_e_virgula()
    {
        if (!Tem(ProgramaOffice.Excel))
        {
            return;
        }

        var entrada = Path.Combine(_pasta, "extrato.csv");
        File.WriteAllText(entrada, "Historico;Valor\nTarifa;12,50\n", System.Text.Encoding.UTF8);

        var saida = Path.Combine(_pasta, "extrato.pdf");
        NaThreadDoOffice(conversor => conversor.Converter(entrada, saida));

        var texto = Texto(saida);
        Assert.Contains("Tarifa", texto);
        Assert.DoesNotContain("Tarifa;", texto);
    }

    [Fact]
    public void PowerPoint_deixa_de_fora_o_slide_oculto()
    {
        if (!Tem(ProgramaOffice.PowerPoint) || Process.GetProcessesByName("POWERPNT").Length > 0)
        {
            // Com o PowerPoint do usuário aberto, o teste usaria a mesma instância dele.
            return;
        }

        var entrada = CriarApresentacao("reuniao.pptx", powerPoint =>
        {
            dynamic apresentacao = powerPoint.Presentations.Add(WithWindow: 0);
            for (var i = 1; i <= 3; i++)
            {
                dynamic slide = apresentacao.Slides.Add(i, 1);
                slide.Shapes[1].TextFrame.TextRange.Text = i == 2 ? "SLIDE ESCONDIDO" : $"Slide visivel {i}";
            }

            apresentacao.Slides[2].SlideShowTransition.Hidden = -1;
            return apresentacao;
        });

        var saida = Path.Combine(_pasta, "reuniao.pdf");
        var resultado = NaThreadDoOffice(conversor => conversor.Converter(entrada, saida));

        Assert.Equal(2, resultado.Paginas);
        Assert.Equal("1 slide oculto ficou de fora do PDF.", resultado.Observacao);
        Assert.DoesNotContain("ESCONDIDO", Texto(saida));
    }

    [Fact]
    public void Documento_com_senha_e_recusado_sem_abrir_janela()
    {
        if (!Tem(ProgramaOffice.Word))
        {
            return;
        }

        var entrada = CriarDocumento("protegido.docx", word =>
        {
            dynamic documento = word.Documents.Add();
            documento.Content.Text = "Conteudo protegido";
            return documento;
        }, senha: "segredo123");

        Assert.True(ConversorOffice.ProtegidoPorSenha(entrada));
        var erro = Assert.Throws<ErroPdfException>(() =>
            NaThreadDoOffice(conversor => conversor.Converter(entrada, Path.Combine(_pasta, "protegido.pdf"))));
        Assert.Contains("protegido por senha", erro.Message);
        Assert.False(File.Exists(Path.Combine(_pasta, "protegido.pdf")));
    }

    [Fact]
    public void Planilha_e_apresentacao_com_senha_sao_recusadas_e_doc_antigo_renomeado_nao()
    {
        if (!Tem(ProgramaOffice.Excel) || !Tem(ProgramaOffice.PowerPoint) || !Tem(ProgramaOffice.Word) || Process.GetProcessesByName("POWERPNT").Length > 0)
        {
            return;
        }

        var planilha = CriarPlanilha("senha.xlsx", excel =>
        {
            dynamic p = excel.Workbooks.Add();
            p.Worksheets[1].Range["A1"].Value = "x";
            p.Password = "abre-123";
            return p;
        });
        var apresentacao = CriarApresentacao("senha.pptx", powerPoint =>
        {
            dynamic a = powerPoint.Presentations.Add(WithWindow: 0);
            a.Slides.Add(1, 1);
            a.Password = "abre-123";
            return a;
        });
        var antigo = Path.Combine(_pasta, "antigo.docx");
        CriarNoOffice("Word.Application", "WINWORD", app =>
        {
            app.Visible = false;
            dynamic d = app.Documents.Add();
            d.Content.Text = "Formato 97";
            d.SaveAs2(FileName: Path.ChangeExtension(antigo, ".doc"), FileFormat: 0, AddToRecentFiles: false);
            d.Close(SaveChanges: 0);
            app.Quit(SaveChanges: 0);
        });
        File.Move(Path.ChangeExtension(antigo, ".doc"), antigo);

        Assert.True(ConversorOffice.ProtegidoPorSenha(planilha));
        Assert.True(ConversorOffice.ProtegidoPorSenha(apresentacao));
        Assert.False(ConversorOffice.ProtegidoPorSenha(antigo));
        foreach (var entrada in new[] { planilha, apresentacao })
        {
            var erro = Assert.Throws<ErroPdfException>(() =>
                NaThreadDoOffice(conversor => conversor.Converter(entrada, Path.ChangeExtension(entrada, ".pdf"))));
            Assert.Contains("protegido por senha", erro.Message);
        }
    }

    [Fact]
    public void PowerPoint_do_usuario_com_o_mesmo_arquivo_aberto_continua_com_ele()
    {
        if (!Tem(ProgramaOffice.PowerPoint) || Process.GetProcessesByName("POWERPNT").Length > 0)
        {
            return;
        }

        var entrada = CriarApresentacao("aberta.pptx", powerPoint =>
        {
            dynamic a = powerPoint.Presentations.Add(WithWindow: 0);
            a.Slides.Add(1, 1).Shapes[1].TextFrame.TextRange.Text = "Apresentação do usuário";
            return a;
        });

        // O "usuário" está com a apresentação aberta, com uma alteração ainda não salva.
        var (abertasDepois, alteracaoMantida, pdfGravado) = OfficeParaPdf.EmThreadSta(() =>
        {
            var antes = Process.GetProcessesByName("POWERPNT").Select(p => p.Id).ToHashSet();
            dynamic powerPoint = Activator.CreateInstance(Type.GetTypeFromProgID("PowerPoint.Application")!)!;
            try
            {
                dynamic apresentacao = powerPoint.Presentations.Open(entrada, ReadOnly: 0, Untitled: 0, WithWindow: 0);
                apresentacao.Slides[1].Shapes[1].TextFrame.TextRange.Text = "Alterada e não salva";

                using (var conversor = new ConversorOffice())
                {
                    conversor.Converter(entrada, Path.Combine(_pasta, "aberta.pdf"));
                }

                int abertas = powerPoint.Presentations.Count;
                string texto = apresentacao.Slides[1].Shapes[1].TextFrame.TextRange.Text;
                apresentacao.Saved = -1;
                apresentacao.Close();
                return (abertas, texto == "Alterada e não salva", File.Exists(Path.Combine(_pasta, "aberta.pdf")));
            }
            finally
            {
                powerPoint.Quit();
                Marshal.FinalReleaseComObject(powerPoint);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                foreach (var novo in Process.GetProcessesByName("POWERPNT").Where(p => !antes.Contains(p.Id)))
                {
                    if (!novo.WaitForExit(10_000))
                    {
                        novo.Kill();
                    }
                }
            }
        }).GetAwaiter().GetResult();

        Assert.Equal(1, abertasDepois);
        Assert.True(alteracaoMantida);
        Assert.True(pdfGravado);
    }

    [Fact]
    public void Arquivo_que_nao_e_do_Office_da_erro_e_o_conversor_segue_funcionando()
    {
        if (!Tem(ProgramaOffice.Word))
        {
            return;
        }

        var falso = Path.Combine(_pasta, "falso.docx");
        File.WriteAllBytes(falso, [0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
        var bom = CriarDocumento("bom.docx", word =>
        {
            dynamic documento = word.Documents.Add();
            documento.Content.Text = "Depois do arquivo ruim";
            return documento;
        });

        var (erro, paginas) = NaThreadDoOffice(conversor =>
        {
            var erro = Assert.Throws<ErroPdfException>(() => conversor.Converter(falso, Path.Combine(_pasta, "falso.pdf")));
            return (erro, conversor.Converter(bom, Path.Combine(_pasta, "bom.pdf")).Paginas);
        });

        Assert.Contains("falso.docx", erro.Message);
        Assert.False(File.Exists(Path.Combine(_pasta, "falso.pdf")));
        Assert.Equal(1, paginas);
    }

    [Fact]
    public void Ao_terminar_nenhum_programa_do_Office_fica_aberto()
    {
        if (!Tem(ProgramaOffice.Word) || !Tem(ProgramaOffice.Excel))
        {
            return;
        }

        var documento = CriarDocumento("a.docx", word =>
        {
            dynamic d = word.Documents.Add();
            d.Content.Text = "A";
            return d;
        });
        var planilha = CriarPlanilha("b.xlsx", excel =>
        {
            dynamic p = excel.Workbooks.Add();
            p.Worksheets[1].Range["A1"].Value = "B";
            return p;
        });

        var processos = OfficeParaPdf.EmThreadSta(() =>
        {
            IReadOnlyList<int> abertos;
            using (var conversor = new ConversorOffice())
            {
                conversor.Converter(documento, Path.Combine(_pasta, "a.pdf"));
                conversor.Converter(planilha, Path.Combine(_pasta, "b.pdf"));
                conversor.Converter(documento, Path.Combine(_pasta, "a2.pdf"));
                abertos = conversor.ProcessosProprios;
            }

            return abertos;
        }).GetAwaiter().GetResult();

        Assert.Equal(2, processos.Count);
        foreach (var pid in processos)
        {
            Assert.False(Existe(pid), $"O processo {pid} do Office continuou aberto.");
        }
    }

    [Fact]
    public void Office_que_passa_do_tempo_e_encerrado_e_o_proximo_arquivo_abre_outro()
    {
        if (!Tem(ProgramaOffice.Word))
        {
            return;
        }

        var entrada = CriarDocumento("lento.docx", word =>
        {
            dynamic d = word.Documents.Add();
            d.Content.Text = "Texto";
            return d;
        });

        var (erro, primeiro) = OfficeParaPdf.EmThreadSta(() =>
        {
            using var conversor = new ConversorOffice(new OpcoesOfficeParaPdf(LimitePorArquivo: TimeSpan.FromMilliseconds(1)));
            var erro = Assert.Throws<ErroPdfException>(() => conversor.Converter(entrada, Path.Combine(_pasta, "lento.pdf")));
            var primeiro = conversor.ProcessosProprios.ToList();
            return (erro, primeiro);
        }).GetAwaiter().GetResult();

        Assert.Contains("foi encerrado", erro.Message);
        Assert.Empty(primeiro);
        Assert.False(File.Exists(Path.Combine(_pasta, "lento.pdf")));

        // Com tempo normal, o mesmo arquivo converte.
        Assert.Equal(1, NaThreadDoOffice(c => c.Converter(entrada, Path.Combine(_pasta, "lento.pdf"))).Paginas);
    }

    [Fact]
    public void Cancelado_antes_de_comecar_nao_grava_nada()
    {
        if (!Tem(ProgramaOffice.Word))
        {
            return;
        }

        var entrada = Path.Combine(_pasta, "qualquer.docx");
        File.WriteAllText(entrada, "x");
        using var fonte = new CancellationTokenSource();
        fonte.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            NaThreadDoOffice(conversor => conversor.Converter(entrada, Path.Combine(_pasta, "x.pdf"), fonte.Token)));
        Assert.False(File.Exists(Path.Combine(_pasta, "x.pdf")));
    }

    [Fact]
    public void Lote_converte_varios_e_um_ruim_nao_interrompe_os_outros()
    {
        if (!Tem(ProgramaOffice.Word) || !Tem(ProgramaOffice.Excel))
        {
            return;
        }

        var documento = CriarDocumento("Carta.docx", word =>
        {
            dynamic d = word.Documents.Add();
            d.Content.Text = "Carta";
            return d;
        });
        var planilha = CriarPlanilha("Carta.xlsx", excel =>
        {
            dynamic p = excel.Workbooks.Add();
            p.Worksheets[1].Range["A1"].Value = "Planilha";
            return p;
        });
        var ruim = Path.Combine(_pasta, "ruim.xlsx");
        File.WriteAllText(ruim, "isto não é planilha");
        var saida = Path.Combine(_pasta, "pdfs");
        Directory.CreateDirectory(saida);

        var resultado = OfficeParaPdf.EmThreadSta(() =>
        {
            using var conversor = new ConversorOffice();
            return LotePdf.Executar(
                [new ArquivoPdf(documento), new ArquivoPdf(ruim), new ArquivoPdf(planilha)],
                saida,
                "",
                ".pdf",
                (entrada, destino, cancelamento) => new FeitoNoLote(true, conversor.Converter(entrada.Caminho, destino, cancelamento).Observacao));
        }).GetAwaiter().GetResult();

        Assert.Equal(["Carta (2).pdf", "Carta.pdf"], Directory.GetFiles(saida).Select(Path.GetFileName).Order());
        Assert.Single(resultado.NaoGravados);
        Assert.Equal("ruim.xlsx", resultado.NaoGravados[0].Nome);
    }

    [Fact]
    public void Caminho_longo_e_convertido_por_uma_copia()
    {
        if (!Tem(ProgramaOffice.Word))
        {
            return;
        }

        var curto = CriarDocumento("longo.docx", word =>
        {
            dynamic d = word.Documents.Add();
            d.Content.Text = "Caminho comprido";
            return d;
        });
        var pastaLonga = Path.Combine(_pasta, new string('p', 90), new string('q', 90));
        Directory.CreateDirectory(pastaLonga);
        var entrada = Path.Combine(pastaLonga, "documento com nome comprido.docx");
        File.Move(curto, entrada);
        Assert.True(entrada.Length > 200);

        var saida = Path.Combine(pastaLonga, "documento com nome comprido.pdf");
        var resultado = NaThreadDoOffice(conversor => conversor.Converter(entrada, saida));

        Assert.Equal(1, resultado.Paginas);
        Assert.Contains("Caminho comprido", Texto(saida));
    }

    // Apoio ----------------------------------------------------------------------------

    private static T NaThreadDoOffice<T>(Func<ConversorOffice, T> acao, OpcoesOfficeParaPdf? opcoes = null)
    {
        try
        {
            return OfficeParaPdf.EmThreadSta(() =>
            {
                using var conversor = new ConversorOffice(opcoes);
                return acao(conversor);
            }).GetAwaiter().GetResult();
        }
        catch (AggregateException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    private string Texto(string pdf)
    {
        var pasta = Path.Combine(_pasta, "textos");
        Directory.CreateDirectory(pasta);
        var txt = Path.Combine(pasta, Guid.NewGuid().ToString("N") + ".txt");
        ConversorPdf.ParaTexto(new ArquivoPdf(pdf), txt);
        return File.ReadAllText(txt);
    }

    private static string Hash(string caminho) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(caminho)));

    private static bool Existe(int pid)
    {
        try
        {
            using var processo = Process.GetProcessById(pid);
            return !processo.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private string CriarDocumento(string nome, Func<dynamic, dynamic> montar, string? senha = null)
    {
        var caminho = Path.Combine(_pasta, nome);
        CriarNoOffice("Word.Application", "WINWORD", app =>
        {
            app.Visible = false;
            app.DisplayAlerts = 0;
            dynamic documento = montar(app);
            if (senha is null)
            {
                documento.SaveAs2(FileName: caminho, FileFormat: 16, AddToRecentFiles: false);
            }
            else
            {
                documento.SaveAs2(FileName: caminho, FileFormat: 16, AddToRecentFiles: false, Password: senha);
            }

            documento.Close(SaveChanges: 0);
            app.Quit(SaveChanges: 0);
        });
        return caminho;
    }

    private string CriarPlanilha(string nome, Func<dynamic, dynamic> montar)
    {
        var caminho = Path.Combine(_pasta, nome);
        CriarNoOffice("Excel.Application", "EXCEL", app =>
        {
            app.Visible = false;
            app.DisplayAlerts = false;
            dynamic pasta = montar(app);
            pasta.SaveAs(Filename: caminho, FileFormat: 51, AddToMru: false);
            pasta.Close(SaveChanges: false);
            app.Quit();
        });
        return caminho;
    }

    private string CriarApresentacao(string nome, Func<dynamic, dynamic> montar)
    {
        var caminho = Path.Combine(_pasta, nome);
        CriarNoOffice("PowerPoint.Application", "POWERPNT", app =>
        {
            dynamic apresentacao = montar(app);
            apresentacao.SaveAs(caminho, 24);
            apresentacao.Close();
            app.Quit();
        });
        return caminho;
    }

    /// <summary>Abre o programa, monta o arquivo e garante que o processo aberto para isso termine.</summary>
    private static void CriarNoOffice(string progId, string processo, Action<dynamic> acao)
    {
        var antes = Process.GetProcessesByName(processo).Select(p => p.Id).ToHashSet();
        try
        {
            OfficeParaPdf.EmThreadSta(() =>
            {
                dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID(progId)!)!;
                try
                {
                    acao(app);
                }
                finally
                {
                    Marshal.FinalReleaseComObject(app);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                return 0;
            }).GetAwaiter().GetResult();
        }
        finally
        {
            // Só os processos abertos aqui; um Office do usuário não é tocado.
            foreach (var novo in Process.GetProcessesByName(processo).Where(p => !antes.Contains(p.Id)))
            {
                if (!novo.WaitForExit(10_000))
                {
                    novo.Kill();
                }
            }
        }
    }
}

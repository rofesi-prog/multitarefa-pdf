using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MultitarefaPdf.Core;

/// <summary>Programa do Office que converte cada tipo de arquivo.</summary>
public enum ProgramaOffice
{
    Word,
    Excel,
    PowerPoint,
}

/// <param name="PlanilhaNaLarguraDaPagina">
/// Excel: cada planilha é reduzida para caber na largura de uma página, em vez de as colunas
/// que sobram irem para páginas seguintes. Só vale para o PDF; a planilha não é alterada.
/// </param>
/// <param name="LimitePorArquivo">Tempo máximo do Office em cada arquivo; passado isso, ele é encerrado. Padrão: 5 minutos.</param>
public sealed record OpcoesOfficeParaPdf(bool PlanilhaNaLarguraDaPagina = false, TimeSpan? LimitePorArquivo = null);

/// <param name="Observacao">O que ficou de fora do PDF e o usuário deve saber; vazia quando não há nada a dizer.</param>
public sealed record ResultadoOffice(ProgramaOffice Programa, int Paginas, string Observacao);

/// <summary>
/// Office em PDF: o próprio Word, Excel ou PowerPoint instalado no computador abre o arquivo
/// (só para leitura, com macros desligadas) e exporta o PDF. O original não é alterado.
/// </summary>
public static class OfficeParaPdf
{
    private static readonly string[] ExtensoesWord = [".doc", ".docx", ".docm", ".dot", ".dotx", ".dotm", ".rtf", ".odt"];
    private static readonly string[] ExtensoesExcel = [".xls", ".xlsx", ".xlsm", ".xlsb", ".xlt", ".xltx", ".xltm", ".ods", ".csv"];
    private static readonly string[] ExtensoesPowerPoint = [".ppt", ".pptx", ".pptm", ".pps", ".ppsx", ".ppsm", ".pot", ".potx", ".potm", ".odp"];

    public static IReadOnlyList<string> Extensoes { get; } = [.. ExtensoesWord, .. ExtensoesExcel, .. ExtensoesPowerPoint];

    public static ProgramaOffice? Programa(string caminho)
    {
        var extensao = Path.GetExtension(caminho).ToLowerInvariant();
        return ExtensoesWord.Contains(extensao) ? ProgramaOffice.Word
            : ExtensoesExcel.Contains(extensao) ? ProgramaOffice.Excel
            : ExtensoesPowerPoint.Contains(extensao) ? ProgramaOffice.PowerPoint
            : null;
    }

    public static bool Aceita(string caminho) => Programa(caminho) is not null;

    public static string Nome(ProgramaOffice programa) => programa.ToString();

    /// <summary>O programa está registrado no Windows (instalado). Não garante que ele esteja ativado.</summary>
    public static bool Instalado(ProgramaOffice programa) =>
        OperatingSystem.IsWindows() && Type.GetTypeFromProgID(IdentificadorCom(programa)) is not null;

    internal static string IdentificadorCom(ProgramaOffice programa) => programa switch
    {
        ProgramaOffice.Word => "Word.Application",
        ProgramaOffice.Excel => "Excel.Application",
        _ => "PowerPoint.Application",
    };

    /// <summary>
    /// Roda <paramref name="trabalho"/> numa thread própria do tipo que o Office espera (STA), com
    /// um filtro que repete as chamadas recusadas enquanto o Office está ocupado. Todo uso de
    /// <see cref="ConversorOffice"/> precisa acontecer dentro dela.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static Task<T> EmThreadSta<T>(Func<T> trabalho)
    {
        var tarefa = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var filtro = FiltroDeMensagens.Registrar();
            try
            {
                tarefa.SetResult(trabalho());
            }
            catch (Exception ex)
            {
                tarefa.SetException(ex);
            }
            finally
            {
                FiltroDeMensagens.Remover(filtro);
            }
        })
        {
            IsBackground = true,
            Name = "Office em PDF",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tarefa.Task;
    }

    /// <summary>
    /// Filtro de mensagens COM: quando o Office responde "ocupado, tente depois" (por exemplo, com
    /// um diálogo aberto pelo usuário em outra janela dele), a chamada é repetida por até um minuto
    /// em vez de falhar na hora.
    /// </summary>
    [ComVisible(true)]
    private sealed class FiltroDeMensagens : IFiltroDeMensagensOle
    {
        private const int Atendida = 0;
        private const int TenteDepois = 2;
        private const int EsperarPadrao = 2;

        public static bool Registrar()
        {
            try
            {
                return CoRegisterMessageFilter(new FiltroDeMensagens(), out _) == 0;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
            {
                return false;
            }
        }

        public static void Remover(bool registrado)
        {
            if (registrado)
            {
                CoRegisterMessageFilter(null, out _);
            }
        }

        public int HandleInComingCall(int tipo, IntPtr tarefa, int tempo, IntPtr info) => Atendida;

        public int RetryRejectedCall(IntPtr tarefa, int tempo, int recusa) => recusa == TenteDepois && tempo < 60_000 ? 250 : -1;

        public int MessagePending(IntPtr tarefa, int tempo, int tipo) => EsperarPadrao;

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IFiltroDeMensagensOle? novo, out IFiltroDeMensagensOle? antigo);
    }

    [ComImport]
    [Guid("00000016-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFiltroDeMensagensOle
    {
        [PreserveSig]
        int HandleInComingCall(int tipo, IntPtr tarefa, int tempo, IntPtr info);

        [PreserveSig]
        int RetryRejectedCall(IntPtr tarefa, int tempo, int recusa);

        [PreserveSig]
        int MessagePending(IntPtr tarefa, int tempo, int tipo);
    }
}

/// <summary>
/// Converte arquivos do Office em PDF. Cada programa é aberto uma vez e reaproveitado nos arquivos
/// seguintes; <see cref="Dispose"/> fecha todos e encerra o que não fechar sozinho. Precisa ser
/// criado e usado dentro de <see cref="OfficeParaPdf.EmThreadSta"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ConversorOffice : IDisposable
{
    /// <summary>
    /// Senha que nenhum arquivo tem: faz o Office recusar um arquivo protegido em vez de abrir uma
    /// janela pedindo a senha. No máximo 15 caracteres: com mais, o Excel recusa abrir qualquer arquivo.
    /// </summary>
    private const string SenhaFalsa = "mtpdf#9f2c41";

    private static readonly TimeSpan LimitePadrao = TimeSpan.FromMinutes(5);

    private readonly OpcoesOfficeParaPdf _opcoes;
    private readonly Dictionary<ProgramaOffice, Instancia> _abertos = [];
    private bool _descartado;

    public ConversorOffice(OpcoesOfficeParaPdf? opcoes = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new ErroPdfException("Office em PDF só funciona no Windows.");
        }

        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            throw new InvalidOperationException("Use o conversor dentro de OfficeParaPdf.EmThreadSta.");
        }

        _opcoes = opcoes ?? new OpcoesOfficeParaPdf();
    }

    /// <summary>Processos do Office abertos por este conversor (para os testes conferirem que eles fecham).</summary>
    internal IReadOnlyList<int> ProcessosProprios => [.. _abertos.Values.Where(i => i.Propria && i.Pid is not null).Select(i => i.Pid!.Value)];

    /// <exception cref="ErroPdfException">O arquivo não pôde ser convertido; a mensagem diz por quê.</exception>
    /// <exception cref="OperationCanceledException">O cancelamento foi pedido; o Office foi encerrado.</exception>
    public ResultadoOffice Converter(string entrada, string saida, CancellationToken cancelamento = default)
    {
        ObjectDisposedException.ThrowIf(_descartado, this);
        cancelamento.ThrowIfCancellationRequested();
        var nomeArquivo = Path.GetFileName(entrada);
        var programa = OfficeParaPdf.Programa(entrada)
            ?? throw new ErroPdfException($"\"{nomeArquivo}\" não é um arquivo do Word, do Excel ou do PowerPoint.");
        var nomePrograma = OfficeParaPdf.Nome(programa);

        string caminho;
        try
        {
            caminho = Path.GetFullPath(entrada);
            if (!File.Exists(caminho))
            {
                throw new ErroPdfException($"Não encontrei o arquivo \"{entrada}\".");
            }
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível abrir \"{nomeArquivo}\": {ex.Message}", ex);
        }

        var destino = ArquivoSeguro.PrepararDestino(saida, [caminho]);
        if (ProtegidoPorSenha(caminho))
        {
            throw new ErroPdfException(MensagemDeSenha(programa, nomeArquivo));
        }

        using var area = AreaDeTrabalho.Criar();
        var origem = PrepararEntrada(caminho, area, copiar: programa == ProgramaOffice.PowerPoint);
        var pdf = area.Novo("saida.pdf");
        var instancia = Obter(programa);
        var limite = _opcoes.LimitePorArquivo ?? LimitePadrao;

        string observacao;
        using (var vigia = new Vigia(instancia, limite, cancelamento))
        {
            try
            {
                observacao = programa switch
                {
                    ProgramaOffice.Word => ConverterNoWord(instancia.Aplicativo, origem, pdf),
                    ProgramaOffice.Excel => ConverterNoExcel(instancia.Aplicativo, origem, pdf),
                    _ => ConverterNoPowerPoint(instancia.Aplicativo, origem, pdf),
                };
            }
            catch (Exception ex) when (ex is not (ErroPdfException or OutOfMemoryException))
            {
                if (vigia.Encerrou || !instancia.Viva())
                {
                    // O processo morreu: o próximo arquivo abre o programa de novo.
                    Descartar(programa, instancia, fechar: false);
                    cancelamento.ThrowIfCancellationRequested();
                    throw new ErroPdfException(vigia.Encerrou
                        ? $"O {nomePrograma} demorou mais de {Minutos(limite)} com \"{nomeArquivo}\" e foi encerrado. O arquivo pode estar pedindo uma resposta que o app não consegue dar; abra-o no {nomePrograma} para conferir."
                        : $"O {nomePrograma} fechou inesperadamente ao converter \"{nomeArquivo}\".", ex);
                }

                throw Traduzir(ex, programa, nomeArquivo, caminho);
            }
        }

        cancelamento.ThrowIfCancellationRequested();
        if (!File.Exists(pdf) || new FileInfo(pdf).Length == 0)
        {
            throw new ErroPdfException($"O {nomePrograma} terminou sem gravar o PDF de \"{nomeArquivo}\".");
        }

        int paginas;
        try
        {
            paginas = OrganizadorPdf.ContarPaginas(new ArquivoPdf(pdf));
        }
        catch (ErroPdfException ex)
        {
            throw new ErroPdfException($"O PDF gravado pelo {nomePrograma} para \"{nomeArquivo}\" não pôde ser lido.", ex);
        }

        ArquivoSeguro.Trazer(pdf, destino);
        return new ResultadoOffice(programa, paginas, observacao);
    }

    public void Dispose()
    {
        if (_descartado)
        {
            return;
        }

        _descartado = true;
        foreach (var (programa, instancia) in _abertos.ToList())
        {
            Descartar(programa, instancia, fechar: true);
        }
    }

    // Cada programa ------------------------------------------------------------------

    private static string ConverterNoWord(dynamic word, string origem, string pdf)
    {
        dynamic? documentos = null;
        dynamic? documento = null;
        try
        {
            documentos = word.Documents;
            documento = documentos.Open(
                FileName: origem,
                ConfirmConversions: false,
                ReadOnly: true,
                AddToRecentFiles: false,
                PasswordDocument: SenhaFalsa,
                PasswordTemplate: SenhaFalsa,
                Revert: false,
                WritePasswordDocument: SenhaFalsa,
                WritePasswordTemplate: SenhaFalsa,
                Format: 0,
                Visible: false,
                OpenAndRepair: false,
                NoEncodingDialog: true);

            // Comentários e alterações controladas não vão para o PDF (Item 0: o conteúdo, sem marcações).
            int comentarios = documento.Comments.Count;
            int alteracoes = documento.Revisions.Count;
            documento.ExportAsFixedFormat(
                OutputFileName: pdf,
                ExportFormat: 17,
                OpenAfterExport: false,
                OptimizeFor: 0,
                Range: 0,
                Item: 0,
                IncludeDocProps: true,
                KeepIRM: true,
                CreateBookmarks: 1,
                DocStructureTags: true,
                BitmapMissingFonts: true,
                UseISO19005_1: false);

            return (comentarios > 0, alteracoes > 0) switch
            {
                (true, true) => "tem comentários e alterações controladas, que não aparecem no PDF: ele mostra o texto como ficaria com as alterações aceitas.",
                (true, false) => "tem comentários, que não aparecem no PDF.",
                (false, true) => "tem alterações controladas, que não aparecem como marcas no PDF: ele mostra o texto como ficaria com elas aceitas.",
                _ => "",
            };
        }
        finally
        {
            if (documento is not null)
            {
                Tentar(() => documento.Close(SaveChanges: 0));
            }

            Soltar(documento);
            Soltar(documentos);
        }
    }

    private string ConverterNoExcel(dynamic excel, string origem, string pdf)
    {
        dynamic? pastas = null;
        dynamic? pasta = null;
        try
        {
            pastas = excel.Workbooks;

            // Local: um CSV brasileiro usa ponto e vírgula e vírgula decimal, como no Excel aberto pelo usuário.
            pasta = pastas.Open(
                Filename: origem,
                UpdateLinks: 0,
                ReadOnly: true,
                Password: SenhaFalsa,
                WriteResPassword: SenhaFalsa,
                IgnoreReadOnlyRecommended: true,
                Notify: false,
                AddToMru: false,
                Local: true);

            dynamic planilhas = pasta.Sheets;
            int total = planilhas.Count;
            var ocultas = 0;
            for (var i = 1; i <= total; i++)
            {
                dynamic planilha = planilhas[i];
                int visivel = planilha.Visible;
                if (visivel != -1)
                {
                    ocultas++;
                }
            }

            if (_opcoes.PlanilhaNaLarguraDaPagina)
            {
                AjustarALargura(excel, pasta);
            }

            try
            {
                pasta.ExportAsFixedFormat(
                    Type: 0,
                    Filename: pdf,
                    Quality: 0,
                    IncludeDocProperties: true,
                    IgnorePrintAreas: false,
                    OpenAfterPublish: false);
            }
            catch (COMException ex) when (Vazia(excel, pasta))
            {
                throw new ErroPdfException("A planilha está vazia: não há nada para pôr no PDF.", ex);
            }

            return ocultas switch
            {
                0 => "",
                1 => "1 planilha oculta ficou de fora do PDF.",
                _ => $"{ocultas} planilhas ocultas ficaram de fora do PDF.",
            };
        }
        finally
        {
            if (pasta is not null)
            {
                Tentar(() => pasta.Close(SaveChanges: false));
            }

            Soltar(pasta);
            Soltar(pastas);
        }
    }

    /// <summary>Só na cópia aberta, que é fechada sem salvar: o arquivo do usuário não muda.</summary>
    private static void AjustarALargura(dynamic excel, dynamic pasta)
    {
        // Sem conversar com a impressora a cada mudança, o ajuste é muito mais rápido.
        Tentar(() => excel.PrintCommunication = false);
        try
        {
            dynamic planilhas = pasta.Worksheets;
            int total = planilhas.Count;
            for (var i = 1; i <= total; i++)
            {
                dynamic configuracao = planilhas[i].PageSetup;
                configuracao.Zoom = false;
                configuracao.FitToPagesWide = 1;
                configuracao.FitToPagesTall = false;
            }
        }
        finally
        {
            Tentar(() => excel.PrintCommunication = true);
        }
    }

    private static bool Vazia(dynamic excel, dynamic pasta)
    {
        try
        {
            dynamic planilhas = pasta.Worksheets;
            int total = planilhas.Count;
            for (var i = 1; i <= total; i++)
            {
                dynamic planilha = planilhas[i];
                double preenchidas = excel.WorksheetFunction.CountA(planilha.Cells);
                int formas = planilha.Shapes.Count;
                if (preenchidas > 0 || formas > 0)
                {
                    return false;
                }
            }

            int graficos = pasta.Charts.Count;
            return graficos == 0;
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return false;
        }
    }

    private static string ConverterNoPowerPoint(dynamic powerPoint, string origem, string pdf)
    {
        dynamic? apresentacoes = null;
        dynamic? apresentacao = null;
        try
        {
            apresentacoes = powerPoint.Presentations;
            apresentacao = apresentacoes.Open(FileName: origem, ReadOnly: -1, Untitled: 0, WithWindow: 0);

            dynamic slides = apresentacao.Slides;
            int total = slides.Count;
            if (total == 0)
            {
                throw new ErroPdfException("A apresentação não tem nenhum slide: não há nada para pôr no PDF.");
            }

            var ocultos = 0;
            for (var i = 1; i <= total; i++)
            {
                int oculto = slides[i].SlideShowTransition.Hidden;
                if (oculto != 0)
                {
                    ocultos++;
                }
            }

            if (ocultos == total)
            {
                throw new ErroPdfException("Todos os slides da apresentação estão ocultos: não há nada para pôr no PDF.");
            }

            // Gravar uma cópia como PDF (32, ppSaveAsPDF) não muda a apresentação aberta e deixa os
            // slides ocultos de fora. O ExportAsFixedFormat do PowerPoint não aceita ser chamado daqui.
            apresentacao.SaveCopyAs(pdf, 32);

            return ocultos switch
            {
                0 => "",
                1 => "1 slide oculto ficou de fora do PDF.",
                _ => $"{ocultos} slides ocultos ficaram de fora do PDF.",
            };
        }
        finally
        {
            if (apresentacao is not null)
            {
                Tentar(() => apresentacao.Close());
            }

            Soltar(apresentacao);
            Soltar(apresentacoes);
        }
    }

    // Instâncias do Office -----------------------------------------------------------

    private Instancia Obter(ProgramaOffice programa)
    {
        if (_abertos.TryGetValue(programa, out var aberta))
        {
            if (aberta.Viva())
            {
                return aberta;
            }

            Descartar(programa, aberta, fechar: false);
        }

        var nome = OfficeParaPdf.Nome(programa);
        var tipo = Type.GetTypeFromProgID(OfficeParaPdf.IdentificadorCom(programa))
            ?? throw new ErroPdfException($"O {nome} não está instalado neste computador. Para converter esse tipo de arquivo, é preciso ter o Microsoft Office com o {nome}.");

        var nomeDoProcesso = programa switch
        {
            ProgramaOffice.Word => "WINWORD",
            ProgramaOffice.Excel => "EXCEL",
            _ => "POWERPNT",
        };
        var jaAbertos = IdentificadoresDe(nomeDoProcesso);

        object aplicativo;
        try
        {
            aplicativo = Activator.CreateInstance(tipo) ?? throw new InvalidOperationException("O Windows não devolveu o programa.");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or System.Reflection.TargetInvocationException)
        {
            throw new ErroPdfException($"Não foi possível abrir o {nome}. Confira se o Office está instalado e ativado, abrindo o {nome} uma vez. Detalhe: {ex.Message}", ex);
        }

        var instancia = new Instancia(aplicativo);
        try
        {
            instancia.Pid = DescobrirProcesso(programa, aplicativo);
            if (instancia.Pid is null)
            {
                // Sem janela para consultar (o PowerPoint só cria a dele ao abrir uma apresentação):
                // o processo novo é o que não existia antes.
                var novos = IdentificadoresDe(nomeDoProcesso).Except(jaAbertos).ToList();
                instancia.Pid = novos.Count == 1 ? novos[0] : null;
            }

            // O PowerPoint aceita um só por usuário: se ele já estava aberto, é o do usuário, que
            // não pode ser fechado nem encerrado. Só a apresentação aberta aqui é fechada. O Word e
            // o Excel sempre abrem um programa novo, que pode ser fechado mesmo sem saber o processo.
            instancia.Propria = instancia.Pid is int pid && !jaAbertos.Contains(pid);
            instancia.PodeFechar = instancia.Propria || (programa != ProgramaOffice.PowerPoint && instancia.Pid is null);
            if (instancia.Propria)
            {
                try
                {
                    using var processo = Process.GetProcessById(instancia.Pid!.Value);
                    ProcessosFilhos.Vincular(processo);
                }
                catch (ArgumentException)
                {
                    // Já terminou: a primeira chamada vai falhar e explicar.
                }
            }

            Configurar(programa, instancia);
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Descartar(programa, instancia, fechar: true);
            throw new ErroPdfException($"Não foi possível preparar o {nome}: {ex.Message}", ex);
        }

        _abertos[programa] = instancia;
        return instancia;
    }

    /// <summary>
    /// Só valem para esta sessão do programa: alertas desligados (eles travariam a conversão sem
    /// ninguém para responder) e macros desligadas (o arquivo pode ter vindo de qualquer lugar).
    /// Num programa do usuário, os valores dele voltam no fim.
    /// </summary>
    private static void Configurar(ProgramaOffice programa, Instancia instancia)
    {
        dynamic app = instancia.Aplicativo;
        instancia.SegurancaAnterior = app.AutomationSecurity;
        instancia.AlertasAnteriores = app.DisplayAlerts;
        app.AutomationSecurity = 3;
        switch (programa)
        {
            case ProgramaOffice.Word:
                app.Visible = false;
                app.DisplayAlerts = 0;
                break;
            case ProgramaOffice.Excel:
                app.Visible = false;
                app.DisplayAlerts = false;
                if (instancia.PodeFechar)
                {
                    app.ScreenUpdating = false;
                    app.EnableEvents = false;
                }

                break;
            default:
                app.DisplayAlerts = 1;
                break;
        }
    }

    private static int? DescobrirProcesso(ProgramaOffice programa, object aplicativo)
    {
        dynamic app = aplicativo;
        IntPtr janela;
        try
        {
            switch (programa)
            {
                case ProgramaOffice.Excel:
                    janela = new IntPtr((int)app.Hwnd);
                    break;
                case ProgramaOffice.PowerPoint:
                    janela = new IntPtr((int)app.HWND);
                    break;
                default:
                    // O Word não informa a própria janela: um título único permite encontrá-la.
                    string titulo = app.Caption;
                    var marca = "mtpdf-" + Guid.NewGuid().ToString("N");
                    app.Caption = marca;
                    janela = FindWindowW("OpusApp", marca);
                    app.Caption = titulo;
                    break;
            }
        }
        catch (Exception ex) when (ex is COMException or MissingMemberException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
            return null;
        }

        if (janela == IntPtr.Zero)
        {
            return null;
        }

        _ = GetWindowThreadProcessId(janela, out var pid);
        return pid == 0 ? null : (int)pid;
    }

    private void Descartar(ProgramaOffice programa, Instancia instancia, bool fechar)
    {
        if (_abertos.TryGetValue(programa, out var registrada) && ReferenceEquals(registrada, instancia))
        {
            _abertos.Remove(programa);
        }

        Process? processo = null;
        if (instancia.Propria && instancia.Pid is int pid)
        {
            try
            {
                processo = Process.GetProcessById(pid);
            }
            catch (ArgumentException)
            {
                // Já terminou.
            }
        }

        try
        {
            if (fechar)
            {
                dynamic app = instancia.Aplicativo;
                var doUsuario = instancia.PodeFechar && TemArquivoAberto(programa, app);
                if (doUsuario)
                {
                    // O usuário abriu um arquivo dele neste programa durante a conversão (o Windows
                    // pode mandar um duplo clique para o programa já aberto). Fica aberto, visível e
                    // com as configurações dele; não pode ser fechado nem encerrado.
                    processo?.Dispose();
                    processo = null;
                    Devolver(programa, instancia, app);
                }
                else if (instancia.PodeFechar)
                {
                    if (programa == ProgramaOffice.Word)
                    {
                        Tentar(() => app.Quit(SaveChanges: 0));
                    }
                    else
                    {
                        Tentar(() => app.Quit());
                    }
                }
                else
                {
                    Devolver(programa, instancia, app);
                }
            }

            Soltar(instancia.Aplicativo);

            // Objetos intermediários (planilhas, células) ainda presos impedem o programa de fechar.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            if (processo is not null && !processo.WaitForExit(fechar ? 15_000 : 0))
            {
                // Mesmo depois de mandado sair, o Office às vezes fica aberto sem janela, ocupando memória.
                Tentar(() => processo.Kill(entireProcessTree: true));
                Tentar(() => processo.WaitForExit(5_000));
            }
        }
        finally
        {
            processo?.Dispose();
        }
    }

    /// <summary>Há algum arquivo aberto no programa (as conversões fecham os seus ao terminar).</summary>
    private static bool TemArquivoAberto(ProgramaOffice programa, dynamic app)
    {
        try
        {
            int abertos = programa switch
            {
                ProgramaOffice.Word => app.Documents.Count,
                ProgramaOffice.Excel => app.Workbooks.Count,
                _ => app.Presentations.Count,
            };
            return abertos > 0;
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
            return false;
        }
    }

    /// <summary>Desfaz as configurações desta sessão num programa que fica aberto para o usuário.</summary>
    private static void Devolver(ProgramaOffice programa, Instancia instancia, dynamic app)
    {
        if (instancia.SegurancaAnterior is not null)
        {
            Tentar(() => app.AutomationSecurity = instancia.SegurancaAnterior);
        }

        if (instancia.AlertasAnteriores is not null)
        {
            Tentar(() => app.DisplayAlerts = instancia.AlertasAnteriores);
        }

        if (programa == ProgramaOffice.Excel)
        {
            Tentar(() => app.ScreenUpdating = true);
            Tentar(() => app.EnableEvents = true);
        }

        if (instancia.PodeFechar && programa != ProgramaOffice.PowerPoint)
        {
            Tentar(() => app.Visible = true);
        }
    }

    private static HashSet<int> IdentificadoresDe(string nomeDoProcesso)
    {
        var processos = Process.GetProcessesByName(nomeDoProcesso);
        try
        {
            return [.. processos.Select(p => p.Id)];
        }
        finally
        {
            foreach (var processo in processos)
            {
                processo.Dispose();
            }
        }
    }

    // Arquivos ---------------------------------------------------------------------------

    /// <summary>
    /// O Office não abre caminhos muito longos (o Excel recusa acima de 218 caracteres). Nesses
    /// casos ele recebe uma cópia na área de trabalho, com o mesmo nome sempre que couber.
    /// O PowerPoint sempre recebe uma cópia: ele é um só por usuário e, se o arquivo já estiver
    /// aberto nele, abrir o mesmo caminho devolveria a apresentação do usuário, que seria fechada.
    /// </summary>
    private static string PrepararEntrada(string caminho, AreaDeTrabalho area, bool copiar)
    {
        if (!copiar && caminho.Length <= 200)
        {
            return caminho;
        }

        try
        {
            var copia = area.Novo(Path.GetFileName(caminho));
            if (copia.Length > 200)
            {
                copia = area.Novo("documento" + Path.GetExtension(caminho));
            }

            File.Copy(caminho, copia, overwrite: true);
            return copia;
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível preparar \"{Path.GetFileName(caminho)}\": {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Arquivos novos do Office (docx, xlsx, pptx...) são pacotes ZIP; protegidos por senha, viram
    /// um contêiner OLE com o pacote cifrado dentro. Assim eles são recusados antes de o Office
    /// abrir (o PowerPoint, ao contrário do Word e do Excel, abriria uma janela pedindo a senha).
    /// </summary>
    internal static bool ProtegidoPorSenha(string caminho)
    {
        var extensao = Path.GetExtension(caminho).ToLowerInvariant();
        if (extensao.Length < 5 || extensao[^1] is not ('x' or 'm') && extensao != ".xlsb")
        {
            return false;
        }

        try
        {
            Span<byte> inicio = stackalloc byte[8];
            using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fluxo.ReadAtLeast(inicio, 8, throwOnEndOfStream: false) < 8
                || !inicio.SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
            {
                return false;
            }

            // Um .doc antigo renomeado para .docx também é OLE; o protegido tem o fluxo "EncryptionInfo",
            // listado no diretório do contêiner. O cabeçalho diz onde o diretório começa (num arquivo
            // grande ele pode estar longe do início).
            var nome = System.Text.Encoding.Unicode.GetBytes("EncryptionInfo");
            var cabecalho = new byte[0x34];
            fluxo.Position = 0;
            if (fluxo.ReadAtLeast(cabecalho, cabecalho.Length, throwOnEndOfStream: false) == cabecalho.Length)
            {
                var deslocamento = BitConverter.ToUInt16(cabecalho, 0x1E);
                var primeiro = BitConverter.ToUInt32(cabecalho, 0x30);
                if (deslocamento is 9 or 12 && primeiro < 0xFFFFFFFA)
                {
                    var inicioDoDiretorio = ((long)primeiro + 1) << deslocamento;
                    if (inicioDoDiretorio < fluxo.Length)
                    {
                        var diretorio = new byte[4 << deslocamento];
                        fluxo.Position = inicioDoDiretorio;
                        var lidosDoDiretorio = fluxo.ReadAtLeast(diretorio, diretorio.Length, throwOnEndOfStream: false);
                        if (diretorio.AsSpan(0, lidosDoDiretorio).IndexOf(nome) >= 0)
                        {
                            return true;
                        }
                    }
                }
            }

            var buffer = new byte[Math.Min(fluxo.Length, 4 * 1024 * 1024)];
            fluxo.Position = 0;
            var lidos = fluxo.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return buffer.AsSpan(0, lidos).IndexOf(nome) >= 0;
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            return false;
        }
    }

    private static string MensagemDeSenha(ProgramaOffice programa, string nomeArquivo) =>
        $"\"{nomeArquivo}\" está protegido por senha. Abra-o no {OfficeParaPdf.Nome(programa)}, tire a senha (Arquivo > Informações > Proteger) e tente de novo, ou use “Salvar como PDF” no próprio {OfficeParaPdf.Nome(programa)}.";

    private static ErroPdfException Traduzir(Exception ex, ProgramaOffice programa, string nomeArquivo, string caminho)
    {
        var nome = OfficeParaPdf.Nome(programa);
        var detalhe = ex.Message.Trim();
        if (detalhe.Contains("senha", StringComparison.OrdinalIgnoreCase) || detalhe.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            return new ErroPdfException(MensagemDeSenha(programa, nomeArquivo), ex);
        }

        return new ErroPdfException($"O {nome} não conseguiu converter \"{nomeArquivo}\". O arquivo pode estar danificado ou não ser do tipo que o nome indica. Detalhe do {nome}: {detalhe}", ex);
    }

    private static string Minutos(TimeSpan limite) => limite.TotalMinutes >= 1
        ? (limite.TotalMinutes == 1 ? "1 minuto" : $"{limite.TotalMinutes:0} minutos")
        : $"{limite.TotalSeconds:0} segundos";

    // Utilitários ----------------------------------------------------------------------------

    private static void Soltar(object? objeto)
    {
        if (objeto is not null && Marshal.IsComObject(objeto))
        {
            Tentar(() => Marshal.FinalReleaseComObject(objeto));
        }
    }

    /// <summary>Limpeza que não pode esconder o erro original nem impedir o resto da limpeza.</summary>
    private static void Tentar(Action acao)
    {
        try
        {
            acao();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // O programa já fechou ou recusou; não há mais o que fazer aqui.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? classe, string? titulo);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr janela, out uint pid);

    /// <summary>Um programa do Office aberto pelo conversor (ou o do usuário, no caso do PowerPoint).</summary>
    private sealed class Instancia(object aplicativo)
    {
        public object Aplicativo { get; } = aplicativo;

        public int? Pid { get; set; }

        /// <summary>Processo aberto por este conversor e identificado: se travar, pode ser encerrado.</summary>
        public bool Propria { get; set; }

        /// <summary>Programa aberto por este conversor: é fechado no fim (o do usuário fica aberto).</summary>
        public bool PodeFechar { get; set; }

        public object? SegurancaAnterior { get; set; }

        public object? AlertasAnteriores { get; set; }

        public bool Viva()
        {
            if (Pid is not int pid)
            {
                return true;
            }

            try
            {
                using var processo = Process.GetProcessById(pid);
                return !processo.HasExited;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        public void Encerrar()
        {
            if (!Propria || Pid is not int pid)
            {
                return;
            }

            try
            {
                using var processo = Process.GetProcessById(pid);
                processo.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Já terminou.
            }
        }
    }

    /// <summary>
    /// Encerra o programa se o usuário cancelar ou se a conversão passar do limite de tempo: uma
    /// janela que ninguém vê (pedido de senha, aviso) deixaria a conversão parada para sempre.
    /// O programa do usuário nunca é encerrado.
    /// </summary>
    private sealed class Vigia : IDisposable
    {
        private readonly Timer _relogio;
        private readonly CancellationTokenRegistration _registro;
        private readonly Instancia _instancia;
        private int _encerrou;

        public Vigia(Instancia instancia, TimeSpan limite, CancellationToken cancelamento)
        {
            _instancia = instancia;
            _relogio = new Timer(_ => Encerrar(), null, limite, Timeout.InfiniteTimeSpan);
            _registro = cancelamento.Register(Encerrar);
        }

        public bool Encerrou => Volatile.Read(ref _encerrou) == 1;

        private void Encerrar()
        {
            if (_instancia.Propria && Interlocked.Exchange(ref _encerrou, 1) == 0)
            {
                _instancia.Encerrar();
            }
        }

        public void Dispose()
        {
            _relogio.Dispose();
            _registro.Dispose();
        }
    }
}

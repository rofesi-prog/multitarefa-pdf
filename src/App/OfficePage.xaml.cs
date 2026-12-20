using System.Collections.ObjectModel;
using MultitarefaPdf.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MultitarefaPdf_App;

/// <summary>Um arquivo do Office escolhido pelo usuário.</summary>
public sealed class ItemOffice
{
    public required string Caminho { get; init; }

    public required ProgramaOffice Programa { get; init; }

    public required long Tamanho { get; init; }

    public string Nome => Path.GetFileName(Caminho);

    public string Pasta => Path.GetDirectoryName(Caminho) ?? "";

    public string Detalhe => $"{OfficeParaPdf.Nome(Programa)} · {Dialogos.EmMb(Tamanho)}";

    /// <summary>Glifos da fonte Segoe Fluent Icons: documento, grade e apresentação.</summary>
    public string Icone => Programa switch
    {
        ProgramaOffice.Word => "\uE8A5",
        ProgramaOffice.Excel => "\uF0E2",
        _ => "\uE786",
    };

    /// <summary>É o que o leitor de tela anuncia para o item na lista.</summary>
    public override string ToString() => $"{Nome}, {OfficeParaPdf.Nome(Programa)}";
}

/// <summary>
/// Ferramenta Office em PDF: o Word, o Excel e o PowerPoint instalados convertem cada arquivo.
/// Um arquivo vai para onde o usuário escolher; vários vão para uma pasta, um PDF para cada.
/// </summary>
public sealed partial class OfficePage : Page
{
    private readonly ObservableCollection<ItemOffice> _arquivos = [];
    private readonly HashSet<ProgramaOffice> _instalados = [];
    private string? _ultimaSaida;

    /// <summary>PDFs gravados pela última conversão, que podem seguir para outra ferramenta.</summary>
    private IReadOnlyList<string> _resultados = [];

    /// <summary>Verdadeiro enquanto a conversão roda; a tela não aceita outra ação.</summary>
    private bool _ocupado;
    private CancellationTokenSource? _cancelamento;

    public OfficePage()
    {
        InitializeComponent();
        Ferramenta.DaTela(typeof(OfficePage))?.PreencherCabecalho(Selo, IconeDoSelo, null);
        ListaArquivos.ItemsSource = _arquivos;
        _arquivos.CollectionChanged += (_, _) => AtualizarEstado();
        foreach (var programa in Enum.GetValues<ProgramaOffice>())
        {
            if (OfficeParaPdf.Instalado(programa))
            {
                _instalados.Add(programa);
            }
        }

        AtualizarEstado();
        if (_instalados.Count == 0)
        {
            Mostrar(
                InfoBarSeverity.Warning,
                "Microsoft Office não encontrado",
                "Esta ferramenta usa o Word, o Excel e o PowerPoint instalados no computador, e nenhum deles foi encontrado. Instale o Microsoft Office para converter esses arquivos.");
            Aviso.IsClosable = false;
        }
    }

    private void AoVoltar(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    // Entrada de arquivos -------------------------------------------------------

    private async void AoAdicionar(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
        {
            return;
        }

        try
        {
            await AdicionarAsync(await Dialogos.EscolherArquivosDoOfficeAsync());
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível adicionar", Dialogos.MensagemInesperada(ex));
        }
    }

    private void AoArrastarSobre(object sender, DragEventArgs e)
    {
        if (!_ocupado && _instalados.Count > 0 && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Adicionar à lista";
        }
    }

    private async void AoSoltar(object sender, DragEventArgs e)
    {
        if (_ocupado || _instalados.Count == 0 || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        try
        {
            var itens = await e.DataView.GetStorageItemsAsync();
            await AdicionarAsync(itens.OfType<StorageFile>().Select(a => a.Path).ToList());
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível adicionar", Dialogos.MensagemInesperada(ex));
        }
    }

    private async Task AdicionarAsync(IReadOnlyList<string> caminhos)
    {
        if (_ocupado || caminhos.Count == 0)
        {
            return;
        }

        var recusados = new List<string>();
        var repetidos = 0;
        foreach (var caminho in caminhos)
        {
            var nome = Path.GetFileName(caminho);
            var programa = OfficeParaPdf.Programa(caminho);
            if (programa is null)
            {
                recusados.Add($"{nome}: não é um arquivo do Word, do Excel ou do PowerPoint.");
                continue;
            }

            if (nome.StartsWith("~$", StringComparison.Ordinal))
            {
                recusados.Add($"{nome}: é um arquivo temporário que o Office cria enquanto o documento está aberto, não o documento.");
                continue;
            }

            if (!_instalados.Contains(programa.Value))
            {
                recusados.Add($"{nome}: precisa do {OfficeParaPdf.Nome(programa.Value)}, que não está instalado neste computador.");
                continue;
            }

            if (_arquivos.Any(a => string.Equals(a.Caminho, caminho, StringComparison.OrdinalIgnoreCase)))
            {
                repetidos++;
                continue;
            }

            try
            {
                var tamanho = await Task.Run(() => new FileInfo(caminho).Length);
                _arquivos.Add(new ItemOffice { Caminho = caminho, Programa = programa.Value, Tamanho = tamanho });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                recusados.Add($"{nome}: {ex.Message}");
            }
        }

        if (repetidos > 0)
        {
            recusados.Add(repetidos == 1 ? "1 arquivo já estava na lista." : $"{repetidos} arquivos já estavam na lista.");
        }

        if (recusados.Count > 0)
        {
            Mostrar(InfoBarSeverity.Warning, "Alguns arquivos não foram adicionados", Dialogos.ResumoDeRecusados(recusados));
        }
    }

    private void AoMudarSelecao(object sender, SelectionChangedEventArgs e) => AtualizarEstado();

    private void AoRemover(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
        {
            return;
        }

        foreach (var item in ListaArquivos.SelectedItems.OfType<ItemOffice>().ToList())
        {
            _arquivos.Remove(item);
        }
    }

    // Converter ----------------------------------------------------------------------

    private async void AoConverter(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _arquivos.Count == 0)
        {
            return;
        }

        try
        {
            var opcoes = new OpcoesOfficeParaPdf(PlanilhaNaLarguraDaPagina: CaixaLargura.IsChecked == true);

            // Fotografia da lista: o que for convertido e o que a mensagem disser vêm dos mesmos itens.
            var arquivos = _arquivos.ToList();
            if (arquivos.Count == 1)
            {
                await ConverterUmAsync(arquivos[0], opcoes);
            }
            else
            {
                await ConverterVariosAsync(arquivos, opcoes);
            }
        }
        catch (OperationCanceledException)
        {
            Mostrar(InfoBarSeverity.Informational, "Cancelado", "A conversão foi interrompida e nada foi gravado.");
        }
        catch (ErroPdfException ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível converter", ex.Message);
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível converter", Dialogos.MensagemInesperada(ex));
        }
        finally
        {
            Ocupado(false);
        }
    }

    private async Task ConverterUmAsync(ItemOffice arquivo, OpcoesOfficeParaPdf opcoes)
    {
        var destino = await Dialogos.EscolherDestinoAsync(Path.GetFileNameWithoutExtension(arquivo.Caminho));
        if (destino is null)
        {
            return;
        }

        var cancelamento = IniciarCancelavel();
        TextoResumo.Text = $"Convertendo no {OfficeParaPdf.Nome(arquivo.Programa)}: {arquivo.Nome}";
        var resultado = await OfficeParaPdf.EmThreadSta(() =>
        {
            using var conversor = new ConversorOffice(opcoes);
            return conversor.Converter(arquivo.Caminho, destino, cancelamento);
        });

        _ultimaSaida = destino;
        _resultados = [destino];
        var paginas = resultado.Paginas == 1 ? "1 página" : $"{resultado.Paginas} páginas";
        var mensagem = $"{Path.GetFileName(destino)} · {paginas} · {Dialogos.EmMb(new FileInfo(destino).Length)}";
        if (resultado.Observacao.Length > 0)
        {
            mensagem += Environment.NewLine + "O arquivo " + resultado.Observacao;
        }

        Mostrar(resultado.Observacao.Length > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success, "PDF criado", mensagem, mostrarAbrirPasta: true);
    }

    private async Task ConverterVariosAsync(IReadOnlyList<ItemOffice> arquivos, OpcoesOfficeParaPdf opcoes)
    {
        var pasta = await Dialogos.EscolherPastaAsync();
        if (pasta is null)
        {
            return;
        }

        var entradas = arquivos.Select(a => new ArquivoPdf(a.Caminho)).ToList();
        var cancelamento = IniciarCancelavel();
        var progresso = new Progress<ProgressoDoLote>(p => TextoResumo.Text = p.Feitos < p.Total ? $"Convertendo {p.Feitos + 1} de {p.Total}: {p.Nome}" : "");

        Task<ResultadoLote> Executar(bool sobrescrever) => OfficeParaPdf.EmThreadSta(() =>
        {
            using var conversor = new ConversorOffice(opcoes);
            return LotePdf.Executar(
                entradas,
                pasta,
                "",
                ".pdf",
                (entrada, destino, cancelar) => new FeitoNoLote(true, conversor.Converter(entrada.Caminho, destino, cancelar).Observacao),
                sobrescrever,
                progresso,
                cancelamento);
        });

        ResultadoLote resultado;
        try
        {
            resultado = await Executar(sobrescrever: false);
        }
        catch (ArquivosExistentesException ex)
        {
            var substituir = await Dialogos.ConfirmarAsync(
                "Substituir arquivos existentes?",
                ex.Message + " Se continuar, eles serão substituídos pelos novos.",
                "Substituir",
                XamlRoot);
            if (!substituir)
            {
                Mostrar(InfoBarSeverity.Informational, "Nada foi gravado", "Escolha outra pasta para manter os arquivos que já existem.");
                return;
            }

            resultado = await Executar(sobrescrever: true);
        }

        var gravados = resultado.Gravados;
        var falhas = resultado.Itens.Where(i => i.Problema is not null).ToList();
        var avisos = resultado.Itens.Where(i => i.Problema is null && i.Detalhe.Length > 0).ToList();
        _ultimaSaida = gravados.Count > 0 ? gravados[0].Saida : null;
        _resultados = [.. gravados.Select(g => g.Saida!)];

        var linhas = new List<string>
        {
            gravados.Count == 1
                ? $"1 de {arquivos.Count} arquivos convertido em {pasta}"
                : $"{gravados.Count} de {arquivos.Count} arquivos convertidos em {pasta}",
        };

        // As falhas vêm primeiro e nenhuma fica sem nome; o limite vale para o texto de cada uma.
        const int limite = 6;
        var observacoes = falhas.Select(i => $"{i.Nome}: {i.Problema}").Concat(avisos.Select(i => $"{i.Nome}: {i.Detalhe}")).ToList();
        linhas.AddRange(observacoes.Take(limite));
        if (observacoes.Count > limite)
        {
            var falhasOcultas = falhas.Skip(limite).Select(i => i.Nome).ToList();
            if (falhasOcultas.Count > 0)
            {
                linhas.Add("Também não foram convertidos: " + string.Join(", ", falhasOcultas) + ".");
            }

            var avisosOcultos = observacoes.Count - limite - falhasOcultas.Count;
            if (avisosOcultos > 0)
            {
                linhas.Add($"… e mais {avisosOcultos} arquivo(s) com observação.");
            }
        }

        var gravidade = gravados.Count > 0
            ? (resultado.Cancelado || falhas.Count > 0 || avisos.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success)
            : resultado.Cancelado || falhas.Count == 0 ? InfoBarSeverity.Informational : InfoBarSeverity.Error;
        Mostrar(
            gravidade,
            resultado.Cancelado ? "Conversão interrompida"
                : gravados.Count == 0 ? "Nenhum arquivo foi convertido"
                : falhas.Count > 0 ? "Conversão concluída, com pendências"
                : "Conversão concluída",
            string.Join(Environment.NewLine, linhas),
            mostrarAbrirPasta: gravados.Count > 0);
    }

    private void AoCancelar(object sender, RoutedEventArgs e)
    {
        BotaoCancelar.IsEnabled = false;
        TextoResumo.Text = "Cancelando…";
        _cancelamento?.Cancel();
    }

    private void AoAbrirPasta(object sender, RoutedEventArgs e)
    {
        if (_ultimaSaida is not null)
        {
            Dialogos.MostrarNoExplorador(_ultimaSaida);
        }
    }

    // Estado da tela ------------------------------------------------------------------

    /// <summary>Marca a tela como ocupada e mostra o botão Cancelar para a conversão que vai começar.</summary>
    private CancellationToken IniciarCancelavel()
    {
        _cancelamento?.Dispose();
        _cancelamento = new CancellationTokenSource();
        Aviso.IsOpen = false;
        Ocupado(true);
        BotaoCancelar.IsEnabled = true;
        BotaoCancelar.Visibility = Visibility.Visible;
        return _cancelamento.Token;
    }

    private void Ocupado(bool ocupado)
    {
        _ocupado = ocupado;
        Progresso.IsActive = ocupado;
        if (!ocupado)
        {
            BotaoCancelar.Visibility = Visibility.Collapsed;
        }

        AtualizarEstado();
    }

    private void AtualizarEstado()
    {
        if (ListaArquivos is null || CaixaLargura is null)
        {
            return;
        }

        var temOffice = _instalados.Count > 0;
        TextoVazio.Visibility = _arquivos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BotaoVoltar.IsEnabled = !_ocupado;
        BotaoAdicionar.IsEnabled = !_ocupado && temOffice;
        BotaoRemover.IsEnabled = !_ocupado && ListaArquivos.SelectedItems.Count > 0;
        CaixaLargura.IsEnabled = !_ocupado && _arquivos.Any(a => a.Programa == ProgramaOffice.Excel);
        CaixaLargura.Visibility = _instalados.Contains(ProgramaOffice.Excel) ? Visibility.Visible : Visibility.Collapsed;
        BotaoConverter.IsEnabled = !_ocupado && _arquivos.Count > 0;
        BotaoConverter.Content = _arquivos.Count > 1 ? "Converter e salvar numa pasta" : "Converter e salvar";
        if (!_ocupado)
        {
            TextoResumo.Text = _arquivos.Count switch
            {
                0 => "",
                1 => "1 arquivo: será gravado 1 PDF.",
                _ => $"{_arquivos.Count} arquivos: será gravado um PDF para cada, na pasta que você escolher.",
            };
        }
    }

    private void Mostrar(InfoBarSeverity gravidade, string titulo, string mensagem, bool mostrarAbrirPasta = false)
    {
        Aviso.Severity = gravidade;
        Aviso.Title = titulo;
        Aviso.Message = mensagem;
        BotaoAbrirPasta.Visibility = mostrarAbrirPasta ? Visibility.Visible : Visibility.Collapsed;

        // Encadeamento: os PDFs criados podem seguir para outra ferramenta (vários, também para Juntar).
        var arquivos = _resultados;
        var destinos = mostrarAbrirPasta && arquivos.Count > 0
            ? Ferramenta.DeUmArquivo().Where(f => arquivos.Count == 1 || Ferramenta.AceitaVarios(f.Tipo)).ToList()
            : [];
        BotaoContinuar.Visibility = destinos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (destinos.Count > 0)
        {
            var menu = new MenuFlyout();
            if (arquivos.Count > 1)
            {
                var juntar = new MenuFlyoutItem { Text = "Juntar PDF" };
                juntar.Click += (_, _) => Seguir(typeof(JuntarPage), arquivos);
                menu.Items.Add(juntar);
            }

            foreach (var (nome, tipo) in destinos)
            {
                var item = new MenuFlyoutItem { Text = nome };
                item.Click += (_, _) => Seguir(typeof(UmArquivoPage), new PedidoDeFerramenta(tipo, arquivos));
                menu.Items.Add(item);
            }

            BotaoContinuar.Content = arquivos.Count == 1 ? "Usar o PDF em outra ferramenta" : $"Usar os {arquivos.Count} PDFs em outra ferramenta";
            BotaoContinuar.Flyout = menu;
        }

        Aviso.IsOpen = true;
    }

    private void Seguir(Type pagina, object parametro)
    {
        if (!_ocupado && Frame.Navigate(pagina, parametro) && Frame.BackStack.Count > 1)
        {
            // Esta tela voltaria vazia; o Voltar da próxima vai direto à tela inicial.
            Frame.BackStack.RemoveAt(Frame.BackStack.Count - 1);
        }
    }
}

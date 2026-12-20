using System.Collections.ObjectModel;
using MultitarefaPdf.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MultitarefaPdf_App;

/// <summary>Uma página do documento aberto, com a miniatura dela quando já foi desenhada.</summary>
public sealed partial class PaginaItem(int numero) : System.ComponentModel.INotifyPropertyChanged
{
    private Microsoft.UI.Xaml.Media.ImageSource? _miniatura;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public int Numero { get; } = numero;

    public string Texto => $"Página {Numero}";

    public Microsoft.UI.Xaml.Media.ImageSource? Miniatura
    {
        get => _miniatura;
        set
        {
            _miniatura = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Miniatura)));
        }
    }

    /// <summary>É o que o leitor de tela anuncia para o item na lista.</summary>
    public override string ToString() => Texto;
}

/// <summary>
/// Tela das ferramentas que trabalham sobre um único arquivo: dividir, extrair, excluir,
/// reordenar e girar. O tipo chega como parâmetro de navegação.
/// </summary>
public sealed partial class UmArquivoPage : Page
{
    private readonly ObservableCollection<PaginaItem> _ordem = [];
    private TipoFerramenta _tipo;
    private ItemArquivo? _arquivo;
    private string? _ultimaSaida;

    /// <summary>Com mais de um arquivo escolhido, a ferramenta roda em lote; senão a lista fica vazia.</summary>
    private readonly List<ItemArquivo> _lote = [];

    /// <summary>PDFs gravados pela última operação, que podem seguir para outra ferramenta.</summary>
    private IReadOnlyList<string> _resultados = [];
    private IReadOnlyList<string>? _aCarregar;

    /// <summary>Muda a cada arquivo aberto; a pintura de miniaturas do arquivo anterior para ao notar.</summary>
    private int _geracaoDeMiniaturas;

    /// <summary>Acima disto as miniaturas não são desenhadas: custariam memória demais.</summary>
    private const int MaximoDeMiniaturas = 500;

    /// <summary>Verdadeiro enquanto um arquivo é carregado ou gravado; a tela não aceita outra ação.</summary>
    private bool _ocupado;
    private CancellationTokenSource? _cancelamento;

    public UmArquivoPage()
    {
        InitializeComponent();
        ListaPaginas.ItemsSource = _ordem;
        FaixaDePaginas.ItemsSource = _ordem;
        Loaded += AoCarregarATela;
        Unloaded += (_, _) => _geracaoDeMiniaturas++;
    }

    private bool AceitaLote => Ferramenta.AceitaVarios(_tipo);

    private async void AoCarregarATela(object sender, RoutedEventArgs e)
    {
        // Arquivos vindos de outra ferramenta: só dá para carregar com a tela pronta (a senha é pedida num diálogo).
        var caminhos = _aCarregar;
        _aCarregar = null;
        if (caminhos is null)
        {
            return;
        }

        try
        {
            await CarregarVariosAsync(caminhos);
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível abrir o arquivo", Dialogos.MensagemInesperada(ex));
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var pedido = e.Parameter as PedidoDeFerramenta;
        _tipo = pedido?.Tipo ?? (e.Parameter is TipoFerramenta tipo ? tipo : TipoFerramenta.Extrair);
        _aCarregar = e.NavigationMode == NavigationMode.New && pedido is { Arquivos.Count: > 0 } ? pedido.Arquivos : null;
        if (AceitaLote)
        {
            BotaoEscolher.Content = "Escolher arquivos";
            TextoArquivo.Text = "Arraste um ou mais PDFs para cá ou escolha os arquivos.";
        }

        (Titulo.Text, BotaoExecutar.Content) = _tipo switch
        {
            TipoFerramenta.Dividir => ("Dividir PDF", "Dividir e salvar"),
            TipoFerramenta.Extrair => ("Extrair páginas", "Extrair e salvar"),
            TipoFerramenta.Excluir => ("Excluir páginas", "Excluir e salvar"),
            TipoFerramenta.Reordenar => ("Reordenar páginas", "Salvar nova ordem"),
            TipoFerramenta.Comprimir => ("Comprimir PDF", "Comprimir e salvar"),
            TipoFerramenta.Reparar => ("Reparar PDF", "Reparar e salvar"),
            TipoFerramenta.ParaImagem => ("PDF em imagem", "Converter e salvar"),
            TipoFerramenta.ParaTexto => ("PDF em texto", "Extrair e salvar"),
            TipoFerramenta.Numerar => ("Numerar páginas", "Numerar e salvar"),
            TipoFerramenta.MarcaDagua => ("Marca d'água", "Aplicar e salvar"),
            TipoFerramenta.CabecalhoRodape => ("Cabeçalho e rodapé", "Aplicar e salvar"),
            TipoFerramenta.Carimbar => ("Carimbar", "Carimbar e salvar"),
            TipoFerramenta.Proteger => ("Proteger com senha", "Proteger e salvar"),
            _ => ("Girar páginas", "Girar e salvar"),
        };

        Ferramenta.DaTela(typeof(UmArquivoPage), _tipo)?.PreencherCabecalho(Selo, IconeDoSelo, DescricaoDaFerramenta);

        PainelComprimir.Visibility = Visivel(_tipo == TipoFerramenta.Comprimir);
        PainelReparar.Visibility = Visivel(_tipo == TipoFerramenta.Reparar);
        PainelImagem.Visibility = Visivel(_tipo == TipoFerramenta.ParaImagem);
        PainelTexto.Visibility = Visivel(_tipo == TipoFerramenta.ParaTexto);
        PainelNumerar.Visibility = Visivel(_tipo == TipoFerramenta.Numerar);
        PainelMarca.Visibility = Visivel(_tipo == TipoFerramenta.MarcaDagua);
        PainelCabecalho.Visibility = Visivel(_tipo == TipoFerramenta.CabecalhoRodape);
        PainelCarimbo.Visibility = Visivel(_tipo == TipoFerramenta.Carimbar);
        PainelProteger.Visibility = Visivel(_tipo == TipoFerramenta.Proteger);

        PainelDividir.Visibility = Visivel(_tipo == TipoFerramenta.Dividir);
        PainelReordenar.Visibility = Visivel(_tipo == TipoFerramenta.Reordenar);
        RolagemDasOpcoes.Visibility = Visivel(_tipo != TipoFerramenta.Reordenar);
        PainelPaginas.Visibility = Visivel(_tipo is TipoFerramenta.Extrair or TipoFerramenta.Excluir or TipoFerramenta.Girar);
        ComboGiro.Visibility = Visivel(_tipo == TipoFerramenta.Girar);

        (CaixaPaginas.Header, AjudaPaginas.Text) = _tipo switch
        {
            TipoFerramenta.Extrair => ("Páginas para extrair", "As páginas saem na ordem em que você digitar. Use 8- para ir até o fim."),
            TipoFerramenta.Excluir => ("Páginas para excluir", "As demais páginas ficam no novo arquivo. O original não é alterado."),
            _ => ("Páginas para girar", "Deixe em branco para girar o documento inteiro."),
        };
    }

    private static Visibility Visivel(bool sim) => sim ? Visibility.Visible : Visibility.Collapsed;

    private void AoVoltar(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    // Arquivo de entrada ---------------------------------------------------------

    private async void AoEscolher(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
        {
            return;
        }

        try
        {
            if (AceitaLote)
            {
                await CarregarVariosAsync(await Dialogos.EscolherPdfsAsync());
                return;
            }

            var caminho = await Dialogos.EscolherPdfAsync();
            if (caminho is not null)
            {
                await CarregarAsync(caminho);
            }
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível abrir o arquivo", Dialogos.MensagemInesperada(ex));
        }
    }

    private void AoArrastarSobre(object sender, DragEventArgs e)
    {
        if (!_ocupado && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = AceitaLote ? "Usar estes arquivos" : "Usar este arquivo";
        }
    }

    private async void AoSoltar(object sender, DragEventArgs e)
    {
        if (_ocupado || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        try
        {
            var itens = await e.DataView.GetStorageItemsAsync();
            await CarregarVariosAsync(itens.OfType<StorageFile>().Select(a => a.Path).ToList());
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível abrir o arquivo", Dialogos.MensagemInesperada(ex));
        }
    }

    private async Task CarregarAsync(string caminho)
    {
        if (_ocupado)
        {
            return;
        }

        if (!caminho.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            Mostrar(InfoBarSeverity.Warning, "Arquivo não aceito", $"{Path.GetFileName(caminho)} não é um arquivo PDF.");
            return;
        }

        Ocupado(true);
        try
        {
            var item = await Dialogos.CarregarAsync(caminho, XamlRoot, aceitarDanificado: _tipo == TipoFerramenta.Reparar);
            if (item is null)
            {
                Mostrar(InfoBarSeverity.Informational, "Arquivo não aberto", $"{Path.GetFileName(caminho)} é protegido e a senha não foi informada.");
                return;
            }

            Usar([item]);
        }
        catch (ErroPdfException ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível abrir o arquivo", ex.Message);
        }
        finally
        {
            Ocupado(false);
        }
    }

    /// <summary>Carrega um ou mais arquivos. Com mais de um, a ferramenta passa a trabalhar em lote.</summary>
    private async Task CarregarVariosAsync(IReadOnlyList<string> escolhidos)
    {
        var caminhos = escolhidos.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (_ocupado || caminhos.Count == 0)
        {
            return;
        }

        if (caminhos.Count == 1 || !AceitaLote)
        {
            await CarregarAsync(caminhos[0]);
            if (caminhos.Count > 1 && !Aviso.IsOpen)
            {
                Mostrar(InfoBarSeverity.Informational, "Só o primeiro arquivo foi usado", "Esta ferramenta trabalha com um arquivo por vez, porque as opções dependem das páginas de cada um.");
            }

            return;
        }

        Ocupado(true);
        var itens = new List<ItemArquivo>();
        var recusados = new List<string>();
        try
        {
            foreach (var caminho in caminhos)
            {
                if (!caminho.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    recusados.Add($"{Path.GetFileName(caminho)}: não é um arquivo PDF.");
                    continue;
                }

                try
                {
                    var item = await Dialogos.CarregarAsync(caminho, XamlRoot, aceitarDanificado: _tipo == TipoFerramenta.Reparar);
                    if (item is null)
                    {
                        recusados.Add($"{Path.GetFileName(caminho)}: protegido por senha, não adicionado.");
                    }
                    else
                    {
                        itens.Add(item);
                    }
                }
                catch (ErroPdfException ex)
                {
                    recusados.Add(ex.Message);
                }
            }

            if (itens.Count > 0)
            {
                Usar(itens);
            }
        }
        finally
        {
            Ocupado(false);
        }

        if (recusados.Count > 0)
        {
            Mostrar(
                InfoBarSeverity.Warning,
                itens.Count == 0 ? "Nenhum arquivo foi adicionado" : "Alguns arquivos não foram adicionados",
                Dialogos.ResumoDeRecusados(recusados));
        }
    }

    /// <summary>Passa a trabalhar com estes arquivos (um, ou vários em lote).</summary>
    private void Usar(IReadOnlyList<ItemArquivo> itens)
    {
        var item = itens[0];
        _arquivo = item;
        _lote.Clear();
        _resultados = [];
        Aviso.IsOpen = false;
        if (itens.Count > 1)
        {
            _lote.AddRange(itens);
            var paginas = itens.Sum(a => a.Paginas);
            var nomes = string.Join(", ", itens.Take(3).Select(a => a.Nome)) + (itens.Count > 3 ? $" e mais {itens.Count - 3}" : "");
            TextoArquivo.Text = $"{itens.Count} arquivos, com as mesmas opções para todos";
            TextoDetalhe.Text = (paginas > 0 ? $"{paginas} páginas ao todo · " : "") + nomes;
            BotaoEscolher.Content = "Trocar arquivos";
            _ordem.Clear();
            _geracaoDeMiniaturas++;
            FaixaDePaginas.Visibility = Visibility.Collapsed;
            AjudaDaFaixa.Visibility = Visibility.Collapsed;
            return;
        }

        TextoArquivo.Text = item.Nome;
        TextoDetalhe.Text = $"{item.Detalhe} · {item.Pasta}";
        BotaoEscolher.Content = AceitaLote ? "Trocar arquivos" : "Trocar arquivo";
        PaginasPorParte.Maximum = Math.Max(1, item.Paginas);

        _ordem.Clear();
        for (var p = 1; p <= item.Paginas; p++)
        {
            _ordem.Add(new PaginaItem(p));
        }

        var comFaixa = _tipo is TipoFerramenta.Extrair or TipoFerramenta.Excluir or TipoFerramenta.Girar && item.Paginas is > 0 and <= MaximoDeMiniaturas;
        FaixaDePaginas.Visibility = Visivel(comFaixa);
        AjudaDaFaixa.Visibility = Visivel(comFaixa);
        if (comFaixa || (_tipo == TipoFerramenta.Reordenar && item.Paginas <= MaximoDeMiniaturas))
        {
            _ = DesenharMiniaturasAsync(item, _ordem.ToList());
        }
    }

    /// <summary>
    /// Desenha as miniaturas com o leitor de PDF do próprio Windows, uma a uma, sem travar a tela.
    /// São uma cortesia: se o Windows não conseguir abrir o arquivo, as páginas ficam só com o número.
    /// </summary>
    private async Task DesenharMiniaturasAsync(ItemArquivo item, IReadOnlyList<PaginaItem> paginas)
    {
        var geracao = ++_geracaoDeMiniaturas;
        try
        {
            var arquivo = await StorageFile.GetFileFromPathAsync(item.Caminho);
            var documento = string.IsNullOrEmpty(item.Senha)
                ? await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(arquivo)
                : await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(arquivo, item.Senha);
            var opcoes = new Windows.Data.Pdf.PdfPageRenderOptions { DestinationHeight = 232 };
            foreach (var pagina in paginas)
            {
                if (geracao != _geracaoDeMiniaturas || pagina.Numero > documento.PageCount)
                {
                    return;
                }

                using var folha = documento.GetPage((uint)(pagina.Numero - 1));
                using var fluxo = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await folha.RenderToStreamAsync(fluxo, opcoes);
                var imagem = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                await imagem.SetSourceAsync(fluxo);
                pagina.Miniatura = imagem;
            }
        }
        catch (Exception)
        {
            // Sem miniaturas a ferramenta funciona do mesmo jeito.
        }
    }

    private void AoClicarPagina(object sender, ItemClickEventArgs e)
    {
        if (!_ocupado && e.ClickedItem is PaginaItem pagina)
        {
            var atual = CaixaPaginas.Text.Trim().TrimEnd(',').TrimEnd();
            CaixaPaginas.Text = atual.Length == 0 ? pagina.Numero.ToString() : $"{atual}, {pagina.Numero}";
        }
    }

    // Opções -------------------------------------------------------------------------

    private void AoMudarModoDividir(object sender, SelectionChangedEventArgs e)
    {
        if (PaginasPorParte is null || IntervalosDividir is null)
        {
            return;
        }

        var porIntervalos = ModoDividir.SelectedIndex == 1;
        PaginasPorParte.Visibility = Visivel(!porIntervalos);
        IntervalosDividir.Visibility = Visivel(porIntervalos);
    }

    private void AoMudarSelecaoPagina(object sender, SelectionChangedEventArgs e) => AtualizarBotoesDeOrdem();

    private void AtualizarBotoesDeOrdem()
    {
        var indice = ListaPaginas.SelectedIndex;
        BotaoSubir.IsEnabled = !_ocupado && indice > 0;
        BotaoDescer.IsEnabled = !_ocupado && indice >= 0 && indice < _ordem.Count - 1;
    }

    private void AoSubir(object sender, RoutedEventArgs e) => MoverPagina(-1);

    private void AoDescer(object sender, RoutedEventArgs e) => MoverPagina(1);

    private void MoverPagina(int deslocamento)
    {
        var indice = ListaPaginas.SelectedIndex;
        var destino = indice + deslocamento;
        if (_ocupado || indice < 0 || destino < 0 || destino >= _ordem.Count)
        {
            return;
        }

        _ordem.Move(indice, destino);
        ListaPaginas.SelectedIndex = destino;
        ListaPaginas.ScrollIntoView(_ordem[destino]);
    }

    // Execução -----------------------------------------------------------------------

    private async void AoExecutar(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _arquivo is null)
        {
            return;
        }

        try
        {
            _resultados = [];
            var mudou = _lote.Count > 1 ? _lote.FirstOrDefault(a => a.MudouNoDisco()) : (_arquivo.MudouNoDisco() ? _arquivo : null);
            if (mudou is not null)
            {
                Mostrar(
                    InfoBarSeverity.Warning,
                    "O arquivo mudou depois de aberto",
                    $"“{mudou.Nome}” foi alterado, movido ou apagado. Escolha o arquivo de novo.");
                return;
            }

            if (_lote.Count > 1)
            {
                await LoteAsync(_lote.ToList());
                return;
            }

            if (_tipo == TipoFerramenta.Dividir)
            {
                await DividirAsync(_arquivo);
            }
            else if (_tipo == TipoFerramenta.Comprimir)
            {
                await ComprimirAsync(_arquivo);
            }
            else if (_tipo == TipoFerramenta.Reparar)
            {
                await RepararAsync(_arquivo);
            }
            else if (_tipo == TipoFerramenta.ParaImagem)
            {
                await ParaImagemAsync(_arquivo);
            }
            else if (_tipo == TipoFerramenta.ParaTexto)
            {
                await ParaTextoAsync(_arquivo);
            }
            else
            {
                await GerarUmArquivoAsync(_arquivo);
            }
        }
        catch (FormatException ex)
        {
            Mostrar(InfoBarSeverity.Error, "Confira o que foi informado", ex.Message);
        }
        catch (OperationCanceledException)
        {
            Mostrar(InfoBarSeverity.Informational, "Cancelado", "A operação foi interrompida e nada foi gravado.");
        }
        catch (ErroPdfException ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível concluir", ex.Message);
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível concluir", Dialogos.MensagemInesperada(ex));
        }
        finally
        {
            Ocupado(false);
        }
    }

    private async Task DividirAsync(ItemArquivo arquivo)
    {
        var entrada = arquivo.ParaCore();
        var porIntervalos = ModoDividir.SelectedIndex == 1;
        var intervalos = IntervalosDividir.Text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var porParte = 0;

        // Valida antes de pedir a pasta, para o erro aparecer logo.
        if (porIntervalos)
        {
            if (intervalos.Count == 0)
            {
                throw new FormatException("Informe pelo menos um intervalo, um por linha.");
            }

            foreach (var intervalo in intervalos)
            {
                IntervaloPaginas.Interpretar(intervalo, arquivo.Paginas);
            }
        }
        else
        {
            var valor = PaginasPorParte.Value;
            if (double.IsNaN(valor) || valor < 1 || valor != Math.Floor(valor))
            {
                throw new FormatException("Informe quantas páginas cada arquivo deve ter: um número inteiro, a partir de 1.");
            }

            porParte = (int)Math.Min(valor, arquivo.Paginas);
        }

        var pasta = await Dialogos.EscolherPastaAsync();
        if (pasta is null)
        {
            return;
        }

        IReadOnlyList<string> Executar(bool sobrescrever) => porIntervalos
            ? OrganizadorPdf.DividirPorIntervalos(entrada, intervalos, pasta, sobrescrever)
            : OrganizadorPdf.DividirACada(entrada, porParte, pasta, sobrescrever);

        Ocupado(true);
        IReadOnlyList<string> criados;
        try
        {
            criados = await Task.Run(() => Executar(sobrescrever: false));
        }
        catch (ArquivosExistentesException ex)
        {
            var substituir = await Dialogos.ConfirmarAsync(
                "Substituir arquivos existentes?",
                ex.Message + " Se continuar, eles serão substituídos pelas novas partes.",
                "Substituir",
                XamlRoot);
            if (!substituir)
            {
                Mostrar(InfoBarSeverity.Informational, "Nada foi gravado", "Escolha outra pasta para manter os arquivos que já existem.");
                return;
            }

            criados = await Task.Run(() => Executar(sobrescrever: true));
        }

        _ultimaSaida = criados[0];
        _resultados = criados;
        var resumo = criados.Count == 1 ? $"1 arquivo criado em {pasta}" : $"{criados.Count} arquivos criados em {pasta}";
        Mostrar(InfoBarSeverity.Success, "Arquivo dividido", ComAvisoDeProtecao(resumo, arquivo) + await Dialogos.LinhaDeAssinaturaAsync(arquivo.Caminho), mostrarAbrirPasta: true);
    }

    private void AoMudarModoComprimir(object sender, SelectionChangedEventArgs e)
    {
        if (TamanhoAlvo is not null)
        {
            TamanhoAlvo.Visibility = Visivel(ModoComprimir.SelectedIndex == 3);
        }
    }

    private void AoCancelar(object sender, RoutedEventArgs e)
    {
        BotaoCancelar.IsEnabled = false;
        _cancelamento?.Cancel();
    }

    private static string EmMb(long bytes) => Dialogos.EmMb(bytes);

    private (NivelCompressao Nivel, long? Alvo) LerCompressao()
    {
        switch (ModoComprimir.SelectedIndex)
        {
            case 0:
                return (NivelCompressao.Leve, null);
            case 2:
                return (NivelCompressao.Forte, null);
            case 3:
                var megas = TamanhoAlvo.Value;
                if (double.IsNaN(megas) || megas <= 0 || megas > 100_000)
                {
                    throw new FormatException("Informe o tamanho máximo em MB, por exemplo 5.");
                }

                return (NivelCompressao.Media, (long)(megas * 1024 * 1024));
            default:
                return (NivelCompressao.Media, null);
        }
    }

    private async Task ComprimirAsync(ItemArquivo arquivo)
    {
        var entrada = arquivo.ParaCore();
        var (nivel, alvo) = LerCompressao();

        var destino = await Dialogos.EscolherDestinoAsync(Path.GetFileNameWithoutExtension(arquivo.Caminho) + "_comprimido");
        if (destino is null)
        {
            return;
        }

        var cancelamento = IniciarCancelavel();
        var resultado = await Task.Run(() => alvo is null
            ? CompressorPdf.Comprimir(entrada, destino, nivel, cancelamento)
            : CompressorPdf.ComprimirAte(entrada, destino, alvo.Value, cancelamento));

        if (!resultado.Reduziu)
        {
            Mostrar(
                InfoBarSeverity.Informational,
                "Nada foi gravado",
                resultado.AtingiuAlvo
                    ? $"O arquivo já tem {EmMb(resultado.TamanhoOriginal)}, dentro do tamanho pedido."
                    : $"O arquivo já está no menor tamanho que esta compressão consegue ({EmMb(resultado.TamanhoOriginal)}).");
            return;
        }

        _ultimaSaida = destino;
        _resultados = [destino];
        var economia = 100 - (resultado.TamanhoFinal * 100 / resultado.TamanhoOriginal);
        var assinatura = await Dialogos.LinhaDeAssinaturaAsync(arquivo.Caminho);
        var resumo = $"{Path.GetFileName(destino)} · de {EmMb(resultado.TamanhoOriginal)} para {EmMb(resultado.TamanhoFinal)} ({economia}% menor)";
        if (!resultado.AtingiuAlvo)
        {
            Mostrar(
                InfoBarSeverity.Warning,
                "PDF criado, mas acima do tamanho pedido",
                ComAvisoDeProtecao(resumo + Environment.NewLine + "Este é o menor tamanho possível sem deixar o documento ilegível.", arquivo) + assinatura,
                mostrarAbrirPasta: true);
            return;
        }

        Mostrar(InfoBarSeverity.Success, "PDF criado", ComAvisoDeProtecao(resumo, arquivo) + assinatura, mostrarAbrirPasta: true);
    }

    private async Task RepararAsync(ItemArquivo arquivo)
    {
        var destino = await Dialogos.EscolherDestinoAsync(Path.GetFileNameWithoutExtension(arquivo.Caminho) + "_reparado");
        if (destino is null)
        {
            return;
        }

        // Um arquivo danificado pode só se revelar protegido agora: ao abrir, nem deu para saber.
        ResultadoReparo resultado;
        var tentouAntes = false;
        while (true)
        {
            var entrada = arquivo.ParaCore();
            var cancelamento = IniciarCancelavel();
            try
            {
                resultado = await Task.Run(() => ReparadorPdf.Reparar(entrada, destino, cancelamento));
                break;
            }
            catch (SenhaNecessariaException ex) when (!ex.SoRestricoes)
            {
                var senha = await Dialogos.PedirSenhaDeAberturaAsync(arquivo.Nome, tentouAntes, XamlRoot);
                if (senha is null)
                {
                    Mostrar(InfoBarSeverity.Informational, "Nada foi gravado", "O arquivo é protegido e a senha não foi informada.");
                    return;
                }

                arquivo.Senha = senha;
                tentouAntes = true;
            }
        }

        _ultimaSaida = destino;
        _resultados = [destino];
        var paginas = resultado.Paginas == 1 ? "1 página" : $"{resultado.Paginas} páginas";
        var assinatura = await Dialogos.LinhaDeAssinaturaAsync(arquivo.Caminho);
        Mostrar(
            InfoBarSeverity.Success,
            resultado.HaviaProblemas ? "PDF reparado" : "PDF regravado",
            (resultado.HaviaProblemas
                ? $"{Path.GetFileName(destino)} · {paginas}. Havia problemas na estrutura do arquivo e eles foram corrigidos. Confira se todas as páginas estão lá."
                : $"{Path.GetFileName(destino)} · {paginas}. Nenhum problema foi encontrado na estrutura; a cópia foi gravada mesmo assim.") + assinatura,
            mostrarAbrirPasta: true);
    }

    private async Task ParaImagemAsync(ItemArquivo arquivo)
    {
        var entrada = arquivo.ParaCore();
        var formato = FormatoDaImagem.SelectedIndex == 1 ? FormatoImagem.Jpg : FormatoImagem.Png;
        var resolucao = int.Parse((string)((ComboBoxItem)QualidadeDaImagem.SelectedItem).Tag);

        // Valida antes de pedir a pasta, para o erro aparecer logo.
        var paginas = string.IsNullOrWhiteSpace(PaginasDaImagem.Text)
            ? null
            : IntervaloPaginas.Interpretar(PaginasDaImagem.Text, arquivo.Paginas);

        var pasta = await Dialogos.EscolherPastaAsync();
        if (pasta is null)
        {
            return;
        }

        var cancelamento = IniciarCancelavel();
        IReadOnlyList<string> criados;
        try
        {
            criados = await Task.Run(() => ConversorPdf.ParaImagens(entrada, pasta, formato, resolucao, paginas, sobrescrever: false, cancelamento));
        }
        catch (ArquivosExistentesException ex)
        {
            var substituir = await Dialogos.ConfirmarAsync(
                "Substituir arquivos existentes?",
                ex.Message + " Se continuar, eles serão substituídos pelas novas imagens.",
                "Substituir",
                XamlRoot);
            if (!substituir)
            {
                Mostrar(InfoBarSeverity.Informational, "Nada foi gravado", "Escolha outra pasta para manter os arquivos que já existem.");
                return;
            }

            criados = await Task.Run(() => ConversorPdf.ParaImagens(entrada, pasta, formato, resolucao, paginas, sobrescrever: true, cancelamento));
        }

        _ultimaSaida = criados[0];
        var resumo = criados.Count == 1 ? $"1 imagem criada em {pasta}" : $"{criados.Count} imagens criadas em {pasta}";
        if (arquivo.Protegido)
        {
            resumo += Environment.NewLine + "O arquivo original é protegido; as imagens não têm senha nem restrições.";
        }

        Mostrar(InfoBarSeverity.Success, "Imagens criadas", resumo, mostrarAbrirPasta: true);
    }

    private async Task ParaTextoAsync(ItemArquivo arquivo)
    {
        var entrada = arquivo.ParaCore();
        var destino = await Dialogos.EscolherDestinoDeTextoAsync(Path.GetFileNameWithoutExtension(arquivo.Caminho));
        if (destino is null)
        {
            return;
        }

        var cancelamento = IniciarCancelavel();
        var resultado = await Task.Run(() => ConversorPdf.ParaTexto(entrada, destino, cancelamento));

        _ultimaSaida = destino;
        var resumo = Path.GetFileName(destino);
        if (arquivo.Protegido)
        {
            resumo += Environment.NewLine + "O arquivo original é protegido; o texto foi gravado sem senha e sem restrições.";
        }

        var semTexto = resultado.Paginas - resultado.PaginasComTexto;
        if (semTexto > 0)
        {
            Mostrar(
                InfoBarSeverity.Warning,
                "Texto extraído, mas não de todas as páginas",
                resumo + Environment.NewLine + (semTexto == 1
                    ? $"1 das {resultado.Paginas} páginas não tem texto: está em branco ou é uma imagem digitalizada."
                    : $"{semTexto} das {resultado.Paginas} páginas não têm texto: estão em branco ou são imagens digitalizadas."),
                mostrarAbrirPasta: true);
            return;
        }

        Mostrar(InfoBarSeverity.Success, "Texto extraído", resumo, mostrarAbrirPasta: true);
    }

    /// <summary>Aplica a ferramenta, com as opções da tela, a cada arquivo escolhido e grava tudo numa pasta.</summary>
    private async Task LoteAsync(IReadOnlyList<ItemArquivo> arquivos)
    {
        Func<ArquivoPdf, string, CancellationToken, FeitoNoLote> operacao;
        string sufixo;
        var extensao = ".pdf";
        switch (_tipo)
        {
            case TipoFerramenta.Comprimir:
            {
                var (nivel, alvo) = LerCompressao();
                operacao = (entrada, saida, cancelar) =>
                {
                    var feito = alvo is null
                        ? CompressorPdf.Comprimir(entrada, saida, nivel, cancelar)
                        : CompressorPdf.ComprimirAte(entrada, saida, alvo.Value, cancelar);
                    if (!feito.Reduziu)
                    {
                        return new FeitoNoLote(false, feito.AtingiuAlvo
                            ? "já está dentro do tamanho pedido; nada foi gravado."
                            : "já está no menor tamanho que esta compressão consegue; nada foi gravado.");
                    }

                    return new FeitoNoLote(true, feito.AtingiuAlvo ? "" : $"ficou com {EmMb(feito.TamanhoFinal)}, acima do tamanho pedido.");
                };
                sufixo = "_comprimido";
                break;
            }

            case TipoFerramenta.Reparar:
                operacao = (entrada, saida, cancelar) =>
                {
                    var feito = ReparadorPdf.Reparar(entrada, saida, cancelar);
                    return new FeitoNoLote(true, feito.HaviaProblemas
                        ? $"havia problemas na estrutura; ficou com {feito.Paginas} página(s). Confira se todas estão lá."
                        : "");
                };
                sufixo = "_reparado";
                break;

            case TipoFerramenta.ParaTexto:
                operacao = (entrada, saida, cancelar) =>
                {
                    var feito = ConversorPdf.ParaTexto(entrada, saida, cancelar);
                    var semTexto = feito.Paginas - feito.PaginasComTexto;
                    return new FeitoNoLote(true, semTexto > 0 ? $"{semTexto} de {feito.Paginas} página(s) sem texto (em branco ou digitalizadas)." : "");
                };
                sufixo = "";
                extensao = ".txt";
                break;

            default:
            {
                var montada = MontarOperacao(int.MaxValue, emLote: true);
                operacao = (entrada, saida, _) =>
                {
                    montada.Operacao(entrada, saida);
                    return new FeitoNoLote(true);
                };
                sufixo = montada.Sufixo;
                break;
            }
        }

        var pasta = await Dialogos.EscolherPastaAsync();
        if (pasta is null)
        {
            return;
        }

        var entradas = arquivos.Select(a => a.ParaCore()).ToList();
        var cancelamento = IniciarCancelavel();
        var progresso = new Progress<ProgressoDoLote>(p => TextoProgresso.Text = p.Feitos < p.Total ? $"{p.Feitos + 1} de {p.Total}: {p.Nome}" : "");
        ResultadoLote resultado;
        try
        {
            resultado = await Task.Run(() => LotePdf.Executar(entradas, pasta, sufixo, extensao, operacao, sobrescrever: false, progresso, cancelamento));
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

            resultado = await Task.Run(() => LotePdf.Executar(entradas, pasta, sufixo, extensao, operacao, sobrescrever: true, progresso, cancelamento));
        }

        var gravados = resultado.Gravados;
        var comProblema = resultado.Itens.Count(i => i.Problema is not null);
        _ultimaSaida = gravados.Count > 0 ? gravados[0].Saida : null;
        _resultados = extensao == ".pdf" && _tipo != TipoFerramenta.Proteger ? [.. gravados.Select(g => g.Saida!)] : [];

        var linhas = new List<string>
        {
            gravados.Count == 1
                ? $"1 de {arquivos.Count} arquivos gravado em {pasta}"
                : $"{gravados.Count} de {arquivos.Count} arquivos gravados em {pasta}",
        };
        const int limite = 6;
        // As falhas vêm primeiro e nenhuma fica sem nome; o limite vale para o texto de cada uma.
        var falhas = resultado.Itens.Where(i => i.Problema is not null).ToList();
        var avisos = resultado.Itens.Where(i => i.Problema is null && i.Detalhe.Length > 0).ToList();
        var observacoes = falhas.Select(i => $"{i.Nome}: {i.Problema}").Concat(avisos.Select(i => $"{i.Nome}: {i.Detalhe}")).ToList();
        linhas.AddRange(observacoes.Take(limite));
        if (observacoes.Count > limite)
        {
            var falhasOcultas = falhas.Skip(limite).Select(i => i.Nome).ToList();
            if (falhasOcultas.Count > 0)
            {
                linhas.Add("Também não foram feitos: " + string.Join(", ", falhasOcultas) + ".");
            }

            var avisosOcultos = observacoes.Count - limite - falhasOcultas.Count;
            if (avisosOcultos > 0)
            {
                linhas.Add($"… e mais {avisosOcultos} arquivo(s) com observação.");
            }
        }

        if (gravados.Count > 0)
        {
            var originais = arquivos.Where(a => gravados.Any(g => g.Entrada == a.Caminho)).ToList();
            if (_tipo == TipoFerramenta.Proteger)
            {
                linhas.Add("Todos receberam a mesma senha. Guarde-a em lugar seguro: o app não tem como recuperá-la.");
            }
            else if (_tipo != TipoFerramenta.Reparar && originais.Any(a => a.Protegido))
            {
                linhas.Add("Havia arquivo protegido; os novos arquivos foram gravados sem senha e sem restrições.");
            }

            if (extensao == ".pdf")
            {
                if ((await Dialogos.LinhaDeAssinaturaAsync([.. originais.Select(a => a.Caminho)])).Length > 0)
                {
                    linhas.Add("Havia arquivo com assinatura digital. Nos arquivos novos ela não vale; guarde os originais assinados.");
                }

                if (_tipo is TipoFerramenta.Numerar or TipoFerramenta.MarcaDagua or TipoFerramenta.CabecalhoRodape or TipoFerramenta.Carimbar or TipoFerramenta.Proteger
                    && await Task.Run(() => originais.Any(a => PdfA.Declarado(a.Caminho))))
                {
                    linhas.Add("Havia arquivo no padrão PDF/A (de arquivamento); o resultado dele pode não ser mais aceito como PDF/A.");
                }
            }
        }

        if (_tipo == TipoFerramenta.Proteger && gravados.Count > 0)
        {
            // As senhas não ficam na tela depois de usadas.
            foreach (var campo in (PasswordBox[])[SenhaParaAbrir, SenhaParaAbrirDeNovo, SenhaDoAutor, SenhaDoAutorDeNovo])
            {
                campo.Password = "";
            }
        }

        // Reparo que encontrou problemas pode ter perdido páginas: não passa por sucesso sem ressalva.
        var aConferir = _tipo == TipoFerramenta.Reparar && gravados.Any(g => g.Detalhe.Length > 0);
        var gravidade = gravados.Count > 0
            ? (resultado.Cancelado || comProblema > 0 || aConferir ? InfoBarSeverity.Warning : InfoBarSeverity.Success)
            : resultado.Cancelado || comProblema == 0 ? InfoBarSeverity.Informational : InfoBarSeverity.Error;
        Mostrar(
            gravidade,
            resultado.Cancelado ? "Lote interrompido"
                : gravados.Count == 0 ? "Nenhum arquivo foi gravado"
                : comProblema > 0 ? "Lote concluído, com pendências"
                : aConferir ? "Lote concluído; confira os reparados" : "Lote concluído",
            string.Join(Environment.NewLine, linhas),
            mostrarAbrirPasta: gravados.Count > 0);
    }

    /// <summary>Marca a tela como ocupada e mostra o botão Cancelar para a operação que vai começar.</summary>
    private CancellationToken IniciarCancelavel()
    {
        _cancelamento?.Dispose();
        _cancelamento = new CancellationTokenSource();
        Ocupado(true);
        BotaoCancelar.IsEnabled = true;
        BotaoCancelar.Visibility = Visibility.Visible;
        return _cancelamento.Token;
    }

    private async Task GerarUmArquivoAsync(ItemArquivo arquivo)
    {
        var entrada = arquivo.ParaCore();
        var (operacao, sufixo, paginasFinais, titulo) = MontarOperacao(arquivo.Paginas, emLote: false);
        var destino = await Dialogos.EscolherDestinoAsync(Path.GetFileNameWithoutExtension(arquivo.Caminho) + sufixo);
        if (destino is null)
        {
            return;
        }

        Ocupado(true);
        await Task.Run(() => operacao(entrada, destino));

        _ultimaSaida = destino;
        _resultados = _tipo == TipoFerramenta.Proteger ? [] : [destino];
        var resumo = $"{Path.GetFileName(destino)} · {(paginasFinais == 1 ? "1 página" : $"{paginasFinais} páginas")}";
        if (_tipo is TipoFerramenta.Numerar or TipoFerramenta.MarcaDagua or TipoFerramenta.CabecalhoRodape or TipoFerramenta.Carimbar or TipoFerramenta.Proteger
            && await Task.Run(() => PdfA.Declarado(arquivo.Caminho)))
        {
            resumo += Environment.NewLine + (_tipo == TipoFerramenta.Proteger
                ? "O arquivo original estava no padrão PDF/A (de arquivamento), que não admite senha: o resultado não será aceito como PDF/A."
                : "O arquivo original estava no padrão PDF/A (de arquivamento). Com o que foi escrito nas páginas, o resultado pode não ser mais aceito como PDF/A.");
        }

        // Vale para todas as ferramentas daqui: o arquivo é regravado, e a assinatura cobre os bytes originais.
        resumo += await Dialogos.LinhaDeAssinaturaAsync(arquivo.Caminho);

        if (_tipo == TipoFerramenta.Proteger)
        {
            // As senhas não ficam na tela depois de usadas.
            foreach (var campo in (PasswordBox[])[SenhaParaAbrir, SenhaParaAbrirDeNovo, SenhaDoAutor, SenhaDoAutorDeNovo])
            {
                campo.Password = "";
            }

            Mostrar(InfoBarSeverity.Success, titulo, resumo + Environment.NewLine + "Guarde a senha em lugar seguro: o app não tem como recuperá-la.", mostrarAbrirPasta: true);
            return;
        }

        Mostrar(InfoBarSeverity.Success, titulo, ComAvisoDeProtecao(resumo, arquivo), mostrarAbrirPasta: true);
    }

    /// <summary>
    /// Lê as opções da tela e devolve o que fazer com um arquivo. Em lote o total de páginas muda
    /// de arquivo para arquivo, então o que depende dele é conferido pelo núcleo, um a um.
    /// </summary>
    private (Action<ArquivoPdf, string> Operacao, string Sufixo, int PaginasFinais, string Titulo) MontarOperacao(int total, bool emLote)
    {
        Action<ArquivoPdf, string> operacao;
        string sufixo;
        int paginasFinais;
        var titulo = "PDF criado";
        switch (_tipo)
        {
            case TipoFerramenta.Extrair:
            {
                var paginas = IntervaloPaginas.Interpretar(CaixaPaginas.Text, total);
                operacao = (entrada, saida) => OrganizadorPdf.Extrair(entrada, paginas, saida);
                sufixo = "_paginas";
                paginasFinais = paginas.Count;
                break;
            }

            case TipoFerramenta.Excluir:
            {
                var paginas = IntervaloPaginas.Interpretar(CaixaPaginas.Text, total);
                var excluidas = paginas.Distinct().Count();
                if (excluidas >= total)
                {
                    throw new FormatException("Não é possível excluir todas as páginas do documento.");
                }

                operacao = (entrada, saida) => OrganizadorPdf.Excluir(entrada, paginas, saida);
                sufixo = "_sem_paginas";
                paginasFinais = total - excluidas;
                break;
            }

            case TipoFerramenta.Numerar:
            {
                var primeiro = PrimeiroNumero.Value;
                var aPartir = PrimeiraPaginaNumerada.Value;
                if (double.IsNaN(primeiro) || primeiro < 0 || primeiro > 999_999 || primeiro != Math.Floor(primeiro))
                {
                    throw new FormatException("Informe em que número a contagem começa: um número inteiro, de 0 a 999999.");
                }

                if (double.IsNaN(aPartir) || aPartir < 1 || aPartir > total || aPartir != Math.Floor(aPartir))
                {
                    throw new FormatException($"Informe a partir de qual página numerar: {(emLote ? "um número inteiro, a partir de 1" : $"de 1 a {total}")}.");
                }

                var opcoes = new OpcoesNumeracao(
                    (PosicaoNumero)PosicaoDoNumero.SelectedIndex,
                    (FormatoNumero)FormatoDoNumero.SelectedIndex,
                    (int)primeiro,
                    (int)aPartir,
                    double.Parse((string)((ComboBoxItem)LetraDoNumero.SelectedItem).Tag, System.Globalization.CultureInfo.InvariantCulture));
                operacao = (entrada, saida) => NumeradorPdf.Numerar(entrada, opcoes, saida);
                sufixo = "_numerado";
                paginasFinais = total;
                break;
            }

            case TipoFerramenta.MarcaDagua:
            {
                if (string.IsNullOrWhiteSpace(TextoDaMarca.Text))
                {
                    throw new FormatException("Escreva o texto da marca d'água.");
                }

                var opcoes = new OpcoesMarcaDagua(
                    TextoDaMarca.Text,
                    Diagonal: DirecaoDaMarca.SelectedIndex != 1,
                    Opacidade: NumeroDaOpcao(ForcaDaMarca),
                    Cor: CorDaMarca.SelectedIndex switch { 1 => CorMarca.Vermelho, 2 => CorMarca.Azul, 3 => CorMarca.Preto, _ => CorMarca.Cinza },
                    Tamanho: NumeroDaOpcao(TamanhoDaMarca));
                ConferirAntesDeSalvar(() => MarcaDaguaPdf.Validar(opcoes));
                operacao = (entrada, saida) => MarcaDaguaPdf.Aplicar(entrada, opcoes, saida);
                sufixo = "_marca";
                paginasFinais = total;
                break;
            }

            case TipoFerramenta.CabecalhoRodape:
            {
                TextBox[] campos = [CabecalhoEsquerda, CabecalhoCentro, CabecalhoDireita, RodapeEsquerda, RodapeCentro, RodapeDireita];
                if (campos.All(c => string.IsNullOrWhiteSpace(c.Text)))
                {
                    throw new FormatException("Escreva pelo menos um texto de cabeçalho ou de rodapé.");
                }

                var aPartir = PrimeiraPaginaComCabecalho.Value;
                if (double.IsNaN(aPartir) || aPartir < 1 || aPartir > total || aPartir != Math.Floor(aPartir))
                {
                    throw new FormatException($"Informe a partir de qual página escrever: {(emLote ? "um número inteiro, a partir de 1" : $"de 1 a {total}")}.");
                }

                var opcoes = new OpcoesCabecalhoRodape(
                    CabecalhoEsquerda.Text,
                    CabecalhoCentro.Text,
                    CabecalhoDireita.Text,
                    RodapeEsquerda.Text,
                    RodapeCentro.Text,
                    RodapeDireita.Text,
                    DateOnly.FromDateTime(DateTime.Today),
                    (int)aPartir,
                    NumeroDaOpcao(LetraDoCabecalho));
                ConferirAntesDeSalvar(() => CabecalhoRodapePdf.Validar(opcoes));
                operacao = (entrada, saida) => CabecalhoRodapePdf.Aplicar(entrada, opcoes, saida);
                sufixo = "_cabecalho";
                paginasFinais = total;
                break;
            }

            case TipoFerramenta.Carimbar:
            {
                var opcoes = new OpcoesCarimbo(
                    DizerDoCarimbo.Text ?? "",
                    SegundaLinhaDoCarimbo.Text,
                    CorDoCarimbo.SelectedIndex switch { 1 => CorMarca.Azul, 2 => CorMarca.Verde, 3 => CorMarca.Preto, _ => CorMarca.Vermelho },
                    PosicaoDoCarimbo.SelectedIndex is >= 0 and <= 6 ? (PosicaoCarimbo)PosicaoDoCarimbo.SelectedIndex : PosicaoCarimbo.SuperiorDireita,
                    PaginasDoCarimbo.SelectedIndex switch { 1 => PaginasCarimbo.Ultima, 2 => PaginasCarimbo.Todas, _ => PaginasCarimbo.Primeira },
                    NumeroDaOpcao(TamanhoDoCarimbo),
                    CarimboInclinado.IsChecked == true);
                ConferirAntesDeSalvar(() => CarimboPdf.Validar(opcoes));
                operacao = (entrada, saida) => CarimboPdf.Aplicar(entrada, opcoes, saida);
                sufixo = "_carimbado";
                paginasFinais = total;
                break;
            }

            case TipoFerramenta.Proteger:
            {
                if (SenhaParaAbrir.Password != SenhaParaAbrirDeNovo.Password)
                {
                    throw new FormatException("A senha para abrir e a repetição dela estão diferentes. Digite as duas de novo.");
                }

                var restringe = PodeImprimir.IsChecked != true || PodeCopiar.IsChecked != true || PodeAlterar.IsChecked != true;
                if (restringe && SenhaDoAutor.Password != SenhaDoAutorDeNovo.Password)
                {
                    throw new FormatException("A senha do autor e a repetição dela estão diferentes. Digite as duas de novo.");
                }

                var opcoes = new OpcoesProtecao(
                    SenhaParaAbrir.Password,
                    restringe ? SenhaDoAutor.Password : "",
                    PodeImprimir.IsChecked == true,
                    PodeCopiar.IsChecked == true,
                    PodeAlterar.IsChecked == true);
                ConferirAntesDeSalvar(() => ProtetorPdf.Validar(opcoes));
                operacao = (entrada, saida) => ProtetorPdf.Proteger(entrada, opcoes, saida);
                sufixo = "_protegido";
                paginasFinais = total;
                titulo = opcoes.SenhaParaAbrir.Length > 0 ? "PDF protegido com senha" : "PDF protegido com restrições";
                break;
            }

            case TipoFerramenta.Reordenar:
            {
                var ordem = _ordem.Select(p => p.Numero).ToList();
                operacao = (entrada, saida) => OrganizadorPdf.Reordenar(entrada, ordem, saida);
                sufixo = "_reordenado";
                paginasFinais = total;
                break;
            }

            default:
            {
                if (emLote && !string.IsNullOrWhiteSpace(CaixaPaginas.Text))
                {
                    throw new FormatException("Com vários arquivos, o giro vale para o documento inteiro. Deixe o campo de páginas em branco.");
                }

                var paginas = string.IsNullOrWhiteSpace(CaixaPaginas.Text)
                    ? null
                    : IntervaloPaginas.Interpretar(CaixaPaginas.Text, total);
                var graus = int.Parse((string)((ComboBoxItem)ComboGiro.SelectedItem).Tag);
                operacao = (entrada, saida) => OrganizadorPdf.Girar(entrada, paginas, graus, saida);
                sufixo = "_girado";
                paginasFinais = total;
                break;
            }
        }

        return (operacao, sufixo, paginasFinais, titulo);
    }

    /// <summary>
    /// Roda a conferência do núcleo antes de perguntar onde salvar, para um texto que não pode ser
    /// escrito aparecer como "confira o que foi informado", e não depois de escolhido o destino.
    /// </summary>
    private static void ConferirAntesDeSalvar(Action conferir)
    {
        try
        {
            conferir();
        }
        catch (ErroPdfException ex)
        {
            throw new FormatException(ex.Message);
        }
    }

    private void AoEscolherDizer(object sender, RoutedEventArgs e) => DizerDoCarimbo.Text = ((MenuFlyoutItem)sender).Text;

    private void AoPorDataNoCarimbo(object sender, RoutedEventArgs e) =>
        SegundaLinhaDoCarimbo.Text = DateTime.Today.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private void AoMudarPermissao(object sender, RoutedEventArgs e)
    {
        // A senha do autor só faz sentido (e só aparece) quando alguma permissão é negada.
        if (GradeSenhaDoAutor is not null && PodeImprimir is not null && PodeCopiar is not null && PodeAlterar is not null)
        {
            var restringe = PodeImprimir.IsChecked != true || PodeCopiar.IsChecked != true || PodeAlterar.IsChecked != true;
            GradeSenhaDoAutor.Visibility = restringe ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>O número guardado na opção escolhida de uma lista (a primeira, se nada estiver escolhido).</summary>
    private static double NumeroDaOpcao(ComboBox lista)
    {
        var opcao = (ComboBoxItem)(lista.SelectedItem ?? lista.Items[0]);
        return double.Parse((string)opcao.Tag, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ComAvisoDeProtecao(string resumo, ItemArquivo arquivo) =>
        arquivo.Protegido ? resumo + Environment.NewLine + Dialogos.AvisoSemProtecao : resumo;

    private void AoAbrirPasta(object sender, RoutedEventArgs e)
    {
        if (_ultimaSaida is not null)
        {
            Dialogos.MostrarNoExplorador(_ultimaSaida);
        }
    }

    private void Ocupado(bool ocupado)
    {
        _ocupado = ocupado;
        Progresso.IsActive = ocupado;
        if (!ocupado)
        {
            BotaoCancelar.Visibility = Visibility.Collapsed;
            TextoProgresso.Text = "";
        }

        BotaoVoltar.IsEnabled = !ocupado;
        BotaoEscolher.IsEnabled = !ocupado;
        ListaPaginas.CanReorderItems = !ocupado;
        BotaoExecutar.IsEnabled = !ocupado && _arquivo is not null;
        AtualizarBotoesDeOrdem();
    }

    private void Mostrar(InfoBarSeverity gravidade, string titulo, string mensagem, bool mostrarAbrirPasta = false)
    {
        Aviso.Severity = gravidade;
        Aviso.Title = titulo;
        Aviso.Message = mensagem;
        BotaoAbrirPasta.Visibility = mostrarAbrirPasta ? Visibility.Visible : Visibility.Collapsed;

        // Encadeamento: o que acabou de ser gravado pode seguir para outra ferramenta.
        var destinos = mostrarAbrirPasta && _resultados.Count > 0
            ? Ferramenta.DeUmArquivo().Where(f => f.Tipo != _tipo && (_resultados.Count == 1 || Ferramenta.AceitaVarios(f.Tipo))).ToList()
            : [];
        BotaoContinuar.Visibility = Visivel(destinos.Count > 0);
        if (destinos.Count > 0)
        {
            var menu = new MenuFlyout();
            var arquivos = _resultados;
            foreach (var (nome, tipo) in destinos)
            {
                var item = new MenuFlyoutItem { Text = nome };
                item.Click += (_, _) =>
                {
                    if (!_ocupado && Frame.Navigate(typeof(UmArquivoPage), new PedidoDeFerramenta(tipo, arquivos)) && Frame.BackStack.Count > 1)
                    {
                        // Esta tela voltaria vazia; o Voltar da próxima vai direto à tela inicial.
                        Frame.BackStack.RemoveAt(Frame.BackStack.Count - 1);
                    }
                };
                menu.Items.Add(item);
            }

            BotaoContinuar.Content = _resultados.Count == 1 ? "Usar o resultado em outra ferramenta" : $"Usar os {_resultados.Count} resultados em outra ferramenta";
            BotaoContinuar.Flyout = menu;
        }
        Aviso.IsOpen = true;
    }
}

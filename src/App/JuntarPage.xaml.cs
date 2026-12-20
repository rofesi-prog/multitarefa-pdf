using System.Collections.ObjectModel;
using MultitarefaPdf.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MultitarefaPdf_App;

/// <summary>Ferramenta Juntar PDF: escolher arquivos, ordenar e salvar um único PDF.</summary>
public sealed partial class JuntarPage : Page
{
    private readonly ObservableCollection<ItemArquivo> _arquivos = [];
    private string? _ultimaSaida;

    /// <summary>Verdadeiro enquanto arquivos são carregados ou o PDF é gravado; a tela não aceita outra ação.</summary>
    private bool _ocupado;

    /// <summary>PDFs vindos de outra ferramenta, carregados quando a tela fica pronta (a senha é pedida num diálogo).</summary>
    private IReadOnlyList<string>? _aCarregar;

    public JuntarPage()
    {
        InitializeComponent();
        Ferramenta.DaTela(typeof(JuntarPage))?.PreencherCabecalho(Selo, IconeDoSelo, DescricaoDaFerramenta);
        ListaArquivos.ItemsSource = _arquivos;
        _arquivos.CollectionChanged += (_, _) => AtualizarEstado();
        AtualizarEstado();
        Loaded += AoCarregarATela;
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _aCarregar = e.NavigationMode == Microsoft.UI.Xaml.Navigation.NavigationMode.New && e.Parameter is IReadOnlyList<string> { Count: > 0 } arquivos
            ? arquivos
            : null;
    }

    private async void AoCarregarATela(object sender, RoutedEventArgs e)
    {
        var caminhos = _aCarregar;
        _aCarregar = null;
        if (caminhos is null)
        {
            return;
        }

        try
        {
            await AdicionarAsync(caminhos);
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível adicionar", Dialogos.MensagemInesperada(ex));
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
            await AdicionarAsync(await Dialogos.EscolherPdfsAsync());
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível adicionar", Dialogos.MensagemInesperada(ex));
        }
    }

    private void AoArrastarSobre(object sender, DragEventArgs e)
    {
        if (!_ocupado && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Adicionar à lista";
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

        Ocupado(true);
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
                    var item = await Dialogos.CarregarAsync(caminho, XamlRoot);
                    if (item is null)
                    {
                        recusados.Add($"{Path.GetFileName(caminho)}: protegido por senha, não adicionado.");
                    }
                    else
                    {
                        _arquivos.Add(item);
                    }
                }
                catch (ErroPdfException ex)
                {
                    recusados.Add(ex.Message);
                }
            }
        }
        finally
        {
            Ocupado(false);
        }

        if (recusados.Count > 0)
        {
            Mostrar(InfoBarSeverity.Warning, "Alguns arquivos não foram adicionados", Dialogos.ResumoDeRecusados(recusados));
        }
    }

    // Ordem da lista --------------------------------------------------------------

    private void AoMudarSelecao(object sender, SelectionChangedEventArgs e) => AtualizarEstado();

    private void AoSubir(object sender, RoutedEventArgs e) => Mover(-1);

    private void AoDescer(object sender, RoutedEventArgs e) => Mover(1);

    private void Mover(int deslocamento)
    {
        var indice = ListaArquivos.SelectedIndex;
        var destino = indice + deslocamento;
        if (_ocupado || indice < 0 || destino < 0 || destino >= _arquivos.Count)
        {
            return;
        }

        _arquivos.Move(indice, destino);
        ListaArquivos.SelectedIndex = destino;
        ListaArquivos.ScrollIntoView(_arquivos[destino]);
    }

    private void AoRemover(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && ListaArquivos.SelectedItem is ItemArquivo item)
        {
            _arquivos.Remove(item);
        }
    }

    // Juntar ------------------------------------------------------------------------

    private async void AoJuntar(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _arquivos.Count < 2)
        {
            return;
        }

        try
        {
            var mudou = _arquivos.FirstOrDefault(a => a.MudouNoDisco());
            if (mudou is not null)
            {
                Mostrar(
                    InfoBarSeverity.Warning,
                    "Um arquivo mudou depois de adicionado",
                    $"“{mudou.Nome}” foi alterado, movido ou apagado. Remova-o da lista e adicione de novo.");
                return;
            }

            var saida = await Dialogos.EscolherDestinoAsync(Path.GetFileNameWithoutExtension(_arquivos[0].Caminho) + "_junto");
            if (saida is null)
            {
                return;
            }

            // Fotografia da lista: o que for gravado e o que a mensagem disser vêm dos mesmos itens.
            var itens = _arquivos.ToList();
            var entradas = itens.Select(a => a.ParaCore()).ToList();

            Ocupado(true);
            await Task.Run(() => OrganizadorPdf.Juntar(entradas, saida));
            _ultimaSaida = saida;
            var resumo = $"{Path.GetFileName(saida)} · {itens.Sum(a => a.Paginas)} páginas · {Dialogos.EmMb(new FileInfo(saida).Length)}";
            if (itens.Any(a => a.Protegido))
            {
                resumo += Environment.NewLine + "Havia arquivo protegido na lista; o novo arquivo foi gravado sem senha e sem restrições.";
            }

            if ((await Dialogos.LinhaDeAssinaturaAsync([.. itens.Select(a => a.Caminho)])).Length > 0)
            {
                resumo += Environment.NewLine + "Havia arquivo com assinatura digital na lista. No arquivo novo ela não vale; guarde os originais assinados.";
            }

            Mostrar(InfoBarSeverity.Success, "PDF criado", resumo, mostrarAbrirPasta: true);
        }
        catch (ErroPdfException ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível juntar", ex.Message);
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível juntar", Dialogos.MensagemInesperada(ex));
        }
        finally
        {
            Ocupado(false);
        }
    }

    private void AoAbrirPasta(object sender, RoutedEventArgs e)
    {
        if (_ultimaSaida is not null)
        {
            Dialogos.MostrarNoExplorador(_ultimaSaida);
        }
    }

    // Estado da tela ------------------------------------------------------------------

    private void Ocupado(bool ocupado)
    {
        _ocupado = ocupado;
        Progresso.IsActive = ocupado;
        AtualizarEstado();
    }

    private void AtualizarEstado()
    {
        var indice = ListaArquivos.SelectedIndex;
        TextoVazio.Visibility = _arquivos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BotaoVoltar.IsEnabled = !_ocupado;
        BotaoAdicionar.IsEnabled = !_ocupado;
        ListaArquivos.CanReorderItems = !_ocupado;
        BotaoSubir.IsEnabled = !_ocupado && indice > 0;
        BotaoDescer.IsEnabled = !_ocupado && indice >= 0 && indice < _arquivos.Count - 1;
        BotaoRemover.IsEnabled = !_ocupado && indice >= 0;
        BotaoJuntar.IsEnabled = !_ocupado && _arquivos.Count >= 2;
        TextoResumo.Text = _arquivos.Count switch
        {
            0 => "",
            1 => "Adicione pelo menos mais um arquivo.",
            _ => $"{_arquivos.Count} arquivos, {_arquivos.Sum(a => a.Paginas)} páginas no total.",
        };
    }

    private void Mostrar(InfoBarSeverity gravidade, string titulo, string mensagem, bool mostrarAbrirPasta = false)
    {
        Aviso.Severity = gravidade;
        Aviso.Title = titulo;
        Aviso.Message = mensagem;
        BotaoAbrirPasta.Visibility = mostrarAbrirPasta ? Visibility.Visible : Visibility.Collapsed;
        Aviso.IsOpen = true;
    }
}

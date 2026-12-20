using System.Collections.ObjectModel;
using MultitarefaPdf.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MultitarefaPdf_App;

/// <summary>Uma imagem escolhida pelo usuário, já aberta uma vez para conferir que é legível.</summary>
public sealed class ItemImagem
{
    public required string Caminho { get; init; }

    public required int Largura { get; init; }

    public required int Altura { get; init; }

    /// <summary>Tamanho e data do arquivo quando foi carregado, para notar se ele mudou depois.</summary>
    public required long Tamanho { get; init; }

    public required DateTime Modificado { get; init; }

    public string Nome => Path.GetFileName(Caminho);

    public string Pasta => Path.GetDirectoryName(Caminho) ?? "";

    public string Detalhe => $"{Largura} × {Altura}";

    public bool MudouNoDisco()
    {
        try
        {
            var info = new FileInfo(Caminho);
            return !info.Exists || info.Length != Tamanho || info.LastWriteTimeUtc != Modificado;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>É o que o leitor de tela anuncia para o item na lista.</summary>
    public override string ToString() => $"{Nome}, {Largura} por {Altura} pontos";
}

/// <summary>Ferramenta Imagem em PDF: escolher imagens, ordenar e salvar um PDF com uma por página.</summary>
public sealed partial class ImagensPage : Page
{
    private readonly ObservableCollection<ItemImagem> _imagens = [];
    private string? _ultimaSaida;

    /// <summary>Verdadeiro enquanto imagens são carregadas ou o PDF é gravado; a tela não aceita outra ação.</summary>
    private bool _ocupado;

    public ImagensPage()
    {
        InitializeComponent();
        Ferramenta.DaTela(typeof(ImagensPage))?.PreencherCabecalho(Selo, IconeDoSelo, DescricaoDaFerramenta);
        ListaImagens.ItemsSource = _imagens;
        _imagens.CollectionChanged += (_, _) => AtualizarEstado();
        AtualizarEstado();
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
            await AdicionarAsync(await Dialogos.EscolherImagensAsync());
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
                if (!ImagemParaPdf.Aceita(caminho))
                {
                    recusados.Add($"{Path.GetFileName(caminho)}: não é uma imagem JPG, PNG ou BMP.");
                    continue;
                }

                try
                {
                    var (info, dados) = await Task.Run(() => (ImagemParaPdf.Inspecionar(caminho), new FileInfo(caminho)));
                    _imagens.Add(new ItemImagem
                    {
                        Caminho = caminho,
                        Largura = info.Largura,
                        Altura = info.Altura,
                        Tamanho = dados.Length,
                        Modificado = dados.LastWriteTimeUtc,
                    });
                }
                catch (ErroPdfException ex)
                {
                    recusados.Add(ex.Message);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    recusados.Add($"{Path.GetFileName(caminho)}: {ex.Message}");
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
        var indice = ListaImagens.SelectedIndex;
        var destino = indice + deslocamento;
        if (_ocupado || indice < 0 || destino < 0 || destino >= _imagens.Count)
        {
            return;
        }

        _imagens.Move(indice, destino);
        ListaImagens.SelectedIndex = destino;
        ListaImagens.ScrollIntoView(_imagens[destino]);
    }

    private void AoRemover(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && ListaImagens.SelectedItem is ItemImagem item)
        {
            _imagens.Remove(item);
        }
    }

    private void AoMudarTamanho(object sender, SelectionChangedEventArgs e) => AtualizarEstado();

    // Criar o PDF -------------------------------------------------------------------

    private async void AoCriar(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _imagens.Count == 0)
        {
            return;
        }

        try
        {
            var mudou = _imagens.FirstOrDefault(a => a.MudouNoDisco());
            if (mudou is not null)
            {
                Mostrar(
                    InfoBarSeverity.Warning,
                    "Uma imagem mudou depois de adicionada",
                    $"“{mudou.Nome}” foi alterada, movida ou apagada. Remova-a da lista e adicione de novo.");
                return;
            }

            var opcoes = new OpcoesImagemParaPdf(
                ComboTamanho.SelectedIndex switch { 1 => TamanhoPagina.Carta, 2 => TamanhoPagina.DaImagem, _ => TamanhoPagina.A4 },
                ComboOrientacao.SelectedIndex switch { 1 => OrientacaoPagina.Retrato, 2 => OrientacaoPagina.Paisagem, _ => OrientacaoPagina.Automatica },
                double.Parse((string)((ComboBoxItem)ComboMargem.SelectedItem).Tag, System.Globalization.CultureInfo.InvariantCulture));

            var saida = await Dialogos.EscolherDestinoAsync(Path.GetFileNameWithoutExtension(_imagens[0].Caminho));
            if (saida is null)
            {
                return;
            }

            // Fotografia da lista: o que for gravado e o que a mensagem disser vêm dos mesmos itens.
            var caminhos = _imagens.Select(i => i.Caminho).ToList();

            Ocupado(true);
            await Task.Run(() => ImagemParaPdf.Converter(caminhos, opcoes, saida));
            _ultimaSaida = saida;
            var paginas = caminhos.Count == 1 ? "1 página" : $"{caminhos.Count} páginas";
            Mostrar(InfoBarSeverity.Success, "PDF criado", $"{Path.GetFileName(saida)} · {paginas} · {Dialogos.EmMb(new FileInfo(saida).Length)}", mostrarAbrirPasta: true);
        }
        catch (ErroPdfException ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível criar o PDF", ex.Message);
        }
        catch (Exception ex)
        {
            Mostrar(InfoBarSeverity.Error, "Não foi possível criar o PDF", Dialogos.MensagemInesperada(ex));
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
        if (ComboOrientacao is null || ComboMargem is null || ListaImagens is null)
        {
            return;
        }

        var indice = ListaImagens.SelectedIndex;
        var doTamanhoDaImagem = ComboTamanho.SelectedIndex == 2;
        TextoVazio.Visibility = _imagens.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BotaoVoltar.IsEnabled = !_ocupado;
        BotaoAdicionar.IsEnabled = !_ocupado;
        ListaImagens.CanReorderItems = !_ocupado;
        BotaoSubir.IsEnabled = !_ocupado && indice > 0;
        BotaoDescer.IsEnabled = !_ocupado && indice >= 0 && indice < _imagens.Count - 1;
        BotaoRemover.IsEnabled = !_ocupado && indice >= 0;
        ComboTamanho.IsEnabled = !_ocupado;
        ComboOrientacao.IsEnabled = !_ocupado && !doTamanhoDaImagem;
        ComboMargem.IsEnabled = !_ocupado && !doTamanhoDaImagem;
        BotaoCriar.IsEnabled = !_ocupado && _imagens.Count >= 1;
        TextoResumo.Text = _imagens.Count switch
        {
            0 => "",
            1 => "1 imagem: o PDF terá 1 página.",
            _ => $"{_imagens.Count} imagens: o PDF terá {_imagens.Count} páginas.",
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

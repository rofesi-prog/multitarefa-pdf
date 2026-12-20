using System.Diagnostics;
using MultitarefaPdf.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace MultitarefaPdf_App;

/// <summary>Um arquivo PDF escolhido pelo usuário, já aberto uma vez para contar as páginas.</summary>
public sealed class ItemArquivo
{
    public required string Caminho { get; init; }

    public string? Senha { get; set; }

    public int Paginas { get; set; }

    /// <summary>O arquivo tem senha ou restrições; o que for gerado a partir dele sai sem elas.</summary>
    public bool Protegido { get; set; }

    /// <summary>Tamanho e data do arquivo quando foi carregado, para notar se ele mudou depois.</summary>
    public long Tamanho { get; set; }

    public DateTime Modificado { get; set; }

    public string Nome => Path.GetFileName(Caminho);

    public string Pasta => Path.GetDirectoryName(Caminho) ?? "";

    public string Detalhe => Paginas == 0
        ? (Protegido ? "tem restrições do autor, que o reparo mantém" : "não foi possível ler; o arquivo parece danificado")
        : (Paginas == 1 ? "1 página" : $"{Paginas} páginas") + (Protegido ? " · protegido" : "");

    public ArquivoPdf ParaCore() => new(Caminho, Senha);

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
    public override string ToString() => $"{Nome}, {Detalhe}";
}

/// <summary>Seletores de arquivo e diálogos usados por todas as ferramentas.</summary>
public static class Dialogos
{
    public const string AvisoDeAssinatura = "O arquivo original tinha assinatura digital. No arquivo novo ela deixa de ser válida; guarde o original assinado.";

    /// <summary>Linha a acrescentar ao resumo quando algum dos originais era assinado (vazia se nenhum era).</summary>
    public static async Task<string> LinhaDeAssinaturaAsync(params string[] caminhos)
    {
        var assinado = await Task.Run(() => caminhos.Any(c =>
        {
            try
            {
                return AssinaturaDigital.Presente(c);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }));
        return assinado ? Environment.NewLine + AvisoDeAssinatura : "";
    }

    public const string AvisoSemProtecao = "O arquivo original é protegido; o novo arquivo foi gravado sem senha e sem restrições.";

    // Seletores do Windows App SDK (Microsoft.Windows.Storage.Pickers): recebem a janela direto e devolvem só o caminho.
    private static Microsoft.UI.WindowId Janela => App.JanelaPrincipal!.AppWindow.Id;

    public static async Task<IReadOnlyList<string>> EscolherPdfsAsync()
    {
        var escolhidos = await NovoSeletorDePdf().PickMultipleFilesAsync();
        return escolhidos.Select(a => a.Path).ToList();
    }

    public static async Task<IReadOnlyList<string>> EscolherImagensAsync()
    {
        var seletor = new FileOpenPicker(Janela) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var extensao in ImagemParaPdf.Extensoes)
        {
            seletor.FileTypeFilter.Add(extensao);
        }

        var escolhidos = await seletor.PickMultipleFilesAsync();
        return escolhidos.Select(a => a.Path).ToList();
    }

    public static async Task<IReadOnlyList<string>> EscolherArquivosDoOfficeAsync()
    {
        var seletor = new FileOpenPicker(Janela) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var extensao in OfficeParaPdf.Extensoes)
        {
            seletor.FileTypeFilter.Add(extensao);
        }

        var escolhidos = await seletor.PickMultipleFilesAsync();
        return escolhidos.Select(a => a.Path).ToList();
    }

    public static async Task<string?> EscolherPdfAsync()
    {
        return (await NovoSeletorDePdf().PickSingleFileAsync())?.Path;
    }

    public static async Task<string?> EscolherDestinoAsync(string nomeSugerido)
    {
        var seletor = new FileSavePicker(Janela)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = nomeSugerido,
            DefaultFileExtension = ".pdf",
        };
        seletor.FileTypeChoices.Add("Documento PDF", [".pdf"]);
        return (await seletor.PickSaveFileAsync())?.Path;
    }

    public static async Task<string?> EscolherDestinoDeTextoAsync(string nomeSugerido)
    {
        var seletor = new FileSavePicker(Janela)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = nomeSugerido,
            DefaultFileExtension = ".txt",
        };
        seletor.FileTypeChoices.Add("Arquivo de texto", [".txt"]);
        return (await seletor.PickSaveFileAsync())?.Path;
    }

    public static async Task<string?> EscolherPastaAsync()
    {
        var seletor = new FolderPicker(Janela) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        return (await seletor.PickSingleFolderAsync())?.Path;
    }

    /// <summary>
    /// Abre o PDF para contar as páginas. Se ele exigir senha, pede ao usuário até
    /// acertar ou desistir. Devolve nulo se o usuário desistir.
    /// </summary>
    /// <exception cref="ErroPdfException">O arquivo não pôde ser lido.</exception>
    /// <param name="aceitarDanificado">
    /// Para a ferramenta Reparar: um arquivo ilegível é aceito mesmo assim, com zero páginas.
    /// </param>
    public static async Task<ItemArquivo?> CarregarAsync(string caminho, XamlRoot raiz, bool aceitarDanificado = false)
    {
        var item = new ItemArquivo { Caminho = caminho };
        var tentouAntes = false;
        while (true)
        {
            try
            {
                var arquivo = item.ParaCore();
                var (info, tamanho, modificado) = await Task.Run(() =>
                {
                    var dados = new FileInfo(caminho);
                    var antes = (dados.Exists ? dados.Length : 0, dados.Exists ? dados.LastWriteTimeUtc : default);
                    return (OrganizadorPdf.Inspecionar(arquivo), antes.Item1, antes.Item2);
                });
                item.Paginas = info.Paginas;
                item.Protegido = info.Protegido;
                item.Tamanho = tamanho;
                item.Modificado = modificado;
                return item;
            }
            catch (ErroPdfException ex) when (aceitarDanificado && ex is not SenhaNecessariaException { SoRestricoes: false } && File.Exists(caminho))
            {
                // O reparo mantém as restrições do autor, então não precisa da senha dele.
                var dados = new FileInfo(caminho);
                item.Protegido = ex is SenhaNecessariaException;
                item.Paginas = 0;
                item.Tamanho = dados.Length;
                item.Modificado = dados.LastWriteTimeUtc;
                return item;
            }
            catch (SenhaNecessariaException ex)
            {
                var senha = await PedirSenhaAsync(item.Nome, tentouAntes, ex.SoRestricoes, raiz);
                if (senha is null)
                {
                    return null;
                }

                item.Senha = senha;
                tentouAntes = true;
            }
        }
    }

    /// <summary>Pergunta sim ou não. Devolve verdadeiro se o usuário confirmar.</summary>
    public static async Task<bool> ConfirmarAsync(string titulo, string mensagem, string botaoSim, XamlRoot raiz)
    {
        var dialogo = new ContentDialog
        {
            XamlRoot = raiz,
            RequestedTheme = Aparencia.TemaAtual,
            Title = titulo,
            Content = new TextBlock { Text = mensagem, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = botaoSim,
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
        };

        return await dialogo.ShowAsync() == ContentDialogResult.Primary;
    }

    public static void MostrarNoExplorador(string caminho)
    {
        try
        {
            if (File.Exists(caminho))
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select," + caminho } });
            }
            else if (Directory.Exists(caminho))
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { caminho } });
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // Não conseguir abrir o Explorador não é motivo para incomodar o usuário.
        }
    }

    /// <summary>Mensagem para erros que nenhuma tela previu. O app continua aberto.</summary>
    /// <summary>Tamanho de arquivo para mostrar ao usuário: em KB abaixo de 1 MB.</summary>
    public static string EmMb(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / 1024.0 / 1024.0:0.##} MB"
        : $"{Math.Max(1, bytes / 1024)} KB";

    /// <summary>Junta os motivos de recusa num texto curto, para o aviso não tomar a tela inteira.</summary>
    public static string ResumoDeRecusados(IReadOnlyList<string> recusados)
    {
        const int limite = 5;
        var linhas = recusados.Take(limite).ToList();
        if (recusados.Count > limite)
        {
            var resto = recusados.Count - limite;
            linhas.Add(resto == 1 ? "… e mais 1 arquivo não adicionado." : $"… e mais {resto} arquivos não adicionados.");
        }

        return string.Join(Environment.NewLine, linhas);
    }

    public static string MensagemInesperada(Exception ex) =>
        $"Aconteceu um erro que o app não previu. Nenhum arquivo original foi alterado. Detalhe: {ex.Message}";

    private static FileOpenPicker NovoSeletorDePdf()
    {
        var seletor = new FileOpenPicker(Janela) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        seletor.FileTypeFilter.Add(".pdf");
        return seletor;
    }

    /// <summary>Pede a senha de abertura de um arquivo que só se revelou protegido durante a operação.</summary>
    public static Task<string?> PedirSenhaDeAberturaAsync(string nomeArquivo, bool senhaErrada, XamlRoot raiz) =>
        PedirSenhaAsync(nomeArquivo, senhaErrada, soRestricoes: false, raiz);

    private static async Task<string?> PedirSenhaAsync(string nomeArquivo, bool senhaErrada, bool soRestricoes, XamlRoot raiz)
    {
        var caixa = new PasswordBox { Header = "Senha", PlaceholderText = "Senha do arquivo" };
        var conteudo = new StackPanel { Spacing = 8 };
        conteudo.Children.Add(new TextBlock
        {
            Text = (senhaErrada, soRestricoes) switch
            {
                (true, true) => $"Essa não é a senha do autor de “{nomeArquivo}”. A senha que só abre o arquivo não serve aqui.",
                (true, false) => $"A senha não confere. Digite a senha de “{nomeArquivo}”.",
                (false, true) => $"“{nomeArquivo}” tem restrições definidas pelo autor (impressão, cópia ou alteração). "
                    + "O arquivo que este app grava sai sem essas restrições, por isso é preciso a senha do autor.",
                _ => $"“{nomeArquivo}” está protegido. Digite a senha para abrir.",
            },
            TextWrapping = TextWrapping.Wrap,
        });
        conteudo.Children.Add(caixa);

        var dialogo = new ContentDialog
        {
            XamlRoot = raiz,
            RequestedTheme = Aparencia.TemaAtual,
            Title = "Arquivo protegido por senha",
            Content = conteudo,
            PrimaryButtonText = "Abrir",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        caixa.PasswordChanged += (_, _) => dialogo.IsPrimaryButtonEnabled = caixa.Password.Length > 0;

        var resposta = await dialogo.ShowAsync();
        return resposta == ContentDialogResult.Primary && caixa.Password.Length > 0 ? caixa.Password : null;
    }
}

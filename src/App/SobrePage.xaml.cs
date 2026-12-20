using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel;

namespace MultitarefaPdf_App;

/// <summary>Um programa ou biblioteca de terceiros que acompanha o app.</summary>
public sealed record Componente(string Nome, string Uso, string Licenca, Uri Site)
{
    public string Resumo => $"{Nome}. {Uso}. {Licenca}";

    public string NomeDoLink => $"Site do {Nome}";
}

/// <summary>Tela "Sobre": versão, licença do app e avisos de terceiros.</summary>
public sealed partial class SobrePage : Page
{
    /// <summary>Endereço público do código-fonte. Enquanto estiver vazio, a linha não aparece.</summary>
    private const string EnderecoCodigoFonte = "https://github.com/rofesi-prog/multitarefa-pdf";

    private static readonly Componente[] Componentes =
    [
        new("Ghostscript 10.08.1", "Usado para comprimir PDF e converter PDF em imagem e em texto", "Licença: AGPL-3.0 · Artifex Software, Inc.", new Uri("https://ghostscript.com")),
        new("QPDF 12.4.3", "Usado para reparar e proteger PDF e para abrir PDFs com senha", "Licença: Apache License 2.0 · Jay Berkenbilt e colaboradores", new Uri("https://qpdf.org")),
        new("PDFsharp 6.5.1", "Usado para juntar, dividir, organizar e girar páginas, numerar, marca d'água, cabeçalho e rodapé, carimbo, imagem em PDF e proteger", "Licença: AGPL-3.0", new Uri("https://docs.pdfsharp.net")),
        new("Windows App SDK 2.7.2", "Interface do app", "Termos de Licença de Software da Microsoft", new Uri("https://github.com/microsoft/windowsappsdk")),
    ];

    public SobrePage()
    {
        InitializeComponent();
        TextoVersao.Text = $"Versão {LerVersao()}";
        ListaComponentes.ItemsSource = Componentes;
        LinkPrivacidade.NavigateUri = new Uri(EnderecoCodigoFonte + "/blob/main/PRIVACIDADE.md");

        if (Uri.TryCreate(EnderecoCodigoFonte, UriKind.Absolute, out var endereco))
        {
            LinkCodigoFonte.Content = EnderecoCodigoFonte;
            LinkCodigoFonte.NavigateUri = endereco;
        }
        else
        {
            PainelCodigoFonte.Visibility = Visibility.Collapsed;
        }
    }

    private static string LerVersao()
    {
        try
        {
            var v = Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
        catch (InvalidOperationException)
        {
            // Rodando fora do pacote (em desenvolvimento).
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "de desenvolvimento" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    private void AoVoltar(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    private async void AoVerAgpl(object sender, RoutedEventArgs e) =>
        await MostrarLicencaAsync("GNU Affero General Public License, versão 3", "AGPL-3.0.txt");

    private async void AoVerApache(object sender, RoutedEventArgs e) =>
        await MostrarLicencaAsync("Apache License, versão 2.0", "Apache-2.0.txt");

    private async Task MostrarLicencaAsync(string titulo, string arquivo)
    {
        string texto;
        try
        {
            texto = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "licencas", arquivo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            texto = "Não foi possível abrir o texto desta licença. Ele acompanha o código-fonte do app.";
        }

        var dialogo = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = Aparencia.TemaAtual,
            Title = titulo,
            CloseButtonText = "Fechar",
            DefaultButton = ContentDialogButton.Close,
            Content = new ScrollViewer
            {
                MaxHeight = 420,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBlock
                {
                    Text = texto,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    IsTextSelectionEnabled = true,
                },
            },
        };
        dialogo.Resources["ContentDialogMaxWidth"] = 760.0;

        try
        {
            await dialogo.ShowAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Já há outro diálogo aberto; o clique é ignorado.
        }
    }
}

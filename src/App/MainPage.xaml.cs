using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MultitarefaPdf_App;

/// <summary>Tela inicial: grade de ferramentas por módulo, com busca.</summary>
public sealed partial class MainPage : Page
{
    private readonly (TextBlock Titulo, GridView Grade, IReadOnlyList<Ferramenta> Lista)[] _modulos;

    public MainPage()
    {
        InitializeComponent();
        _modulos =
        [
            (TituloOrganizar, GradeOrganizar, Ferramenta.Organizar),
            (TituloOtimizar, GradeOtimizar, Ferramenta.Otimizar),
            (TituloConverter, GradeConverter, Ferramenta.Converter),
            (TituloEditar, GradeEditar, Ferramenta.Editar),
            (TituloProteger, GradeProteger, Ferramenta.Proteger),
        ];
        Filtrar("");
    }

    private void AoProcurar(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Filtrar(sender.Text);

    /// <summary>Mostra só as ferramentas que correspondem à busca e esconde os módulos que ficam vazios.</summary>
    private void Filtrar(string busca)
    {
        var algum = false;
        foreach (var (titulo, grade, lista) in _modulos)
        {
            var achadas = string.IsNullOrWhiteSpace(busca) ? lista : lista.Where(f => f.Corresponde(busca)).ToList();
            grade.ItemsSource = achadas;
            var visivel = achadas.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            titulo.Visibility = visivel;
            grade.Visibility = visivel;
            algum |= achadas.Count > 0;
        }

        TextoNadaEncontrado.Visibility = algum ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AoAbrirSobre(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(SobrePage));

    private void AoAbrirConfiguracoes(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(ConfiguracoesPage));

    private void AoEscolherFerramenta(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Ferramenta { Pagina: not null } ferramenta)
        {
            Frame.Navigate(ferramenta.Pagina, ferramenta.Parametro);
        }
    }
}

using Microsoft.UI.Xaml.Controls;

namespace MultitarefaPdf_App;

/// <summary>Tela inicial: grade de ferramentas por módulo.</summary>
public sealed partial class MainPage : Page
{
    public MainPage()
    {
        InitializeComponent();
        GradeOrganizar.ItemsSource = Ferramenta.Organizar;
        GradeOtimizar.ItemTemplate = GradeOrganizar.ItemTemplate;
        GradeOtimizar.ItemsSource = Ferramenta.Otimizar;
        GradeConverter.ItemTemplate = GradeOrganizar.ItemTemplate;
        GradeConverter.ItemsSource = Ferramenta.Converter;
        GradeEditar.ItemTemplate = GradeOrganizar.ItemTemplate;
        GradeEditar.ItemsSource = Ferramenta.Editar;
        GradeProteger.ItemTemplate = GradeOrganizar.ItemTemplate;
        GradeProteger.ItemsSource = Ferramenta.Proteger;
    }

    private void AoAbrirSobre(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => Frame.Navigate(typeof(SobrePage));

    private void AoEscolherFerramenta(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Ferramenta { Pagina: not null } ferramenta)
        {
            Frame.Navigate(ferramenta.Pagina, ferramenta.Parametro);
        }
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MultitarefaPdf_App;

/// <summary>Configurações do app: por enquanto, o tema claro ou escuro.</summary>
public sealed partial class ConfiguracoesPage : Page
{
    private bool _carregando = true;

    public ConfiguracoesPage()
    {
        InitializeComponent();
        EscolhaDeTema.SelectedIndex = (int)Aparencia.Tema;
        _carregando = false;
    }

    private void AoEscolherTema(object sender, SelectionChangedEventArgs e)
    {
        if (!_carregando && EscolhaDeTema.SelectedIndex >= 0)
        {
            Aparencia.Escolher((TemaDoApp)EscolhaDeTema.SelectedIndex);
        }
    }

    private void AoVoltar(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }
}

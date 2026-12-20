using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace MultitarefaPdf_App;

/// <summary>Tema escolhido pelo usuário.</summary>
public enum TemaDoApp
{
    /// <summary>Segue o modo claro ou escuro do Windows.</summary>
    Windows,
    Claro,
    Escuro,
}

/// <summary>
/// Aplica o tema claro ou escuro à janela e guarda a escolha. A preferência fica num arquivo
/// pequeno em %LOCALAPPDATA%\MultitarefaPDF (no app instalado pela Store, o Windows o guarda na
/// pasta privada do pacote, apagada quando o app é desinstalado).
/// </summary>
public static class Aparencia
{
    private static readonly string Arquivo = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MultitarefaPDF", "preferencias.json");

    private static Window? _janela;

    public static TemaDoApp Tema { get; private set; } = TemaDoApp.Windows;

    /// <summary>Lê a preferência guardada e aplica à janela. Chamado uma vez, ao abrir o app.</summary>
    public static void Iniciar(Window janela)
    {
        _janela = janela;
        Tema = Ler();
        if (janela.Content is FrameworkElement raiz)
        {
            // Quando o tema segue o Windows e o usuário troca o modo do Windows, os botões da
            // barra de título acompanham.
            raiz.ActualThemeChanged += (_, _) => AjustarBotoesDaJanela();
        }

        Aplicar();
    }

    public static void Escolher(TemaDoApp tema)
    {
        if (tema == Tema)
        {
            return;
        }

        Tema = tema;
        Aplicar();
        Gravar(tema);
    }

    /// <summary>Tema que está valendo agora, para diálogos e janelas que não herdam o tema sozinhos.</summary>
    public static ElementTheme TemaAtual =>
        _janela?.Content is FrameworkElement raiz ? raiz.ActualTheme : ElementTheme.Default;

    private static void Aplicar()
    {
        if (_janela?.Content is FrameworkElement raiz)
        {
            raiz.RequestedTheme = Tema switch
            {
                TemaDoApp.Claro => ElementTheme.Light,
                TemaDoApp.Escuro => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
        }

        AjustarBotoesDaJanela();
    }

    /// <summary>
    /// Os botões de minimizar, maximizar e fechar são desenhados pelo Windows e não seguem o tema
    /// do app sozinhos: sem isto, ficariam brancos sobre fundo claro (ou o contrário).
    /// </summary>
    private static void AjustarBotoesDaJanela()
    {
        if (_janela is null)
        {
            return;
        }

        var escuro = TemaAtual == ElementTheme.Dark;
        var barra = _janela.AppWindow.TitleBar;
        barra.ButtonBackgroundColor = Colors.Transparent;
        barra.ButtonInactiveBackgroundColor = Colors.Transparent;
        barra.ButtonForegroundColor = escuro ? Colors.White : Colors.Black;
        barra.ButtonInactiveForegroundColor = escuro ? Color.FromArgb(255, 150, 150, 150) : Color.FromArgb(255, 120, 120, 120);
        barra.ButtonHoverForegroundColor = escuro ? Colors.White : Colors.Black;
        barra.ButtonHoverBackgroundColor = escuro ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0);
        barra.ButtonPressedForegroundColor = escuro ? Colors.White : Colors.Black;
        barra.ButtonPressedBackgroundColor = escuro ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(36, 0, 0, 0);
    }

    private sealed record Preferencias(string Tema);

    private static TemaDoApp Ler()
    {
        try
        {
            if (File.Exists(Arquivo))
            {
                var prefs = JsonSerializer.Deserialize<Preferencias>(File.ReadAllText(Arquivo));
                if (prefs is not null && Enum.TryParse<TemaDoApp>(prefs.Tema, out var tema))
                {
                    return tema;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Arquivo ilegível: o app abre com o tema do Windows.
        }

        return TemaDoApp.Windows;
    }

    private static void Gravar(TemaDoApp tema)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Arquivo)!);
            File.WriteAllText(Arquivo, JsonSerializer.Serialize(new Preferencias(tema.ToString())));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem onde gravar: a escolha vale até o app fechar.
        }
    }
}

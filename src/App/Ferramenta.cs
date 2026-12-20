namespace MultitarefaPdf_App;

/// <summary>Ferramentas que trabalham sobre um único arquivo, atendidas por <see cref="UmArquivoPage"/>.</summary>
public enum TipoFerramenta
{
    Dividir,
    Extrair,
    Excluir,
    Reordenar,
    Girar,
    Comprimir,
    Reparar,
    ParaImagem,
    ParaTexto,
    Numerar,
    MarcaDagua,
    CabecalhoRodape,
    Carimbar,
    Proteger,
}

/// <summary>Pedido para abrir uma ferramenta já com arquivos carregados (o resultado de outra ferramenta).</summary>
public sealed record PedidoDeFerramenta(TipoFerramenta Tipo, IReadOnlyList<string> Arquivos);

/// <summary>Um cartão da tela inicial.</summary>
public sealed record Ferramenta(string Nome, string Descricao, string Icone, Type? Pagina, object? Parametro = null)
{
    public bool Disponivel => Pagina is not null;

    public string Situacao => Disponivel ? "" : "Em construção";

    public double Opacidade => Disponivel ? 1.0 : 0.55;

    /// <summary>
    /// Cor do selo do ícone, uma por módulo. Os tons são escuros o bastante para o ícone branco
    /// aparecer bem, e a mesma cor serve no tema claro e no escuro.
    /// </summary>
    public Windows.UI.Color Cor =>
        Organizar.Contains(this) ? Microsoft.UI.ColorHelper.FromArgb(255, 37, 99, 235)
        : Otimizar.Contains(this) ? Microsoft.UI.ColorHelper.FromArgb(255, 5, 150, 105)
        : Converter.Contains(this) ? Microsoft.UI.ColorHelper.FromArgb(255, 234, 88, 12)
        : Editar.Contains(this) ? Microsoft.UI.ColorHelper.FromArgb(255, 124, 58, 237)
        : Microsoft.UI.ColorHelper.FromArgb(255, 220, 38, 38);

    public Microsoft.UI.Xaml.Media.SolidColorBrush Pincel => new(Cor);

    /// <summary>Todas as ferramentas, na ordem da tela inicial.</summary>
    public static IEnumerable<Ferramenta> Todas => Organizar.Concat(Otimizar).Concat(Converter).Concat(Editar).Concat(Proteger);

    /// <summary>A ferramenta atendida por uma tela (e, na tela de um arquivo, pelo tipo).</summary>
    public static Ferramenta? DaTela(Type pagina, object? parametro = null) =>
        Todas.FirstOrDefault(f => f.Pagina == pagina && Equals(f.Parametro, parametro));

    /// <summary>Preenche o cabeçalho de uma tela de ferramenta: selo colorido, ícone e descrição.</summary>
    public void PreencherCabecalho(Microsoft.UI.Xaml.Controls.Border selo, Microsoft.UI.Xaml.Controls.FontIcon icone, Microsoft.UI.Xaml.Controls.TextBlock? descricao)
    {
        selo.Background = Pincel;
        icone.Glyph = Icone;
        if (descricao is not null)
        {
            descricao.Text = Descricao;
        }
    }

    /// <summary>Verdadeiro se o nome ou a descrição contêm o texto procurado, sem ligar para acentos e maiúsculas.</summary>
    public bool Corresponde(string busca)
    {
        var termos = SemAcento(busca).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var texto = SemAcento(Nome + " " + Descricao);
        return termos.All(texto.Contains);
    }

    private static string SemAcento(string texto)
    {
        var decomposto = texto.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposto.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    /// <summary>Ferramentas que aceitam vários arquivos de uma vez, com as mesmas opções para todos.</summary>
    public static bool AceitaVarios(TipoFerramenta tipo) => tipo is TipoFerramenta.Girar or TipoFerramenta.Comprimir or TipoFerramenta.Reparar
        or TipoFerramenta.ParaTexto or TipoFerramenta.Numerar or TipoFerramenta.MarcaDagua or TipoFerramenta.CabecalhoRodape
        or TipoFerramenta.Carimbar or TipoFerramenta.Proteger;

    /// <summary>Todas as ferramentas atendidas pela tela de um arquivo, na ordem da tela inicial.</summary>
    public static IEnumerable<(string Nome, TipoFerramenta Tipo)> DeUmArquivo() =>
        Todas
            .Where(f => f.Pagina == typeof(UmArquivoPage) && f.Parametro is TipoFerramenta)
            .Select(f => (f.Nome, (TipoFerramenta)f.Parametro!));

    /// <summary>Ferramentas do módulo Organizar. Ícones são glifos da fonte Segoe Fluent Icons.</summary>
    public static IReadOnlyList<Ferramenta> Organizar { get; } =
    [
        new("Juntar PDF", "Une vários arquivos num só, na ordem que você escolher.", "", typeof(JuntarPage)),
        new("Dividir PDF", "Separa por intervalo ou a cada N páginas.", "", typeof(UmArquivoPage), TipoFerramenta.Dividir),
        new("Extrair páginas", "Cria um PDF só com as páginas escolhidas.", "", typeof(UmArquivoPage), TipoFerramenta.Extrair),
        new("Excluir páginas", "Remove as páginas que não devem ir.", "", typeof(UmArquivoPage), TipoFerramenta.Excluir),
        new("Reordenar páginas", "Muda a ordem das páginas.", "", typeof(UmArquivoPage), TipoFerramenta.Reordenar),
        new("Girar páginas", "Gira páginas em 90, 180 ou 270 graus.", "", typeof(UmArquivoPage), TipoFerramenta.Girar),
    ];

    /// <summary>Ferramentas do módulo Otimizar.</summary>
    public static IReadOnlyList<Ferramenta> Otimizar { get; } =
    [
        new("Comprimir PDF", "Diminui o arquivo, por nível de qualidade ou até um tamanho.", "", typeof(UmArquivoPage), TipoFerramenta.Comprimir),
        new("Reparar PDF", "Recupera um PDF que não abre ou dá erro.", "", typeof(UmArquivoPage), TipoFerramenta.Reparar),
    ];

    /// <summary>Ferramentas do módulo Converter.</summary>
    public static IReadOnlyList<Ferramenta> Converter { get; } =
    [
        new("PDF em imagem", "Grava cada página como PNG ou JPG.", "", typeof(UmArquivoPage), TipoFerramenta.ParaImagem),
        new("PDF em texto", "Extrai o texto para um arquivo .txt.", "", typeof(UmArquivoPage), TipoFerramenta.ParaTexto),
        new("Imagem em PDF", "Transforma fotos e digitalizações em um PDF.", "", typeof(ImagensPage)),
        new("Office em PDF", "Converte arquivos do Word, do Excel e do PowerPoint.", "\uE8A5", typeof(OfficePage)),
    ];

    /// <summary>Ferramentas do módulo Editar.</summary>
    public static IReadOnlyList<Ferramenta> Editar { get; } =
    [
        new("Numerar páginas", "Escreve o número em cada página.", "", typeof(UmArquivoPage), TipoFerramenta.Numerar),
        new("Marca d'água", "Escreve um texto translúcido, como CÓPIA, em todas as páginas.", "", typeof(UmArquivoPage), TipoFerramenta.MarcaDagua),
        new("Cabeçalho e rodapé", "Escreve textos, data e número em cima e embaixo das páginas.", "", typeof(UmArquivoPage), TipoFerramenta.CabecalhoRodape),
        new("Carimbar", "Põe um carimbo, como PAGO ou RECEBIDO, com data ou nome.", "", typeof(UmArquivoPage), TipoFerramenta.Carimbar),
    ];

    /// <summary>Ferramentas do módulo Proteger.</summary>
    public static IReadOnlyList<Ferramenta> Proteger { get; } =
    [
        new("Proteger com senha", "Exige senha para abrir e limita impressão, cópia e alteração.", "", typeof(UmArquivoPage), TipoFerramenta.Proteger),
    ];
}

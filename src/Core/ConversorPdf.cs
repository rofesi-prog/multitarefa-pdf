using System.Globalization;
using System.Text;

namespace MultitarefaPdf.Core;

/// <summary>Formato das imagens geradas a partir das páginas.</summary>
public enum FormatoImagem
{
    /// <summary>Sem perda de qualidade; melhor para texto e tabelas.</summary>
    Png,

    /// <summary>Arquivos menores; melhor para fotos e digitalizações.</summary>
    Jpg,
}

/// <summary>O que a conversão em texto encontrou.</summary>
public sealed record ResultadoTexto(int Paginas, int PaginasComTexto);

/// <summary>
/// Ferramentas PDF em imagem e PDF em texto, sobre o Ghostscript.
/// Gravam arquivos novos; o original não é alterado.
/// </summary>
public static class ConversorPdf
{
    public const int ResolucaoMinima = 50;
    public const int ResolucaoMaxima = 600;

    /// <summary>
    /// Grava uma imagem por página em <paramref name="pastaSaida"/>, com o nome do PDF seguido de
    /// "_pag_001", "_pag_002"... O número é o da página no documento. Devolve os arquivos criados.
    /// Ou todas as imagens são gravadas, ou a pasta fica como estava.
    /// </summary>
    /// <param name="paginas">Páginas a converter (a partir de 1); nulo converte todas.</param>
    /// <exception cref="ArquivosExistentesException">
    /// Já há arquivos com os nomes das imagens e <paramref name="sobrescrever"/> é falso.
    /// </exception>
    public static IReadOnlyList<string> ParaImagens(
        ArquivoPdf entrada,
        string pastaSaida,
        FormatoImagem formato,
        int resolucao,
        IReadOnlyCollection<int>? paginas = null,
        bool sobrescrever = false,
        CancellationToken cancelamento = default)
    {
        if (resolucao is < ResolucaoMinima or > ResolucaoMaxima)
        {
            throw new ErroPdfException($"A resolução precisa ficar entre {ResolucaoMinima} e {ResolucaoMaxima} dpi.");
        }

        // Confere antes se o arquivo abre e se a senha está certa, com as mensagens de sempre.
        var total = OrganizadorPdf.Inspecionar(entrada).Paginas;
        var numeros = paginas is null ? Enumerable.Range(1, total).ToList() : paginas.Distinct().Order().ToList();
        if (numeros.Count == 0)
        {
            throw new ErroPdfException("Informe pelo menos uma página para converter.");
        }

        if (numeros[0] < 1 || numeros[^1] > total)
        {
            throw new ErroPdfException($"A página {(numeros[0] < 1 ? numeros[0] : numeros[^1])} não existe: o documento tem {total} página(s).");
        }

        var ghostscript = MotoresExternos.Ghostscript;
        var pasta = PrepararPasta(pastaSaida);
        var extensao = formato == FormatoImagem.Png ? "png" : "jpg";
        var nome = Path.GetFileNameWithoutExtension(entrada.Caminho);
        var casas = Math.Max(3, total.ToString(CultureInfo.InvariantCulture).Length);
        var destinos = numeros
            .Select(n => Path.Combine(pasta, $"{nome}_pag_{n.ToString("D" + casas, CultureInfo.InvariantCulture)}.{extensao}"))
            .ToList();

        var existentes = destinos.Where(File.Exists).ToList();
        if (existentes.Count > 0 && !sobrescrever)
        {
            throw new ArquivosExistentesException(existentes);
        }

        using var trava = ArquivoSeguro.Travar(entrada.Caminho);
        using var area = AreaDeTrabalho.Criar();
        var preparada = area.PrepararEntrada(entrada, cancelamento);

        var argumentos = new List<string>
        {
            "-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER",
            "-dUseCropBox",
            "-r" + resolucao.ToString(CultureInfo.InvariantCulture),
            "-sPageList=" + EmIntervalos(numeros),
            formato == FormatoImagem.Png ? "-sDEVICE=png16m" : "-sDEVICE=jpeg",
            "-dTextAlphaBits=4", "-dGraphicsAlphaBits=4",
        };
        if (formato == FormatoImagem.Jpg)
        {
            argumentos.Add("-dJPEGQ=90");
        }

        var geradas = Rodar(ghostscript, entrada, preparada, argumentos, area, "p-%06d." + extensao, numeros.Count, cancelamento);

        // Daqui em diante a troca vai até o fim ou é desfeita; o cancelamento não a interrompe pela metade.
        cancelamento.ThrowIfCancellationRequested();
        var reservas = new List<(string Reserva, string Destino)>();
        var novos = new List<string>();
        try
        {
            for (var i = 0; i < destinos.Count; i++)
            {
                if (File.Exists(destinos[i]))
                {
                    reservas.Add((Reservar(destinos[i]), destinos[i]));
                }

                ArquivoSeguro.Trazer(geradas[i], destinos[i]);
                novos.Add(destinos[i]);
            }
        }
        catch
        {
            // Não deixa um conjunto pela metade: tira as imagens novas e devolve as que já existiam.
            novos.ForEach(ArquivoSeguro.Apagar);
            foreach (var (reserva, destino) in reservas)
            {
                try
                {
                    File.Move(reserva, destino, overwrite: true);
                }
                catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
                {
                    // A reserva continua na pasta, com o conteúdo antigo.
                }
            }

            throw;
        }

        reservas.ForEach(r => ArquivoSeguro.Apagar(r.Reserva));
        return destinos;
    }

    /// <summary>
    /// Grava o texto do documento num arquivo .txt (UTF-8), tentando manter a disposição das linhas.
    /// Quando há mais de uma página, cada uma começa com uma linha "===== Página N =====".
    /// Um PDF sem texto (digitalizado) dá erro e nada é gravado: ele precisa de OCR.
    /// </summary>
    public static ResultadoTexto ParaTexto(ArquivoPdf entrada, string saida, CancellationToken cancelamento = default)
    {
        var total = OrganizadorPdf.Inspecionar(entrada).Paginas;
        var ghostscript = MotoresExternos.Ghostscript;
        var destino = ArquivoSeguro.PrepararDestino(saida, [entrada.Caminho]);

        using var trava = ArquivoSeguro.Travar(entrada.Caminho);
        using var area = AreaDeTrabalho.Criar();
        var preparada = area.PrepararEntrada(entrada, cancelamento);
        var geradas = Rodar(ghostscript, entrada, preparada, ["-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER", "-sDEVICE=txtwrite"], area, "t-%06d.txt", total, cancelamento);

        var resultado = area.Novo("resultado.txt");
        var comTexto = 0;
        try
        {
            using var escritor = new StreamWriter(resultado, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            for (var p = 0; p < geradas.Count; p++)
            {
                cancelamento.ThrowIfCancellationRequested();
                var texto = File.ReadAllText(geradas[p], Encoding.UTF8).Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
                if (!string.IsNullOrWhiteSpace(texto))
                {
                    comTexto++;
                }

                if (total > 1)
                {
                    escritor.Write($"===== Página {p + 1} =====\r\n");
                }

                escritor.Write(texto.Replace("\n", "\r\n"));
                escritor.Write("\r\n");
                if (total > 1 && p < geradas.Count - 1)
                {
                    escritor.Write("\r\n");
                }
            }
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível montar o texto de \"{Path.GetFileName(entrada.Caminho)}\": {ex.Message}", ex);
        }

        if (comTexto == 0)
        {
            throw new ErroPdfException(
                $"\"{Path.GetFileName(entrada.Caminho)}\" não tem texto para extrair. Ele parece ser uma digitalização (imagem das páginas); para obter o texto é preciso reconhecimento de caracteres (OCR).");
        }

        ArquivoSeguro.Trazer(resultado, destino);
        return new ResultadoTexto(total, comTexto);
    }

    /// <summary>
    /// Executa o Ghostscript gravando um arquivo por página numa subpasta da área de trabalho e
    /// devolve-os em ordem. Dá erro se não saírem exatamente <paramref name="esperadas"/> páginas.
    /// </summary>
    private static List<string> Rodar(
        string ghostscript,
        ArquivoPdf entrada,
        string preparada,
        IEnumerable<string> opcoes,
        AreaDeTrabalho area,
        string modelo,
        int esperadas,
        CancellationToken cancelamento)
    {
        var nome = Path.GetFileName(entrada.Caminho);
        List<string> geradas;
        MotoresExternos.Resultado resultado;
        try
        {
            var pasta = area.Novo("paginas");
            Directory.CreateDirectory(pasta);
            resultado = MotoresExternos.Executar(ghostscript, [.. opcoes, MotoresExternos.SaidaDoGhostscript(pasta, modelo), preparada], cancelamento);
            geradas = [.. Directory.GetFiles(pasta).Order(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível converter \"{nome}\": {ex.Message}", ex);
        }

        // O Ghostscript pode terminar com código 0 mesmo sem ter desenhado todas as páginas.
        if (resultado.Codigo == 0 && geradas.Count == esperadas && geradas.TrueForAll(g => new FileInfo(g).Length > 0 || modelo.EndsWith(".txt", StringComparison.Ordinal)))
        {
            return geradas;
        }

        var causa = new InvalidOperationException(resultado.Mensagens);
        if (resultado.Mensagens.Contains("Page drawing error", StringComparison.OrdinalIgnoreCase))
        {
            throw new ErroPdfException(
                $"Não foi possível desenhar todas as páginas de \"{nome}\". Uma página pode ser grande demais para esta qualidade; tente uma qualidade menor ou o formato PNG.", causa);
        }

        throw new ErroPdfException(
            $"Não foi possível converter todas as páginas de \"{nome}\". O arquivo pode estar danificado; tente a ferramenta Reparar PDF antes.", causa);
    }

    /// <summary>Tira do caminho um arquivo que será substituído, guardando-o com outro nome na mesma pasta.</summary>
    private static string Reservar(string destino)
    {
        var reserva = ArquivoSeguro.NovoTemporario(destino);
        try
        {
            File.Move(destino, reserva);
            return reserva;
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException(
                $"Não foi possível substituir \"{Path.GetFileName(destino)}\". Confira se ele não está aberto em outro programa.", ex);
        }
    }

    /// <summary>Escreve a lista ordenada como "1-3,5,8-9", para a linha de comando não crescer com o documento.</summary>
    private static string EmIntervalos(List<int> ordenados)
    {
        var texto = new StringBuilder();
        for (var i = 0; i < ordenados.Count; i++)
        {
            var inicio = ordenados[i];
            while (i + 1 < ordenados.Count && ordenados[i + 1] == ordenados[i] + 1)
            {
                i++;
            }

            if (texto.Length > 0)
            {
                texto.Append(',');
            }

            texto.Append(CultureInfo.InvariantCulture, $"{inicio}");
            if (ordenados[i] != inicio)
            {
                texto.Append(CultureInfo.InvariantCulture, $"-{ordenados[i]}");
            }
        }

        return texto.ToString();
    }

    private static string PrepararPasta(string pastaSaida)
    {
        try
        {
            var pasta = Path.GetFullPath(pastaSaida);
            Directory.CreateDirectory(pasta);
            return pasta;
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível usar a pasta \"{pastaSaida}\": {ex.Message}", ex);
        }
    }
}

namespace MultitarefaPdf.Core;

/// <summary>
/// Converte o texto que o usuário digita para escolher páginas ("1-3, 5, 8-")
/// numa lista de números de página, começando em 1, na ordem digitada.
/// </summary>
public static class IntervaloPaginas
{
    /// <summary>
    /// Interpreta <paramref name="texto"/> para um documento de <paramref name="totalPaginas"/> páginas.
    /// Aceita números soltos ("5"), faixas ("2-4"), faixas abertas ("8-" até o fim, "-3" desde o início)
    /// e faixas decrescentes ("5-3" devolve 5, 4, 3). Páginas repetidas são mantidas.
    /// </summary>
    /// <exception cref="FormatException">Texto vazio, mal formado ou com página fora do documento.</exception>
    public static IReadOnlyList<int> Interpretar(string texto, int totalPaginas)
    {
        if (totalPaginas < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(totalPaginas), "O documento precisa ter pelo menos uma página.");
        }

        if (string.IsNullOrWhiteSpace(texto))
        {
            throw new FormatException("Informe as páginas, por exemplo: 1-3, 5, 8-");
        }

        // E-mail e Word trocam o hífen por travessão; quem copia "1–3" de lá espera que funcione.
        foreach (var traco in "‐‑‒–—―−")
        {
            texto = texto.Replace(traco, '-');
        }

        var paginas = new List<int>();
        foreach (var parteBruta in texto.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parte = parteBruta.Trim();
            if (parte.Length == 0)
            {
                continue;
            }

            var hifen = parte.IndexOf('-');
            if (hifen < 0)
            {
                paginas.Add(LerNumero(parte, totalPaginas));
                continue;
            }

            if (parte.IndexOf('-', hifen + 1) >= 0)
            {
                throw new FormatException($"Não entendi \"{parte}\". Use uma faixa como 2-5.");
            }

            var antes = parte[..hifen].Trim();
            var depois = parte[(hifen + 1)..].Trim();
            if (antes.Length == 0 && depois.Length == 0)
            {
                throw new FormatException("Uma faixa precisa de pelo menos um número, como 2-5, 8- ou -3.");
            }

            var inicio = antes.Length == 0 ? 1 : LerNumero(antes, totalPaginas);
            var fim = depois.Length == 0 ? totalPaginas : LerNumero(depois, totalPaginas);
            var passo = inicio <= fim ? 1 : -1;
            for (var p = inicio; p != fim + passo; p += passo)
            {
                paginas.Add(p);
            }
        }

        if (paginas.Count == 0)
        {
            throw new FormatException("Informe as páginas, por exemplo: 1-3, 5, 8-");
        }

        return paginas;
    }

    private static int LerNumero(string texto, int totalPaginas)
    {
        if (!int.TryParse(texto, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var numero))
        {
            if (texto.Length > 0 && texto.All(char.IsAsciiDigit))
            {
                // Só dígitos, mas grande demais para caber num inteiro.
                throw new FormatException($"A página {texto} não existe. O documento tem {totalPaginas} página(s).");
            }

            throw new FormatException($"\"{texto}\" não é um número de página.");
        }

        if (numero < 1 || numero > totalPaginas)
        {
            throw new FormatException($"A página {numero} não existe. O documento tem {totalPaginas} página(s).");
        }

        return numero;
    }
}

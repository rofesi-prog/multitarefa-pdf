namespace MultitarefaPdf.Core;

/// <summary>O que uma ferramenta fez com um arquivo do lote.</summary>
/// <param name="Gravou">Falso quando a ferramenta concluiu sem gravar nada (o arquivo já estava comprimido, por exemplo).</param>
/// <param name="Detalhe">Observação curta para o resumo; pode ser vazia.</param>
public readonly record struct FeitoNoLote(bool Gravou, string Detalhe = "");

/// <summary>Como ficou um arquivo do lote.</summary>
/// <param name="Saida">Arquivo gravado; nulo se nada foi gravado para esta entrada.</param>
/// <param name="Problema">Por que não deu certo; nulo se a ferramenta concluiu.</param>
public sealed record ItemDoLote(string Entrada, string? Saida, string? Problema, string Detalhe)
{
    public string Nome => Path.GetFileName(Entrada);
}

public sealed record ResultadoLote(IReadOnlyList<ItemDoLote> Itens, bool Cancelado)
{
    public IReadOnlyList<ItemDoLote> Gravados => [.. Itens.Where(i => i.Saida is not null)];

    public IReadOnlyList<ItemDoLote> NaoGravados => [.. Itens.Where(i => i.Saida is null)];
}

/// <summary>Andamento do lote: quantos já terminaram e qual arquivo está sendo feito agora.</summary>
public readonly record struct ProgressoDoLote(int Feitos, int Total, string Nome);

/// <summary>
/// Aplica uma mesma ferramenta a vários arquivos, gravando os resultados numa pasta. Um arquivo
/// com problema não interrompe os demais. Os originais não são alterados.
/// </summary>
public static class LotePdf
{
    /// <summary>
    /// Nome de cada resultado: o nome da entrada, mais o sufixo e a extensão. Entradas de pastas
    /// diferentes com o mesmo nome recebem " (2)", " (3)"...
    /// </summary>
    public static IReadOnlyList<string> Destinos(IReadOnlyList<ArquivoPdf> entradas, string pasta, string sufixo, string extensao)
    {
        try
        {
            pasta = Path.GetFullPath(pasta);
            var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var destinos = new List<string>(entradas.Count);
            foreach (var entrada in entradas)
            {
                // O Windows aceita até 255 caracteres por nome: o nome do original cede lugar ao
                // sufixo, a " (NN)" e à extensão.
                var basico = Path.GetFileNameWithoutExtension(entrada.Caminho);
                var cabe = Math.Max(1, 255 - sufixo.Length - extensao.Length - 6);
                if (basico.Length > cabe)
                {
                    basico = basico[..(char.IsHighSurrogate(basico[cabe - 1]) ? cabe - 1 : cabe)].TrimEnd(' ', '.');
                }

                var nome = basico + sufixo;
                var destino = Path.Combine(pasta, nome + extensao);
                for (var vez = 2; !usados.Add(destino); vez++)
                {
                    destino = Path.Combine(pasta, $"{nome} ({vez}){extensao}");
                }

                destinos.Add(destino);
            }

            return destinos;
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível gravar em \"{pasta}\": {ex.Message}", ex);
        }
    }

    /// <exception cref="ArquivosExistentesException">
    /// Com <paramref name="sobrescrever"/> falso, se algum resultado já existe na pasta; nada é gravado.
    /// </exception>
    public static ResultadoLote Executar(
        IReadOnlyList<ArquivoPdf> entradas,
        string pasta,
        string sufixo,
        string extensao,
        Func<ArquivoPdf, string, CancellationToken, FeitoNoLote> operacao,
        bool sobrescrever = false,
        IProgress<ProgressoDoLote>? progresso = null,
        CancellationToken cancelamento = default)
    {
        if (entradas.Count == 0)
        {
            throw new ErroPdfException("Escolha pelo menos um arquivo.");
        }

        var destinos = Destinos(entradas, pasta, sufixo, extensao);

        // Um resultado nunca pode cair em cima de um arquivo do próprio lote: ele seria
        // substituído antes (ou depois) de ser lido.
        var originais = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entrada in entradas)
        {
            try
            {
                originais.Add(Path.GetFullPath(entrada.Caminho));
            }
            catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
            {
                // O problema aparece quando a ferramenta tentar abrir esse arquivo.
            }
        }

        if (!sobrescrever)
        {
            var existentes = destinos.Where(d => !originais.Contains(d) && File.Exists(d)).ToList();
            if (existentes.Count > 0)
            {
                throw new ArquivosExistentesException(existentes);
            }
        }

        var itens = new List<ItemDoLote>(entradas.Count);
        var cancelado = false;
        for (var i = 0; i < entradas.Count; i++)
        {
            var entrada = entradas[i];
            var destino = destinos[i];
            if (cancelado || cancelamento.IsCancellationRequested)
            {
                cancelado = true;
                itens.Add(new ItemDoLote(entrada.Caminho, null, "não foi feito: a operação foi cancelada antes.", ""));
                continue;
            }

            progresso?.Report(new ProgressoDoLote(i, entradas.Count, Path.GetFileName(entrada.Caminho)));
            if (originais.Contains(destino))
            {
                itens.Add(new ItemDoLote(entrada.Caminho, null, $"o resultado se chamaria \"{Path.GetFileName(destino)}\", que é um dos arquivos escolhidos. Escolha outra pasta.", ""));
                continue;
            }

            var jaExistia = sobrescrever && File.Exists(destino);
            try
            {
                var feito = operacao(entrada, destino, cancelamento);
                itens.Add(new ItemDoLote(entrada.Caminho, feito.Gravou ? destino : null, null, feito.Detalhe));
            }
            catch (OperationCanceledException)
            {
                cancelado = true;
                itens.Add(new ItemDoLote(entrada.Caminho, null, "não foi feito: a operação foi cancelada.", ""));
            }
            catch (SenhaNecessariaException)
            {
                itens.Add(new ItemDoLote(entrada.Caminho, null, "está protegido por senha e a senha não foi informada.", ""));
            }
            catch (ErroPdfException ex)
            {
                itens.Add(new ItemDoLote(entrada.Caminho, null, ex.Message, ""));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                itens.Add(new ItemDoLote(entrada.Caminho, null, $"erro que o app não previu ({ex.Message}).", ""));
            }

            // Autorizada a substituição, um arquivo antigo que não foi substituído não pode passar por novo.
            if (jaExistia && itens[^1].Saida is null && File.Exists(destino))
            {
                var aviso = $" O arquivo \"{Path.GetFileName(destino)}\" que já estava na pasta é de antes e não foi alterado.";
                itens[^1] = itens[^1].Problema is null
                    ? itens[^1] with { Detalhe = itens[^1].Detalhe + aviso }
                    : itens[^1] with { Problema = itens[^1].Problema + aviso };
            }
        }

        progresso?.Report(new ProgressoDoLote(entradas.Count, entradas.Count, ""));
        return new ResultadoLote(itens, cancelado);
    }
}

using System.Globalization;

namespace MultitarefaPdf.Core;

/// <summary>Quanto reduzir as imagens do documento. O número é a resolução final, em pontos por polegada.</summary>
public enum NivelCompressao
{
    /// <summary>Boa para imprimir (200 dpi).</summary>
    Leve = 200,

    /// <summary>Boa para ler na tela e enviar por e-mail (150 dpi).</summary>
    Media = 150,

    /// <summary>Menor arquivo; imagens perdem nitidez (96 dpi).</summary>
    Forte = 96,
}

/// <summary>
/// O que aconteceu na compressão. Se <see cref="Reduziu"/> for falso, nada foi gravado:
/// o arquivo já estava no menor tamanho que o método consegue.
/// </summary>
public sealed record ResultadoCompressao(long TamanhoOriginal, long TamanhoFinal, int Resolucao, bool Reduziu, bool AtingiuAlvo);

/// <summary>Ferramenta Comprimir PDF, sobre o Ghostscript. Grava um arquivo novo; o original não é alterado.</summary>
public static class CompressorPdf
{
    /// <summary>Resoluções tentadas, da melhor qualidade para a menor, quando há um tamanho-alvo.</summary>
    private static readonly int[] Degraus = [200, 150, 120, 96, 72, 50];

    /// <summary>Comprime com um nível fixo de qualidade.</summary>
    public static ResultadoCompressao Comprimir(ArquivoPdf entrada, string saida, NivelCompressao nivel, CancellationToken cancelamento = default) =>
        Executar(entrada, saida, [(int)nivel], alvoEmBytes: null, cancelamento);

    /// <summary>
    /// Comprime até caber em <paramref name="alvoEmBytes"/>, com a melhor qualidade que couber.
    /// Se nem a compressão mais forte chegar lá, grava o menor resultado e avisa em
    /// <see cref="ResultadoCompressao.AtingiuAlvo"/>.
    /// </summary>
    public static ResultadoCompressao ComprimirAte(ArquivoPdf entrada, string saida, long alvoEmBytes, CancellationToken cancelamento = default)
    {
        if (alvoEmBytes < 1)
        {
            throw new ErroPdfException("O tamanho desejado precisa ser maior que zero.");
        }

        return Executar(entrada, saida, Degraus, alvoEmBytes, cancelamento);
    }

    private static ResultadoCompressao Executar(ArquivoPdf entrada, string saida, int[] resolucoes, long? alvoEmBytes, CancellationToken cancelamento)
    {
        // Confere antes se o arquivo abre e se a senha está certa, com as mensagens de sempre.
        var paginas = OrganizadorPdf.Inspecionar(entrada).Paginas;
        var ghostscript = MotoresExternos.Ghostscript;
        var destino = ArquivoSeguro.PrepararDestino(saida, [entrada.Caminho]);

        using var trava = ArquivoSeguro.Travar(entrada.Caminho);
        var original = trava.Length;
        if (alvoEmBytes is not null && original <= alvoEmBytes)
        {
            return new ResultadoCompressao(original, original, 0, Reduziu: false, AtingiuAlvo: true);
        }

        // As tentativas ficam na área de trabalho, que é apagada no fim; só a escolhida vai ao destino.
        using var area = AreaDeTrabalho.Criar();
        var preparada = area.PrepararEntrada(entrada, cancelamento);

        string? melhor = null;
        long tamanhoDoMelhor = long.MaxValue;
        var resolucaoDoMelhor = 0;
        foreach (var resolucao in resolucoes)
        {
            var tentativa = area.Novo($"tentativa-{resolucao.ToString(CultureInfo.InvariantCulture)}.pdf");
            Rodar(ghostscript, entrada, preparada, tentativa, resolucao, cancelamento);
            var tamanho = new FileInfo(tentativa).Length;
            if (tamanho < tamanhoDoMelhor)
            {
                if (melhor is not null)
                {
                    ArquivoSeguro.Apagar(melhor);
                }

                (melhor, tamanhoDoMelhor, resolucaoDoMelhor) = (tentativa, tamanho, resolucao);
            }
            else
            {
                ArquivoSeguro.Apagar(tentativa);
            }

            if (alvoEmBytes is not null && tamanhoDoMelhor <= alvoEmBytes)
            {
                break;
            }
        }

        if (melhor is null || tamanhoDoMelhor >= original)
        {
            return new ResultadoCompressao(original, original, 0, Reduziu: false, AtingiuAlvo: false);
        }

        // Um arquivo menor só serve se tiver o documento inteiro.
        if (OrganizadorPdf.Inspecionar(new ArquivoPdf(melhor)).Paginas != paginas)
        {
            throw new ErroPdfException(
                $"A compressão de \"{Path.GetFileName(entrada.Caminho)}\" não manteve todas as páginas, então nada foi gravado. O arquivo pode estar danificado; tente a ferramenta Reparar PDF antes.");
        }

        ArquivoSeguro.Trazer(melhor, destino);
        return new ResultadoCompressao(
            original,
            tamanhoDoMelhor,
            resolucaoDoMelhor,
            Reduziu: true,
            AtingiuAlvo: alvoEmBytes is null || tamanhoDoMelhor <= alvoEmBytes);
    }

    private static void Rodar(string ghostscript, ArquivoPdf entrada, string preparada, string saida, int resolucao, CancellationToken cancelamento)
    {
        var dpi = resolucao.ToString(CultureInfo.InvariantCulture);
        var argumentos = new List<string>
        {
            "-sDEVICE=pdfwrite",
            "-dCompatibilityLevel=1.5",
            "-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER",
            "-dDetectDuplicateImages=true",
            "-dCompressFonts=true",
            "-dSubsetFonts=true",
            "-dAutoRotatePages=/None",
            "-dDownsampleColorImages=true", "-dColorImageDownsampleType=/Bicubic", "-dColorImageResolution=" + dpi, "-dColorImageDownsampleThreshold=1.1",
            "-dDownsampleGrayImages=true", "-dGrayImageDownsampleType=/Bicubic", "-dGrayImageResolution=" + dpi, "-dGrayImageDownsampleThreshold=1.1",
            // Texto digitalizado em preto e branco perde legibilidade rápido; fica com o dobro da resolução.
            "-dDownsampleMonoImages=true", "-dMonoImageDownsampleType=/Subsample", "-dMonoImageResolution=" + (resolucao * 2).ToString(CultureInfo.InvariantCulture),
            MotoresExternos.SaidaDoGhostscript(Path.GetDirectoryName(saida)!, Path.GetFileName(saida)),
            preparada,
        };

        var resultado = MotoresExternos.Executar(ghostscript, argumentos, cancelamento);
        if (resultado.Codigo != 0 || !File.Exists(saida) || new FileInfo(saida).Length == 0)
        {
            throw new ErroPdfException(
                $"Não foi possível comprimir \"{Path.GetFileName(entrada.Caminho)}\". O arquivo pode estar danificado; tente a ferramenta Reparar PDF antes.",
                new InvalidOperationException(resultado.Mensagens));
        }
    }
}

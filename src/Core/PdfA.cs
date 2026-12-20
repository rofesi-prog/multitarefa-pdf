namespace MultitarefaPdf.Core;

/// <summary>Reconhece arquivos que se declaram PDF/A, o padrão de arquivamento exigido por vários portais.</summary>
public static class PdfA
{
    /// <summary>
    /// Verdadeiro se o arquivo traz a declaração de PDF/A. Qualquer alteração nas páginas pode
    /// fazer o arquivo deixar de cumprir o padrão, e a tela avisa disso.
    /// </summary>
    public static bool Declarado(string caminho) => Marcas.Contem(caminho, "pdfaid:part"u8);
}

/// <summary>Reconhece arquivos com assinatura digital, que deixa de valer quando o arquivo é regravado.</summary>
public static class AssinaturaDigital
{
    /// <summary>Verdadeiro se o arquivo traz o registro de uma assinatura digital.</summary>
    public static bool Presente(string caminho) => Marcas.Contem(caminho, "/ByteRange"u8);
}

internal static class Marcas
{
    /// <summary>Procura um trecho de texto simples nos bytes do arquivo.</summary>
    public static bool Contem(string caminho, ReadOnlySpan<byte> marca)
    {
        try
        {
            // Estas marcas ficam em texto simples dentro do arquivo, mesmo nos protegidos por senha.
            using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bloco = new byte[1 << 20];
            var guardados = 0;
            int lidos;
            while ((lidos = fluxo.Read(bloco, guardados, bloco.Length - guardados)) > 0)
            {
                var total = guardados + lidos;
                if (bloco.AsSpan(0, total).IndexOf(marca) >= 0)
                {
                    return true;
                }

                // O fim do bloco é levado para o começo do próximo, para a marca não se perder na emenda.
                guardados = Math.Min(marca.Length - 1, total);
                bloco.AsSpan(total - guardados, guardados).CopyTo(bloco);
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
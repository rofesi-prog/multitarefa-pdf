namespace MultitarefaPdf.Core;

/// <summary>Erro com mensagem pronta para mostrar ao usuário.</summary>
public class ErroPdfException : Exception
{
    public ErroPdfException(string mensagem, Exception? causa = null)
        : base(mensagem, causa)
    {
    }
}

/// <summary>
/// O PDF exige senha para abrir e ela não foi informada ou está errada.
/// O app não tenta descobrir a senha: ele pede ao usuário.
/// </summary>
public sealed class SenhaNecessariaException : ErroPdfException
{
    public SenhaNecessariaException(string arquivo, Exception? causa = null, bool soRestricoes = false)
        : base(
            soRestricoes
                ? $"O arquivo \"{Path.GetFileName(arquivo)}\" tem restrições definidas pelo autor. Informe a senha do autor para continuar."
                : $"O arquivo \"{Path.GetFileName(arquivo)}\" está protegido por senha. Informe a senha para continuar.",
            causa)
    {
        Arquivo = arquivo;
        SoRestricoes = soRestricoes;
    }

    public string Arquivo { get; }

    /// <summary>
    /// O arquivo abre sem senha, mas o autor restringiu impressão, cópia ou alteração.
    /// Como o que o app grava sai sem essas restrições, ele exige a senha do autor.
    /// </summary>
    public bool SoRestricoes { get; }
}

/// <summary>
/// A operação gravaria por cima de arquivos que já existem na pasta de saída.
/// Quem chama decide se repete a operação autorizando a substituição.
/// </summary>
public sealed class ArquivosExistentesException : ErroPdfException
{
    public ArquivosExistentesException(IReadOnlyList<string> arquivos)
        : base(arquivos.Count == 1
            ? $"Já existe um arquivo chamado \"{Path.GetFileName(arquivos[0])}\" na pasta de saída."
            : $"Já existem {arquivos.Count} arquivos com os mesmos nomes na pasta de saída (por exemplo, \"{Path.GetFileName(arquivos[0])}\").")
    {
        Arquivos = arquivos;
    }

    public IReadOnlyList<string> Arquivos { get; }
}

using System.Globalization;
using System.Text;
using PdfSharp.Pdf.IO;

namespace MultitarefaPdf.Core;

/// <summary>Como proteger o arquivo.</summary>
/// <param name="SenhaParaAbrir">Pedida a quem abre o arquivo. Vazia: o arquivo abre sem senha e só valem as restrições.</param>
/// <param name="SenhaDoAutor">
/// Libera as restrições. Obrigatória (e diferente da senha para abrir) quando alguma permissão é
/// negada; sem restrições pode ficar vazia, e a senha para abrir vale para tudo.
/// </param>
public sealed record OpcoesProtecao(
    string SenhaParaAbrir,
    string SenhaDoAutor = "",
    bool PermitirImprimir = true,
    bool PermitirCopiar = true,
    bool PermitirAlterar = true)
{
    public bool TemRestricoes => !(PermitirImprimir && PermitirCopiar && PermitirAlterar);
}

/// <summary>
/// Ferramenta Proteger com senha, sobre o QPDF: grava uma cópia cifrada com AES de 256 bits.
/// O original não é alterado.
/// </summary>
public static class ProtetorPdf
{
    /// <summary>Limite do padrão PDF para senhas de 256 bits, em bytes depois de codificada.</summary>
    private const int MaximoDeBytes = 127;

    /// <summary>Confere as senhas e as opções sem abrir arquivo nenhum; lança <see cref="ErroPdfException"/> com o motivo.</summary>
    public static void Validar(OpcoesProtecao opcoes) => Conferir(opcoes);

    /// <summary>Protege o arquivo e devolve o número de páginas do resultado.</summary>
    public static int Proteger(ArquivoPdf entrada, OpcoesProtecao opcoes, string saida, CancellationToken cancelamento = default)
    {
        var (abrir, autor) = Conferir(opcoes);
        var qpdf = MotoresExternos.Qpdf;
        var destino = ArquivoSeguro.PrepararDestino(saida, [entrada.Caminho]);
        var nome = Path.GetFileName(entrada.Caminho);

        // Vale a regra das outras ferramentas: arquivo já protegido exige a senha (a do autor, se
        // ele só tem restrições), ou qualquer um trocaria a proteção alheia.
        var paginas = OrganizadorPdf.Inspecionar(entrada).Paginas;
        using var trava = ArquivoSeguro.Travar(entrada.Caminho);
        using var area = AreaDeTrabalho.Criar();

        // O QPDF não abre caminhos longos; nesses casos ele lê uma cópia e sempre grava aqui
        // dentro. O resultado só vai para o destino depois de conferido.
        var temporario = area.Novo("protegido.pdf");
        try
        {
            var origem = Path.GetFullPath(entrada.Caminho);
            if (origem.Length > 240 || origem.Any(char.IsSurrogate))
            {
                var copia = area.Novo("origem.pdf");
                try
                {
                    File.Copy(origem, copia, overwrite: true);
                }
                catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
                {
                    throw new ErroPdfException($"Não foi possível preparar \"{nome}\": {ex.Message}", ex);
                }

                origem = copia;
            }

            var resultado = Rodar(qpdf, entrada.Senha, abrir, autor, opcoes, origem, temporario, cancelamento);
            if (SenhaRecusada(resultado) && !string.IsNullOrEmpty(entrada.Senha))
            {
                // A senha antiga já foi aceita acima; o QPDF, ao contrário dos leitores, não
                // uniformiza o que foi digitado ("ª" e "a", por exemplo). Tenta a forma uniformizada.
                var uniforme = entrada.Senha.Normalize(NormalizationForm.FormKC);
                if (uniforme != entrada.Senha)
                {
                    ArquivoSeguro.Apagar(temporario);
                    resultado = Rodar(qpdf, uniforme, abrir, autor, opcoes, origem, temporario, cancelamento);
                }

                if (SenhaRecusada(resultado))
                {
                    throw new ErroPdfException(
                        $"A senha de \"{nome}\" está certa, mas tem um símbolo (como € ou –) que esta ferramenta não consegue usar na proteção antiga desse arquivo. Tire a senha no programa que criou o arquivo e tente de novo.");
                }
            }

            // Código 0: sem problemas. Código 3: havia defeitos no original e foram contornados.
            if (resultado.Codigo is not (0 or 3) || !File.Exists(temporario) || new FileInfo(temporario).Length == 0)
            {
                throw new ErroPdfException(
                    $"Não foi possível proteger \"{nome}\". O arquivo pode estar danificado; tente a ferramenta Reparar PDF antes.",
                    new InvalidOperationException(SemSenhas(resultado.Mensagens, abrir, autor, entrada.Senha)));
            }

            // Só vale se o resultado tem todas as páginas e abre com cada senha escolhida.
            int protegidas;
            try
            {
                protegidas = OrganizadorPdf.Inspecionar(new ArquivoPdf(temporario, autor)).Paginas;
                if (abrir.Length > 0 && abrir != autor)
                {
                    using var fluxo = new FileStream(temporario, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var conferido = PdfReader.Open(fluxo, abrir, PdfDocumentOpenMode.Import);
                }
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
            {
                throw new ErroPdfException($"Não foi possível proteger \"{nome}\": o arquivo protegido não abriu com a senha escolhida na conferência final. Tente uma senha só com letras, números e sinais comuns.", ex);
            }

            if (protegidas != paginas)
            {
                throw new ErroPdfException($"Não foi possível proteger \"{nome}\": o resultado ficou com {protegidas} página(s) em vez de {paginas}.");
            }

            ArquivoSeguro.Trazer(temporario, destino);
            return paginas;
        }
        finally
        {
            ArquivoSeguro.Apagar(temporario);
        }
    }

    private static bool SenhaRecusada(MotoresExternos.Resultado resultado) =>
        resultado.Mensagens.Contains("invalid password", StringComparison.OrdinalIgnoreCase);

    private static MotoresExternos.Resultado Rodar(
        string qpdf, string? senhaAntiga, string abrir, string autor, OpcoesProtecao opcoes, string origem, string temporario, CancellationToken cancelamento)
    {
        // As senhas são entregues ao QPDF pela entrada padrão: não aparecem na linha de comando
        // (que outros programas conseguem ver) nem são gravadas em disco. Cada uma vai com o seu
        // rótulo, para uma senha começada por "-" não ser confundida com uma opção.
        var linhas = new List<string>();
        if (!string.IsNullOrEmpty(senhaAntiga))
        {
            linhas.Add("--password=" + senhaAntiga);
        }

        linhas.AddRange(
        [
            "--encrypt",
            "--user-password=" + abrir,
            "--owner-password=" + autor,
            "--bits=256",
            "--print=" + (opcoes.PermitirImprimir ? "full" : "none"),
            "--extract=" + (opcoes.PermitirCopiar ? "y" : "n"),
            "--modify=" + (opcoes.PermitirAlterar ? "all" : "none"),
            "--",
        ]);
        return MotoresExternos.Executar(qpdf, ["@-", "--", origem, temporario], cancelamento, string.Join("\n", linhas) + "\n");
    }

    /// <summary>Devolve as duas senhas prontas para gravar: a de abrir e a do autor.</summary>
    private static (string Abrir, string Autor) Conferir(OpcoesProtecao opcoes)
    {
        var abrir = Pronta(opcoes.SenhaParaAbrir, "A senha para abrir");
        var autor = Pronta(opcoes.SenhaDoAutor, "A senha do autor");

        if (opcoes.TemRestricoes)
        {
            if (autor.Length == 0)
            {
                throw new ErroPdfException("Para limitar o que pode ser feito com o arquivo, informe a senha do autor: é ela que libera as restrições depois.");
            }

            if (autor == abrir)
            {
                throw new ErroPdfException("A senha do autor precisa ser diferente da senha para abrir. Se forem iguais, quem abre o arquivo também consegue tirar as restrições.");
            }
        }
        else if (abrir.Length == 0)
        {
            throw new ErroPdfException(autor.Length == 0
                ? "Informe a senha para abrir o arquivo."
                : "Sem senha para abrir e sem nenhuma restrição, não há o que proteger. Informe a senha para abrir ou desmarque alguma permissão.");
        }

        // Sem senha do autor, a de abrir vale para tudo.
        return (abrir, autor.Length == 0 ? abrir : autor);
    }

    private static string Pronta(string? senha, string qual)
    {
        senha ??= "";
        if (senha.Length == 0)
        {
            return "";
        }

        if (senha.Any(char.IsControl))
        {
            throw new ErroPdfException($"{qual} tem um caractere que não pode ser usado (quebra de linha ou tabulação, por exemplo).");
        }

        if (char.IsWhiteSpace(senha[0]) || char.IsWhiteSpace(senha[^1]))
        {
            throw new ErroPdfException($"{qual} não pode começar nem terminar com espaço.");
        }

        if (senha.Any(c => char.IsSurrogate(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned))
        {
            throw new ErroPdfException($"{qual} tem um caractere invisível ou um símbolo (emoji, por exemplo) que os leitores de PDF não aceitam. Digite a senha de novo, só com letras, números e sinais comuns.");
        }

        // Letra com acento separado vira a letra acentuada, que é o que o teclado produz.
        var pronta = senha.Normalize(NormalizationForm.FormC);

        // Alguns leitores trocam certos caracteres antes de comparar a senha ("ª" por "a", "²"
        // por "2") e outros não; com eles a mesma senha abriria num programa e não em outro.
        foreach (var c in pronta)
        {
            if (c.ToString().Normalize(NormalizationForm.FormKC) != c.ToString())
            {
                var mostrado = char.IsWhiteSpace(c) ? "um espaço especial" : $"o caractere \"{c}\"";
                throw new ErroPdfException($"{qual} tem {mostrado}, que não funciona igual em todos os leitores de PDF. Troque por uma letra, um número ou um sinal comum.");
            }
        }

        if (Encoding.UTF8.GetByteCount(pronta) > MaximoDeBytes)
        {
            throw new ErroPdfException($"{qual} é longa demais: o limite do PDF é de 127 caracteres simples (letras acentuadas contam por dois).");
        }

        return pronta;
    }

    /// <summary>As mensagens do QPDF ficam guardadas para diagnóstico; nenhuma senha vai junto.</summary>
    private static string SemSenhas(string mensagens, params string?[] senhas)
    {
        foreach (var senha in senhas.Where(s => !string.IsNullOrEmpty(s) && s!.Length >= 3).OrderByDescending(s => s!.Length))
        {
            mensagens = mensagens.Replace(senha!, "***", StringComparison.Ordinal);
        }

        return mensagens;
    }
}

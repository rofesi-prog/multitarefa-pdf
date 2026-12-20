namespace MultitarefaPdf.Core;

/// <summary>O que o reparo encontrou. <see cref="Avisos"/> vazio significa que o arquivo já estava íntegro.</summary>
public sealed record ResultadoReparo(int Paginas, string Avisos)
{
    public bool HaviaProblemas => Avisos.Length > 0;
}

/// <summary>
/// Ferramenta Reparar PDF, sobre o QPDF: relê o arquivo, reconstrói a estrutura interna
/// e grava uma cópia íntegra. O original não é alterado.
/// </summary>
public static class ReparadorPdf
{
    private static bool AbreNoLeitor(ArquivoPdf arquivo)
    {
        try
        {
            OrganizadorPdf.Inspecionar(arquivo);
            return true;
        }
        catch (ErroPdfException)
        {
            return false;
        }
    }

    private static int ContarPeloQpdf(string qpdf, string arquivo, string? senha, string semUso, CancellationToken cancelamento)
    {
        var resultado = MotoresExternos.ExecutarComSenha(qpdf, senha, ["--show-npages", "--", arquivo], cancelamento, semUso);
        if (resultado.Codigo is not (0 or 3))
        {
            return 0;
        }

        foreach (var linha in resultado.Mensagens.Split('\n'))
        {
            if (int.TryParse(linha.Trim(), out var paginas))
            {
                return paginas;
            }
        }

        return 0;
    }

    public static ResultadoReparo Reparar(ArquivoPdf entrada, string saida, CancellationToken cancelamento = default)
    {
        var qpdf = MotoresExternos.Qpdf;
        var destino = ArquivoSeguro.PrepararDestino(saida, [entrada.Caminho]);
        var nome = Path.GetFileName(entrada.Caminho);
        using var trava = ArquivoSeguro.Travar(entrada.Caminho);
        using var area = AreaDeTrabalho.Criar();

        // O QPDF não abre caminhos longos nem nomes com emoji: nesses casos lê uma cópia. O
        // resultado nasce na pasta de trabalho e só vai para o destino depois de conferido.
        var temporario = area.Novo("reparado.pdf");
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

            // Código 0: sem problemas. Código 3: havia problemas e foram contornados. Outros: falhou.
            var resultado = MotoresExternos.ExecutarComSenha(qpdf, entrada.Senha, ["--", origem, temporario], cancelamento, temporario);
            if (MotoresExternos.SenhaRecusada(resultado))
            {
                // Senha que o leitor do app aceita e o QPDF não: é o símbolo na proteção antiga.
                if (!string.IsNullOrEmpty(entrada.Senha) && AbreNoLeitor(entrada))
                {
                    throw new ErroPdfException(
                        $"A senha de \"{nome}\" não foi aceita. Se ela estiver certa e tiver um símbolo como € ou –, esta ferramenta não consegue usá-la na proteção antiga desse arquivo: tire a senha no programa que criou o arquivo e tente de novo.");
                }

                throw new SenhaNecessariaException(entrada.Caminho);
            }

            if (resultado.Codigo is not (0 or 3) || !File.Exists(temporario) || new FileInfo(temporario).Length == 0)
            {
                throw new ErroPdfException(
                    $"Não foi possível reparar \"{nome}\". O arquivo está danificado demais ou não é um PDF.",
                    new InvalidOperationException(resultado.Mensagens));
            }

            if (resultado.Mensagens.Contains("unable to find trailer dictionary", StringComparison.OrdinalIgnoreCase))
            {
                // O arquivo perdeu o final. O QPDF remonta o que acha, mas o conteúdo pode ter ficado
                // ilegível (num arquivo com senha, a parte que guardava a proteção se foi).
                var conferencia = MotoresExternos.Executar(qpdf, ["--check", "--", temporario], cancelamento);
                if (conferencia.Codigo is not (0 or 3))
                {
                    throw new ErroPdfException(
                        $"Não foi possível reparar \"{nome}\": o arquivo perdeu o final e o conteúdo das páginas não pôde ser lido. Se ele era protegido por senha, a parte que guarda a proteção se perdeu; baixe ou peça o arquivo de novo.",
                        new InvalidOperationException(conferencia.Mensagens));
                }

                // O QPDF deixa o fecho do arquivo incompleto nesse caso; a regravação o escreve inteiro.
                // (Aqui o resultado nunca tem senha: a proteção estava no final que se perdeu.)
                var limpo = area.Novo("limpo.pdf");
                try
                {
                    using (var documento = PdfSharp.Pdf.IO.PdfReader.Open(temporario, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify))
                    {
                        documento.Save(limpo);
                    }

                    File.Move(limpo, temporario, overwrite: true);
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
                {
                    throw new ErroPdfException($"Não foi possível reparar \"{nome}\": o que restou do arquivo não forma um PDF legível.", ex);
                }
            }

            // Só vale como reparado se o resultado abre de verdade e tem páginas.
            int paginas;
            try
            {
                paginas = OrganizadorPdf.Inspecionar(new ArquivoPdf(temporario, entrada.Senha)).Paginas;
            }
            catch (SenhaNecessariaException ex) when (ex.SoRestricoes)
            {
                // Só há restrições do autor, que o reparo mantém: o QPDF conta as páginas sem a senha dele.
                paginas = ContarPeloQpdf(qpdf, temporario, entrada.Senha, area.Novo("sem-uso.pdf"), cancelamento);
                if (paginas < 1)
                {
                    throw new ErroPdfException($"Não foi possível reparar \"{nome}\": o que restou do arquivo não forma um PDF legível.", ex);
                }
            }
            catch (SenhaNecessariaException ex)
            {
                // Cita o arquivo do usuário, e não a cópia de trabalho.
                throw new SenhaNecessariaException(entrada.Caminho, ex);
            }
            catch (ErroPdfException ex)
            {
                throw new ErroPdfException(
                    $"Não foi possível reparar \"{nome}\": o que restou do arquivo não forma um PDF legível.", ex);
            }

            ArquivoSeguro.Trazer(temporario, destino);

            // O nome da cópia de trabalho não interessa a quem lê os avisos.
            var avisos = resultado.Codigo == 3 ? resultado.Mensagens.Replace(origem, nome, StringComparison.OrdinalIgnoreCase) : "";
            return new ResultadoReparo(paginas, avisos);
        }
        finally
        {
            ArquivoSeguro.Apagar(temporario);
        }
    }
}

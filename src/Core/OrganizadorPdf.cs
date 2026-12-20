using PdfSharp;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace MultitarefaPdf.Core;

/// <summary>Um arquivo de entrada e, se ele for protegido, a senha informada pelo usuário.</summary>
public sealed record ArquivoPdf(string Caminho, string? Senha = null);

/// <summary>
/// O que se sabe de um PDF depois de abri-lo. <see cref="Protegido"/> indica senha ou restrições
/// (impressão, cópia); os arquivos gerados a partir dele saem sem essa proteção.
/// </summary>
public sealed record InfoPdf(int Paginas, bool Protegido);

/// <summary>
/// Ferramentas do módulo Organizar: juntar, dividir, extrair, excluir, reordenar e girar páginas.
/// Todas gravam um arquivo novo; o original nunca é alterado.
/// </summary>
/// <remarks>
/// Girar e reordenar mantêm todas as páginas, então preservam o documento inteiro (formulário,
/// marcadores, título). As demais copiam só as páginas escolhidas para um documento novo:
/// levam título e autor, mas não marcadores nem campos de formulário preenchíveis.
/// </remarks>
public static class OrganizadorPdf
{
    static OrganizadorPdf()
    {
        // O PDFsharp 6.5+ é AGPL-3.0 e exige esta declaração. O app é distribuído sob AGPL-3.0.
        PdfSharpLicense.SetAgplLicense();
    }

    /// <summary>Número de páginas do documento.</summary>
    public static int ContarPaginas(ArquivoPdf arquivo) => Inspecionar(arquivo).Paginas;

    /// <summary>Abre o documento e informa o número de páginas e se ele é protegido.</summary>
    public static InfoPdf Inspecionar(ArquivoPdf arquivo) => Executar(() =>
    {
        using var origem = Abrir(arquivo, PdfDocumentOpenMode.Import);
        return new InfoPdf(origem.Documento.PageCount, TemCriptografia(origem.Fluxo));
    });

    /// <summary>Junta os arquivos, na ordem dada, num único PDF.</summary>
    public static void Juntar(IReadOnlyList<ArquivoPdf> entradas, string saida) => Executar(() =>
    {
        if (entradas.Count < 2)
        {
            throw new ErroPdfException("Escolha pelo menos dois arquivos para juntar.");
        }

        RecusarSaidaIgualAEntrada(saida, entradas.Select(e => e.Caminho));

        // As entradas ficam abertas até o fim da gravação: assim o Windows impede que o
        // resultado substitua uma delas, mesmo que o caminho de saída seja outro nome do mesmo arquivo.
        var abertas = new List<Origem>();
        try
        {
            using var resultado = new PdfDocument();
            var primeiraMarca = 1;
            var marcas = new List<int>();
            foreach (var entrada in entradas)
            {
                var origem = Abrir(entrada, PdfDocumentOpenMode.Import);
                abertas.Add(origem);
                if (abertas.Count == 1)
                {
                    CopiarInformacoes(origem.Documento, resultado);
                }

                MarcarPaginas(origem.Documento, primeiraMarca);
                primeiraMarca += origem.Documento.PageCount;
                for (var i = 0; i < origem.Documento.PageCount; i++)
                {
                    resultado.AddPage(origem.Documento.Pages[i]);
                    marcas.Add(primeiraMarca - origem.Documento.PageCount + i);
                }
            }

            AjustarReferenciasEntrePaginas(resultado, marcas);
            Gravar(resultado, saida);
        }
        finally
        {
            foreach (var origem in abertas)
            {
                origem.Dispose();
            }
        }

        return 0;
    });

    /// <summary>
    /// Cria um PDF só com as páginas indicadas (números começando em 1), na ordem dada.
    /// </summary>
    public static void Extrair(ArquivoPdf entrada, IReadOnlyList<int> paginas, string saida) => Executar(() =>
    {
        if (paginas.Count == 0)
        {
            throw new ErroPdfException("Escolha pelo menos uma página.");
        }

        RecusarSaidaIgualAEntrada(saida, [entrada.Caminho]);
        using var origem = Abrir(entrada, PdfDocumentOpenMode.Import);
        ValidarPaginas(paginas, origem.Documento.PageCount);

        using var resultado = Montar(origem.Documento, paginas);
        Gravar(resultado, saida);
        return 0;
    });

    /// <summary>
    /// Reordena o documento. <paramref name="novaOrdem"/> precisa conter cada página exatamente uma vez.
    /// </summary>
    public static void Reordenar(ArquivoPdf entrada, IReadOnlyList<int> novaOrdem, string saida) => Executar(() =>
    {
        RecusarSaidaIgualAEntrada(saida, [entrada.Caminho]);
        using var origem = AbrirParaManterTudo(entrada);
        var documento = origem.Documento;
        var total = documento.PageCount;
        if (novaOrdem.Count != total || novaOrdem.Distinct().Count() != total)
        {
            throw new ErroPdfException($"A nova ordem precisa conter cada uma das {total} páginas exatamente uma vez.");
        }

        ValidarPaginas(novaOrdem, total);

        if (!origem.Editavel)
        {
            using var resultado = Montar(documento, novaOrdem);
            Gravar(resultado, saida);
            return 0;
        }

        // Leva cada página para o seu lugar, da primeira à última posição.
        var atual = Enumerable.Range(1, total).ToList();
        for (var destino = 0; destino < total; destino++)
        {
            var posicao = atual.IndexOf(novaOrdem[destino]);
            if (posicao != destino)
            {
                documento.Pages.MovePage(posicao, destino);
                atual.RemoveAt(posicao);
                atual.Insert(destino, novaOrdem[destino]);
            }
        }

        Gravar(documento, saida);
        return 0;
    });

    /// <summary>Cria um PDF sem as páginas indicadas (números começando em 1).</summary>
    public static void Excluir(ArquivoPdf entrada, IReadOnlyCollection<int> paginas, string saida) => Executar(() =>
    {
        RecusarSaidaIgualAEntrada(saida, [entrada.Caminho]);
        using var origem = Abrir(entrada, PdfDocumentOpenMode.Import);
        var total = origem.Documento.PageCount;
        ValidarPaginas(paginas, total);

        var remover = paginas.ToHashSet();
        if (remover.Count >= total)
        {
            throw new ErroPdfException("Não é possível excluir todas as páginas do documento.");
        }

        var manter = Enumerable.Range(1, total).Where(p => !remover.Contains(p)).ToList();
        using var resultado = Montar(origem.Documento, manter);
        Gravar(resultado, saida);
        return 0;
    });

    /// <summary>
    /// Divide o documento em partes de <paramref name="paginasPorParte"/> páginas.
    /// Devolve os arquivos criados em <paramref name="pastaSaida"/>, na ordem.
    /// </summary>
    /// <exception cref="ArquivosExistentesException">
    /// Já há arquivos com os nomes das partes e <paramref name="sobrescrever"/> é falso.
    /// </exception>
    public static IReadOnlyList<string> DividirACada(ArquivoPdf entrada, int paginasPorParte, string pastaSaida, bool sobrescrever = false)
    {
        if (paginasPorParte < 1)
        {
            throw new ErroPdfException("O número de páginas por parte precisa ser pelo menos 1.");
        }

        return Dividir(entrada, pastaSaida, sobrescrever, total =>
        {
            var porParte = Math.Min(paginasPorParte, total);
            var grupos = new List<IReadOnlyList<int>>();
            for (var inicio = 1; inicio <= total; inicio += porParte)
            {
                var fim = Math.Min(inicio + porParte - 1, total);
                grupos.Add(Enumerable.Range(inicio, fim - inicio + 1).ToList());
            }

            return grupos;
        });
    }

    /// <summary>
    /// Divide o documento em um arquivo por intervalo. Cada intervalo usa o formato de
    /// <see cref="IntervaloPaginas"/>, por exemplo "1-3" e "4-".
    /// </summary>
    /// <exception cref="ArquivosExistentesException">
    /// Já há arquivos com os nomes das partes e <paramref name="sobrescrever"/> é falso.
    /// </exception>
    public static IReadOnlyList<string> DividirPorIntervalos(ArquivoPdf entrada, IReadOnlyList<string> intervalos, string pastaSaida, bool sobrescrever = false)
    {
        if (intervalos.Count == 0)
        {
            throw new ErroPdfException("Informe pelo menos um intervalo de páginas.");
        }

        return Dividir(entrada, pastaSaida, sobrescrever, total =>
        {
            try
            {
                return intervalos.Select(i => IntervaloPaginas.Interpretar(i, total)).ToList();
            }
            catch (FormatException ex)
            {
                throw new ErroPdfException(ex.Message, ex);
            }
        });
    }

    /// <summary>
    /// Gira as páginas indicadas em 90, 180 ou 270 graus no sentido horário.
    /// Com <paramref name="paginas"/> nulo, gira o documento inteiro.
    /// </summary>
    public static void Girar(ArquivoPdf entrada, IReadOnlyCollection<int>? paginas, int graus, string saida) => Executar(() =>
    {
        if (graus is not (90 or 180 or 270))
        {
            throw new ErroPdfException("O giro precisa ser de 90, 180 ou 270 graus.");
        }

        RecusarSaidaIgualAEntrada(saida, [entrada.Caminho]);
        using var origem = AbrirParaManterTudo(entrada);
        var total = origem.Documento.PageCount;
        if (paginas is not null)
        {
            ValidarPaginas(paginas, total);
        }

        var girar = paginas?.ToHashSet();
        var resultado = origem.Editavel ? origem.Documento : Montar(origem.Documento, Enumerable.Range(1, total).ToList());
        try
        {
            for (var i = 0; i < total; i++)
            {
                if (girar is null || girar.Contains(i + 1))
                {
                    var pagina = resultado.Pages[i];
                    pagina.Rotate = (((pagina.Rotate + graus) % 360) + 360) % 360;
                }
            }

            Gravar(resultado, saida);
        }
        finally
        {
            if (!origem.Editavel)
            {
                resultado.Dispose();
            }
        }

        return 0;
    });

    // Dividir ---------------------------------------------------------------------------

    private static IReadOnlyList<string> Dividir(
        ArquivoPdf entrada,
        string pastaSaida,
        bool sobrescrever,
        Func<int, List<IReadOnlyList<int>>> calcularGrupos) => Executar(() =>
    {
        using var origem = Abrir(entrada, PdfDocumentOpenMode.Import);
        var grupos = calcularGrupos(origem.Documento.PageCount);
        foreach (var grupo in grupos)
        {
            ValidarPaginas(grupo, origem.Documento.PageCount);
        }

        string pasta;
        try
        {
            pasta = Path.GetFullPath(pastaSaida);
            Directory.CreateDirectory(pasta);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível usar a pasta \"{pastaSaida}\": {ex.Message}", ex);
        }

        var nomeBase = Path.GetFileNameWithoutExtension(entrada.Caminho);
        var digitos = Math.Max(2, grupos.Count.ToString().Length);
        var destinos = Enumerable.Range(1, grupos.Count)
            .Select(n => Path.Combine(pasta, $"{nomeBase}_parte{n.ToString().PadLeft(digitos, '0')}.pdf"))
            .ToList();

        RecusarSaidaIgualAEntrada(destinos, [entrada.Caminho]);
        var existentes = destinos.Where(File.Exists).ToList();
        if (existentes.Count > 0 && !sobrescrever)
        {
            throw new ArquivosExistentesException(existentes);
        }

        // Gera todas as partes em arquivos temporários e só depois dá os nomes finais,
        // para que uma falha no meio não deixe um conjunto pela metade.
        var temporarios = new List<string>();
        var movidos = new List<string>();
        try
        {
            foreach (var grupo in grupos)
            {
                using var parte = Montar(origem.Documento, grupo);
                temporarios.Add(GravarTemporario(parte, pasta));
            }

            for (var i = 0; i < destinos.Count; i++)
            {
                Mover(temporarios[i], destinos[i]);
                movidos.Add(destinos[i]);
            }
        }
        catch
        {
            foreach (var movido in movidos)
            {
                ApagarSemFalhar(movido);
            }

            throw;
        }
        finally
        {
            foreach (var temporario in temporarios)
            {
                ApagarSemFalhar(temporario);
            }
        }

        return (IReadOnlyList<string>)destinos;
    });

    // Leitura ---------------------------------------------------------------------------

    /// <summary>Um documento aberto e o arquivo dele, mantido aberto para leitura até o descarte.</summary>
    internal sealed class Origem(FileStream fluxo, PdfDocument documento, bool editavel) : IDisposable
    {
        public FileStream Fluxo { get; } = fluxo;

        public PdfDocument Documento { get; } = documento;

        /// <summary>Verdadeiro se o documento foi aberto inteiro para alteração, e não só para copiar páginas.</summary>
        public bool Editavel { get; } = editavel;

        public void Dispose()
        {
            Documento.Dispose();
            Fluxo.Dispose();
        }
    }

    /// <summary>
    /// Abre o documento inteiro para alteração, o que preserva formulário, marcadores e metadados.
    /// PDF protegido não pode ser aberto assim; nesse caso abre só para copiar as páginas.
    /// </summary>
    internal static Origem AbrirParaManterTudo(ArquivoPdf arquivo)
    {
        // Decide o modo antes de interpretar o arquivo, para não ler um PDF grande duas vezes.
        var protegido = true;
        try
        {
            using var fluxo = new FileStream(arquivo.Caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
            protegido = TemCriptografia(fluxo);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            // Abrir, logo abaixo, traduz o problema numa mensagem para o usuário.
        }

        return Abrir(arquivo, protegido ? PdfDocumentOpenMode.Import : PdfDocumentOpenMode.Modify);
    }

    private static Origem Abrir(ArquivoPdf arquivo, PdfDocumentOpenMode modo)
    {
        var nome = NomeDe(arquivo.Caminho);
        FileStream fluxo;
        try
        {
            // FileShare.Read: outros programas podem ler, mas ninguém (nem este app) grava por cima.
            fluxo = new FileStream(arquivo.Caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ErroPdfException($"Não encontrei o arquivo \"{arquivo.Caminho}\".", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ErroPdfException($"Sem permissão para ler \"{nome}\".", ex);
        }
        catch (IOException ex)
        {
            throw new ErroPdfException($"Não foi possível abrir \"{nome}\". Feche o arquivo em outros programas e tente de novo.", ex);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new ErroPdfException($"O caminho \"{arquivo.Caminho}\" não é válido.", ex);
        }

        try
        {
            if (TemCriptografia(fluxo) && AbreSemSenha(arquivo.Caminho) && !TemSenhaDoAutor(arquivo))
            {
                throw new SenhaNecessariaException(arquivo.Caminho, soRestricoes: true);
            }

            var documento = string.IsNullOrEmpty(arquivo.Senha)
                ? PdfReader.Open(fluxo, modo)
                : PdfReader.Open(fluxo, arquivo.Senha, modo);
            if (documento.PageCount == 0)
            {
                documento.Dispose();
                throw new ErroPdfException($"\"{nome}\" não tem páginas ou está corrompido.");
            }

            return new Origem(fluxo, documento, modo == PdfDocumentOpenMode.Modify);
        }
        catch (PdfReaderException ex) when (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            fluxo.Dispose();
            throw new SenhaNecessariaException(arquivo.Caminho, ex);
        }
        catch (ErroPdfException)
        {
            fluxo.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // O leitor de PDF lança tipos variados para arquivos danificados; todos viram a mesma mensagem.
            fluxo.Dispose();
            throw new ErroPdfException($"Não foi possível ler \"{nome}\". O arquivo pode estar corrompido, incompleto ou não ser um PDF.", ex);
        }
    }

    /// <summary>Verdadeiro se o PDF protegido abre sem senha, ou seja, só tem restrições do autor.</summary>
    private static bool AbreSemSenha(string caminho)
    {
        try
        {
            using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var documento = PdfReader.Open(fluxo, PdfDocumentOpenMode.Import);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Exige senha para abrir, ou está danificado; a abertura principal trata os dois casos.
            return false;
        }
    }

    /// <summary>Só a senha do autor permite abrir o documento para alteração.</summary>
    private static bool TemSenhaDoAutor(ArquivoPdf arquivo)
    {
        if (string.IsNullOrEmpty(arquivo.Senha))
        {
            return false;
        }

        try
        {
            using var fluxo = new FileStream(arquivo.Caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var documento = PdfReader.Open(fluxo, arquivo.Senha, PdfDocumentOpenMode.Modify);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// Procura a marca /Encrypt, que todo PDF com senha ou restrições traz fora das partes compactadas.
    /// </summary>
    private static bool TemCriptografia(FileStream fluxo)
    {
        ReadOnlySpan<byte> marca = "/Encrypt"u8;
        var posicaoOriginal = fluxo.Position;
        try
        {
            fluxo.Position = 0;
            var bloco = new byte[1 << 16];
            var sobra = 0;
            int lidos;
            while ((lidos = fluxo.Read(bloco, sobra, bloco.Length - sobra)) > 0)
            {
                var tamanho = sobra + lidos;
                if (bloco.AsSpan(0, tamanho).IndexOf(marca) >= 0)
                {
                    return true;
                }

                // Guarda o fim do bloco para achar a marca que caia na emenda entre dois blocos.
                sobra = Math.Min(marca.Length - 1, tamanho);
                bloco.AsSpan(tamanho - sobra, sobra).CopyTo(bloco);
            }

            return false;
        }
        finally
        {
            fluxo.Position = posicaoOriginal;
        }
    }

    private static void ValidarPaginas(IEnumerable<int> paginas, int total)
    {
        foreach (var pagina in paginas)
        {
            if (pagina < 1 || pagina > total)
            {
                throw new ErroPdfException($"A página {pagina} não existe. O documento tem {total} página(s).");
            }
        }
    }

    // Montagem ------------------------------------------------------------------------

    /// <summary>Documento novo com as páginas indicadas de <paramref name="origem"/>, na ordem dada.</summary>
    internal static PdfDocument Montar(PdfDocument origem, IReadOnlyList<int> paginas)
    {
        var resultado = new PdfDocument();
        try
        {
            CopiarInformacoes(origem, resultado);
            MarcarPaginas(origem, 1);
            foreach (var pagina in paginas)
            {
                resultado.AddPage(origem.Pages[pagina - 1]);
            }

            AjustarReferenciasEntrePaginas(resultado, paginas);
            return resultado;
        }
        catch
        {
            resultado.Dispose();
            throw;
        }
    }

    private static void CopiarInformacoes(PdfDocument origem, PdfDocument resultado)
    {
        try
        {
            resultado.Info.Title = origem.Info.Title;
            resultado.Info.Author = origem.Info.Author;
            resultado.Info.Subject = origem.Info.Subject;
            resultado.Info.Keywords = origem.Info.Keywords;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Metadados ilegíveis não impedem a operação.
        }
    }

    /// <summary>Chave provisória que identifica de qual página da origem veio cada cópia.</summary>
    private const string Marca = "/MTPdfOrigem";

    /// <summary>
    /// Numera as páginas da origem (só na memória; o arquivo não muda), para que depois da cópia
    /// seja possível saber a qual página do resultado corresponde cada referência.
    /// </summary>
    private static void MarcarPaginas(PdfDocument origem, int primeiraMarca)
    {
        for (var i = 0; i < origem.PageCount; i++)
        {
            origem.Pages[i].Elements.SetInteger(Marca, primeiraMarca + i);
        }
    }

    /// <summary>
    /// Ao copiar uma página, o PDFsharp traz junto tudo o que ela referencia. Um link interno ou um
    /// marcador de artigo que aponte para outra página arrasta uma cópia inteira dessa página para
    /// dentro do arquivo novo, invisível mas recuperável. Aqui cada referência dessas é religada à
    /// página correspondente do resultado, se ela também foi copiada, ou cortada, se não foi.
    /// As cópias que sobram soltas são descartadas na gravação.
    /// </summary>
    private static void AjustarReferenciasEntrePaginas(PdfDocument resultado, IReadOnlyList<int> marcas)
    {
        var paginasDoResultado = new HashSet<PdfObjectID>();
        var paginaPorMarca = new Dictionary<int, PdfReference>();
        var pendentes = new Stack<PdfObject>();
        for (var i = 0; i < resultado.PageCount; i++)
        {
            // A cópia que vira página do resultado perde a marca; a ordem de inclusão diz de onde ela veio.
            var pagina = resultado.Pages[i];
            if (pagina.Reference is not null)
            {
                paginasDoResultado.Add(pagina.Reference.ObjectID);
                paginaPorMarca.TryAdd(marcas[i], pagina.Reference);
            }

            pendentes.Push(pagina);
        }

        var visitados = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var linksCortados = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);

        // Devolve falso se o item não aponta para uma página de fora. Se aponta, "substituta" é a
        // página do resultado que corresponde a ela, ou nulo se essa página não foi copiada.
        bool ApontaParaPaginaDeFora(PdfItem? item, out PdfReference? substituta)
        {
            substituta = null;
            if (item is not PdfReference { Value: PdfDictionary alvo } referencia
                || alvo.Elements.GetName("/Type") != "/Page"
                || paginasDoResultado.Contains(referencia.ObjectID))
            {
                return false;
            }

            if (alvo.Elements.ContainsKey(Marca))
            {
                paginaPorMarca.TryGetValue(alvo.Elements.GetInteger(Marca), out substituta);
            }

            return true;
        }

        void Seguir(PdfItem? item)
        {
            var alvo = item is PdfReference referencia ? referencia.Value : item as PdfObject;
            if (alvo is PdfDictionary or PdfArray)
            {
                pendentes.Push(alvo);
            }
        }

        while (pendentes.Count > 0)
        {
            var objeto = pendentes.Pop();
            if (!visitados.Add(objeto))
            {
                continue;
            }

            if (objeto is PdfDictionary dicionario)
            {
                foreach (var chave in dicionario.Elements.Keys.ToArray())
                {
                    var item = dicionario.Elements[chave];
                    if (!ApontaParaPaginaDeFora(item, out var substituta))
                    {
                        Seguir(item);
                    }
                    else if (substituta is not null)
                    {
                        dicionario.Elements[chave] = substituta;
                    }
                    else
                    {
                        dicionario.Elements.Remove(chave);
                        linksCortados.Add(dicionario);
                    }
                }
            }
            else if (objeto is PdfArray lista)
            {
                for (var i = 0; i < lista.Elements.Count; i++)
                {
                    var item = lista.Elements[i];
                    if (!ApontaParaPaginaDeFora(item, out var substituta))
                    {
                        Seguir(item);
                    }
                    else if (substituta is not null)
                    {
                        lista.Elements[i] = substituta;
                    }
                    else
                    {
                        lista.Elements[i] = PdfNull.Value;
                        linksCortados.Add(lista);
                    }
                }
            }
        }

        if (linksCortados.Count > 0)
        {
            RemoverLinksSemDestino(resultado, linksCortados);
        }

    }
    /// <summary>Tira das páginas os links cujo destino acabou de ser cortado, para não ficarem clicáveis e mortos.</summary>
    private static void RemoverLinksSemDestino(PdfDocument resultado, HashSet<PdfObject> cortados)
    {
        static PdfObject? Objeto(PdfItem? item) => item is PdfReference referencia ? referencia.Value : item as PdfObject;

        foreach (var pagina in resultado.Pages)
        {
            if (Objeto(pagina.Elements["/Annots"]) is not PdfArray anotacoes)
            {
                continue;
            }

            for (var i = anotacoes.Elements.Count - 1; i >= 0; i--)
            {
                if (Objeto(anotacoes.Elements[i]) is not PdfDictionary anotacao || anotacao.Elements.GetName("/Subtype") != "/Link")
                {
                    continue;
                }

                var destino = Objeto(anotacao.Elements["/Dest"]);
                var acao = Objeto(anotacao.Elements["/A"]) as PdfDictionary;
                var destinoDaAcao = acao is null ? null : Objeto(acao.Elements["/D"]);
                if ((destino is not null && cortados.Contains(destino)) || (destinoDaAcao is not null && cortados.Contains(destinoDaAcao)))
                {
                    anotacoes.Elements.RemoveAt(i);
                }
            }
        }
    }

    // Gravação ------------------------------------------------------------------------

    /// <summary>
    /// Grava num arquivo temporário e só então move para o destino, para que uma falha
    /// no meio não deixe um PDF pela metade.
    /// </summary>
    internal static void Gravar(PdfDocument documento, string saida)
    {
        string destino;
        string pasta;
        try
        {
            destino = Path.GetFullPath(saida);
            pasta = Path.GetDirectoryName(destino) ?? throw new ArgumentException("Caminho sem pasta.");
            Directory.CreateDirectory(pasta);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível gravar em \"{saida}\": {ex.Message}", ex);
        }

        var temporario = GravarTemporario(documento, pasta);
        try
        {
            Mover(temporario, destino);
        }
        finally
        {
            ApagarSemFalhar(temporario);
        }
    }

    private static string GravarTemporario(PdfDocument documento, string pasta)
    {
        // Nome curto e independente do destino, para não estourar o limite de tamanho de nome.
        var temporario = Path.Combine(pasta, $"~mtpdf{Guid.NewGuid():N}.tmp");
        try
        {
            documento.Save(temporario);
            return temporario;
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            ApagarSemFalhar(temporario);
            throw new ErroPdfException($"Não foi possível gravar na pasta \"{pasta}\": {ex.Message}", ex);
        }
        catch
        {
            ApagarSemFalhar(temporario);
            throw;
        }
    }

    private static void Mover(string temporario, string destino)
    {
        try
        {
            File.Move(temporario, destino, overwrite: true);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            throw new ErroPdfException(
                $"Não foi possível gravar \"{NomeDe(destino)}\". Confira se ele não está aberto em outro programa e se não é o próprio arquivo de entrada.", ex);
        }
    }

    internal static void RecusarSaidaIgualAEntrada(string saida, IEnumerable<string> entradas) =>
        RecusarSaidaIgualAEntrada([saida], entradas);

    /// <summary>
    /// Mensagem clara para o caso comum. Caminhos diferentes para o mesmo arquivo (unidade mapeada,
    /// atalho de rede) escapam desta comparação e são barrados pelo arquivo de entrada mantido aberto.
    /// </summary>
    private static void RecusarSaidaIgualAEntrada(IEnumerable<string> saidas, IEnumerable<string> entradas)
    {
        try
        {
            var completas = entradas.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (saidas.Any(s => completas.Contains(Path.GetFullPath(s))))
            {
                throw new ErroPdfException("O arquivo de saída não pode ser o mesmo arquivo de entrada. Escolha outro nome.");
            }
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            // Caminho inválido: o erro certo aparece ao abrir ou ao gravar.
        }
    }

    private static void ApagarSemFalhar(string caminho)
    {
        try
        {
            File.Delete(caminho);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            // Não deixa a limpeza esconder o erro original.
        }
    }

    private static bool EhErroDeArquivo(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    private static string NomeDe(string caminho)
    {
        try
        {
            return Path.GetFileName(caminho);
        }
        catch (ArgumentException)
        {
            return caminho;
        }
    }

    /// <summary>
    /// Garante que só <see cref="ErroPdfException"/> saia do módulo: um PDF danificado pode fazer
    /// o leitor falhar de formas imprevistas em qualquer etapa.
    /// </summary>
    internal static T Executar<T>(Func<T> acao)
    {
        try
        {
            return acao();
        }
        catch (Exception ex) when (ex is not (ErroPdfException or OutOfMemoryException))
        {
            throw new ErroPdfException("Não foi possível processar o arquivo. Ele pode estar danificado.", ex);
        }
    }
}

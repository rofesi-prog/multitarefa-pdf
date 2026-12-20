using System.Diagnostics;
using System.Text;

namespace MultitarefaPdf.Core;

/// <summary>
/// Localiza e executa os programas que acompanham o app (Ghostscript e QPDF).
/// Eles rodam como processos separados, sem janela, e só leem e gravam os arquivos indicados.
/// </summary>
public static class MotoresExternos
{
    /// <summary>
    /// Pasta que contém "gs" e "qpdf". No app instalado é a pasta "motores" ao lado do executável.
    /// Pode ser definida para testes; sem definição, é procurada automaticamente.
    /// </summary>
    public static string? Pasta { get; set; }

    public static string Ghostscript => Localizar(Path.Combine("gs", "bin", "gswin64c.exe"), "Ghostscript");

    public static string Qpdf => Localizar(Path.Combine("qpdf", "bin", "qpdf.exe"), "QPDF");

    private static string Localizar(string relativo, string nome)
    {
        foreach (var pasta in Candidatas())
        {
            var caminho = Path.Combine(pasta, relativo);
            if (File.Exists(caminho))
            {
                return caminho;
            }
        }

        throw new ErroPdfException($"Não encontrei o componente {nome}, que faz parte do app. Reinstale o app para corrigir.");
    }

    private static IEnumerable<string> Candidatas()
    {
        if (!string.IsNullOrEmpty(Pasta))
        {
            yield return Pasta;
        }

        yield return Path.Combine(AppContext.BaseDirectory, "motores");

        // Durante o desenvolvimento os motores ficam em ".tools\motores", na raiz do repositório.
        for (var pasta = new DirectoryInfo(AppContext.BaseDirectory); pasta is not null; pasta = pasta.Parent)
        {
            yield return Path.Combine(pasta.FullName, ".tools", "motores");
        }
    }

    /// <summary>
    /// Monta o argumento de saída do Ghostscript. Ele trata "%" no caminho como marcador de número
    /// de página, então o "%" de nomes de pasta e de arquivo é dobrado; o do
    /// <paramref name="modelo"/> (por exemplo "p-%03d.png") fica como está.
    /// </summary>
    internal static string SaidaDoGhostscript(string pasta, string modelo) =>
        "-sOutputFile=" + Path.Combine(pasta.Replace("%", "%%"), modelo);

    /// <summary>Resultado de uma execução: código de saída e o que o programa escreveu.</summary>
    internal sealed record Resultado(int Codigo, string Mensagens);

    /// <summary>Executa o programa e espera terminar. O cancelamento encerra o processo.</summary>
    /// <param name="entrada">Texto entregue ao programa pela entrada padrão (usado para senhas, que assim não vão para a linha de comando nem para o disco).</param>
    internal static bool SenhaRecusada(Resultado resultado) =>
        resultado.Mensagens.Contains("invalid password", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Roda o QPDF entregando a senha do arquivo pela entrada padrão, e não pela linha de comando,
    /// que outros programas veem. Se a senha for recusada, tenta a forma uniformizada dela: os
    /// leitores tratam "ª" e "a" como iguais nas proteções novas, e o QPDF não.
    /// </summary>
    internal static Resultado ExecutarComSenha(string qpdf, string? senha, IReadOnlyList<string> argumentos, CancellationToken cancelamento, string saida)
    {
        if (string.IsNullOrEmpty(senha))
        {
            return Executar(qpdf, argumentos, cancelamento);
        }

        var resultado = Executar(qpdf, ["@-", .. argumentos], cancelamento, "--password=" + senha + "\n");
        var uniforme = senha.Normalize(NormalizationForm.FormKC);
        if (SenhaRecusada(resultado) && uniforme != senha)
        {
            ArquivoSeguro.Apagar(saida);
            resultado = Executar(qpdf, ["@-", .. argumentos], cancelamento, "--password=" + uniforme + "\n");
        }

        return resultado;
    }

    internal static Resultado Executar(string programa, IEnumerable<string> argumentos, CancellationToken cancelamento, string? entrada = null)
    {
        var inicio = new ProcessStartInfo(programa)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = entrada is not null,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(programa)!,
        };
        foreach (var argumento in argumentos)
        {
            inicio.ArgumentList.Add(argumento);
        }

        Process processo;
        try
        {
            processo = Process.Start(inicio) ?? throw new InvalidOperationException("O processo não iniciou.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            throw new ErroPdfException($"Não foi possível iniciar o componente {Path.GetFileName(programa)}: {ex.Message}", ex);
        }

        using (processo)
        {
            ProcessosFilhos.Vincular(processo);
            var mensagens = new StringBuilder();
            void Guardar(object _, DataReceivedEventArgs e)
            {
                if (e.Data is not null)
                {
                    lock (mensagens)
                    {
                        // Um PDF muito danificado pode gerar milhares de avisos; o começo basta.
                        if (mensagens.Length < 8000)
                        {
                            mensagens.AppendLine(e.Data);
                        }
                    }
                }
            }

            processo.OutputDataReceived += Guardar;
            processo.ErrorDataReceived += Guardar;
            processo.BeginOutputReadLine();
            processo.BeginErrorReadLine();
            if (entrada is not null)
            {
                try
                {
                    using var escrita = processo.StandardInput.BaseStream;
                    escrita.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(entrada));
                }
                catch (IOException)
                {
                    // O programa terminou sem ler tudo; o código de saída dirá o que houve.
                }
            }


            using var registro = cancelamento.Register(() =>
            {
                try
                {
                    processo.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // O processo já tinha terminado.
                }
            });

            processo.WaitForExit();
            cancelamento.ThrowIfCancellationRequested();
            lock (mensagens)
            {
                return new Resultado(processo.ExitCode, mensagens.ToString().Trim());
            }
        }
    }
}

/// <summary>Gravação segura: o resultado nasce num arquivo temporário e só então recebe o nome final.</summary>
internal static class ArquivoSeguro
{
    /// <summary>Prepara a pasta do destino e devolve o caminho completo dele.</summary>
    public static string PrepararDestino(string saida, IEnumerable<string> entradas)
    {
        try
        {
            var destino = Path.GetFullPath(saida);
            if (entradas.Any(e => string.Equals(Path.GetFullPath(e), destino, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ErroPdfException("O arquivo de saída não pode ser o mesmo arquivo de entrada. Escolha outro nome.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destino) ?? throw new ArgumentException("Caminho sem pasta."));
            return destino;
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível gravar em \"{saida}\": {ex.Message}", ex);
        }
    }

    public static string NovoTemporario(string destino) =>
        Path.Combine(Path.GetDirectoryName(destino)!, $"~mtpdf{Guid.NewGuid():N}.tmp");

    public static void Mover(string temporario, string destino)
    {
        try
        {
            File.Move(temporario, destino, overwrite: true);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            throw new ErroPdfException(
                $"Não foi possível gravar \"{Path.GetFileName(destino)}\". Confira se ele não está aberto em outro programa e se não é o próprio arquivo de entrada.", ex);
        }
    }

    /// <summary>
    /// Leva um arquivo pronto, que pode estar em outro disco, até <paramref name="destino"/>:
    /// primeiro para um nome temporário na pasta de destino, depois para o nome final.
    /// </summary>
    public static void Trazer(string origem, string destino)
    {
        var temporario = NovoTemporario(destino);
        try
        {
            File.Move(origem, temporario, overwrite: true);
            File.Move(temporario, destino, overwrite: true);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            Apagar(temporario);
            throw new ErroPdfException(
                $"Não foi possível gravar \"{Path.GetFileName(destino)}\". Confira se ele não está aberto em outro programa, se há espaço no disco e se você pode gravar nessa pasta.", ex);
        }
    }

    public static void Apagar(string caminho)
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

    /// <summary>
    /// Abre a entrada só para leitura e a mantém aberta: enquanto isso o Windows impede que
    /// qualquer programa, inclusive este, grave por cima dela.
    /// </summary>
    public static FileStream Travar(string caminho)
    {
        try
        {
            return new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ErroPdfException($"Não encontrei o arquivo \"{caminho}\".", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ErroPdfException($"Sem permissão para ler \"{Path.GetFileName(caminho)}\".", ex);
        }
        catch (Exception ex) when (EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível abrir \"{Path.GetFileName(caminho)}\". Feche o arquivo em outros programas e tente de novo.", ex);
        }
    }

    public static bool EhErroDeArquivo(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;
}

/// <summary>
/// Pasta de trabalho na área temporária do Windows, com caminho curto e sem caracteres especiais.
/// O Ghostscript não abre caminhos longos nem nomes com emoji, e não aceita senha com acento em
/// PDFs antigos; por isso ele só trabalha aqui dentro, e o resultado é levado ao destino depois.
/// A pasta é apagada ao final.
/// </summary>
internal sealed class AreaDeTrabalho : IDisposable
{
    private static readonly string Raiz = Path.Combine(Path.GetTempPath(), "MultitarefaPDF");

    private AreaDeTrabalho(string pasta) => Pasta = pasta;

    public string Pasta { get; }

    public static AreaDeTrabalho Criar()
    {
        try
        {
            Directory.CreateDirectory(Raiz);
            ApagarSobras();
            var pasta = Path.Combine(Raiz, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pasta);
            return new AreaDeTrabalho(pasta);
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível usar a pasta temporária do Windows: {ex.Message}", ex);
        }
    }

    public string Novo(string nome) => Path.Combine(Pasta, nome);

    /// <summary>
    /// Devolve um caminho que o Ghostscript consegue abrir sem senha: o próprio arquivo, quando
    /// ele é simples, ou uma cópia aqui dentro (sem a proteção, quando há senha).
    /// </summary>
    public string PrepararEntrada(ArquivoPdf entrada, CancellationToken cancelamento)
    {
        try
        {
            var caminho = Path.GetFullPath(entrada.Caminho);
            var dificil = caminho.Length > 240 || caminho.Any(char.IsSurrogate);
            if (string.IsNullOrEmpty(entrada.Senha))
            {
                if (!dificil)
                {
                    return caminho;
                }

                var copia = Novo("entrada.pdf");
                File.Copy(caminho, copia, overwrite: true);
                return copia;
            }

            var origem = caminho;
            if (dificil)
            {
                origem = Novo("origem.pdf");
                File.Copy(caminho, origem, overwrite: true);
            }

            var livre = Novo("entrada.pdf");
            var resultado = MotoresExternos.ExecutarComSenha(MotoresExternos.Qpdf, entrada.Senha, ["--decrypt", "--", origem, livre], cancelamento, livre);
            if (MotoresExternos.SenhaRecusada(resultado))
            {
                throw new ErroPdfException(
                    $"A senha de \"{Path.GetFileName(entrada.Caminho)}\" não foi aceita. Se ela estiver certa e tiver um símbolo como € ou –, esta ferramenta não consegue usá-la na proteção antiga desse arquivo: tire a senha no programa que criou o arquivo e tente de novo.");
            }

            if (resultado.Codigo is not (0 or 3) || !File.Exists(livre))
            {
                throw new ErroPdfException(
                    $"Não foi possível abrir \"{Path.GetFileName(entrada.Caminho)}\" com a senha informada.",
                    new InvalidOperationException(resultado.Mensagens));
            }

            return livre;
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            throw new ErroPdfException($"Não foi possível preparar \"{Path.GetFileName(entrada.Caminho)}\": {ex.Message}", ex);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Pasta, recursive: true);
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            // Fica para a limpeza da próxima execução.
        }
    }

    /// <summary>Remove pastas de trabalho que sobraram de um encerramento forçado do app.</summary>
    private static void ApagarSobras()
    {
        try
        {
            foreach (var antiga in Directory.GetDirectories(Raiz))
            {
                if (Directory.GetCreationTimeUtc(antiga) < DateTime.UtcNow.AddHours(-12))
                {
                    Directory.Delete(antiga, recursive: true);
                }
            }
        }
        catch (Exception ex) when (ArquivoSeguro.EhErroDeArquivo(ex))
        {
            // A limpeza é só uma cortesia; não impede o trabalho.
        }
    }
}

/// <summary>
/// Prende os programas auxiliares a este processo: se o app for fechado ou encerrado à força no
/// meio de uma operação, o Windows encerra o Ghostscript e o QPDF junto, em vez de deixá-los rodando.
/// </summary>
internal static class ProcessosFilhos
{
    private const int InformacaoDeLimiteEstendida = 9;
    private const uint EncerrarAoFechar = 0x2000;

    private static readonly IntPtr Grupo = CriarGrupo();

    public static void Vincular(System.Diagnostics.Process processo)
    {
        try
        {
            if (Grupo != IntPtr.Zero)
            {
                AssignProcessToJobObject(Grupo, processo.Handle);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // O processo já terminou; não há o que vincular.
        }
    }

    private static IntPtr CriarGrupo()
    {
        if (!OperatingSystem.IsWindows())
        {
            return IntPtr.Zero;
        }

        try
        {
            var grupo = CreateJobObjectW(IntPtr.Zero, null);
            if (grupo == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            var limites = new LimitesEstendidos { Basico = { Opcoes = EncerrarAoFechar } };
            return SetInformationJobObject(grupo, InformacaoDeLimiteEstendida, ref limites, (uint)System.Runtime.InteropServices.Marshal.SizeOf<LimitesEstendidos>())
                ? grupo
                : IntPtr.Zero;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return IntPtr.Zero;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr CreateJobObjectW(IntPtr atributos, string? nome);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(IntPtr grupo, int classe, ref LimitesEstendidos informacao, uint tamanho);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(IntPtr grupo, IntPtr processo);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct LimitesBasicos
    {
        public long TempoPorProcesso;
        public long TempoPorGrupo;
        public uint Opcoes;
        public UIntPtr MemoriaMinima;
        public UIntPtr MemoriaMaxima;
        public uint ProcessosAtivos;
        public UIntPtr Afinidade;
        public uint Prioridade;
        public uint Agendamento;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct LimitesEstendidos
    {
        public LimitesBasicos Basico;
        public ulong Leituras;
        public ulong Escritas;
        public ulong Outras;
        public ulong BytesLidos;
        public ulong BytesEscritos;
        public ulong BytesOutros;
        public UIntPtr MemoriaPorProcesso;
        public UIntPtr MemoriaDoGrupo;
        public UIntPtr PicoPorProcesso;
        public UIntPtr PicoDoGrupo;
    }
}

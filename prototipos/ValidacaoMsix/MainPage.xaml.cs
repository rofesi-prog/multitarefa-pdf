using System.Diagnostics;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace ValidacaoMsix;

/// <summary>
/// Protótipo de validação. Responde a três perguntas das quais a arquitetura
/// do app depende:
///   1. O app está rodando com identidade de pacote (como rodará pela Store)?
///   2. Ele consegue iniciar um executável auxiliar que está dentro do pacote
///      e conversar com ele por entrada e saída padrão?
///   3. Ele consegue controlar o Word, o Excel e o PowerPoint instalados e
///      gerar um PDF por automação?
/// </summary>
public sealed partial class MainPage : Page
{
    private readonly StringBuilder _log = new();

    public MainPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ExecutarTudoAsync();
    }

    private async void AoClicarTudo(object sender, RoutedEventArgs e) => await ExecutarTudoAsync();

    private void AoClicarCopiar(object sender, RoutedEventArgs e)
    {
        var pacote = new DataPackage();
        pacote.SetText(_log.ToString());
        Clipboard.SetContent(pacote);
    }

    private async Task ExecutarTudoAsync()
    {
        BotaoTudo.IsEnabled = false;
        _log.Clear();
        Escrever($"Validação executada em {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
        Escrever($"Windows: {Environment.OSVersion.VersionString}");
        Escrever("");

        TestarIdentidade();
        await Task.Run(TestarAuxiliar);
        await Task.Run(() => TestarOffice("Word.Application", GerarPdfComWord));
        await Task.Run(() => TestarOffice("Excel.Application", GerarPdfComExcel));
        await Task.Run(() => TestarOffice("PowerPoint.Application", null));
        TestarLibreOffice();

        SalvarResultado();
        BotaoTudo.IsEnabled = true;
    }

    // 1. Identidade de pacote -------------------------------------------------

    private void TestarIdentidade()
    {
        Escrever("[1] Identidade de pacote");
        try
        {
            var pacote = Windows.ApplicationModel.Package.Current;
            Escrever($"    OK  Nome do pacote: {pacote.Id.FullName}");
            Escrever($"    Pasta de instalação: {pacote.InstalledLocation.Path}");
        }
        catch (Exception ex)
        {
            Escrever($"    SEM IDENTIDADE  O app está rodando fora de um pacote ({ex.GetType().Name}).");
            Escrever("    Os testes seguintes ainda rodam, mas não provam o comportamento da Store.");
        }

        Escrever($"    Pasta do executável: {AppContext.BaseDirectory}");
        Escrever("");
    }

    // 2. Executável auxiliar ---------------------------------------------------

    private void TestarAuxiliar()
    {
        Escrever("[2] Executável auxiliar dentro do pacote");
        var caminho = Path.Combine(AppContext.BaseDirectory, "Auxiliar.exe");
        if (!File.Exists(caminho))
        {
            Escrever($"    FALHOU  Não encontrei {caminho}");
            Escrever("");
            return;
        }

        try
        {
            var info = new ProcessStartInfo(caminho)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var processo = Process.Start(info) ?? throw new InvalidOperationException("Process.Start devolveu nulo.");
            processo.StandardInput.WriteLine("{\"pedido\":\"ola do app\"}");
            processo.StandardInput.Flush();

            var leitura = processo.StandardOutput.ReadLineAsync();
            if (!leitura.Wait(TimeSpan.FromSeconds(15)))
            {
                processo.Kill();
                Escrever("    FALHOU  O auxiliar não respondeu em 15 segundos.");
                Escrever("");
                return;
            }

            processo.StandardInput.WriteLine("sair");
            processo.StandardInput.Flush();
            processo.WaitForExit(5000);

            Escrever("    OK  Resposta do auxiliar:");
            Escrever($"    {leitura.Result}");
        }
        catch (Exception ex)
        {
            Escrever($"    FALHOU  {ex.GetType().Name}: {ex.Message}");
        }

        Escrever("");
    }

    // 3. Office por automação --------------------------------------------------

    private void TestarOffice(string progId, Func<object, string, string>? gerarPdf)
    {
        Escrever($"[3] Automação de {progId}");
        var tipo = Type.GetTypeFromProgID(progId);
        if (tipo is null)
        {
            Escrever("    AUSENTE  O programa não está instalado neste PC.");
            Escrever("");
            return;
        }

        object? aplicativo = null;
        try
        {
            aplicativo = Activator.CreateInstance(tipo) ?? throw new InvalidOperationException("Não foi possível criar o objeto.");
            dynamic app = aplicativo;
            Escrever($"    OK  Aberto por automação. Versão: {app.Version}");

            if (gerarPdf is not null)
            {
                var destino = Path.Combine(Path.GetTempPath(), $"validacao-{progId.Split('.')[0]}-{Guid.NewGuid():N}.pdf");
                var detalhe = gerarPdf(aplicativo, destino);
                if (File.Exists(destino))
                {
                    Escrever($"    OK  PDF gerado ({new FileInfo(destino).Length} bytes). {detalhe}");
                    File.Delete(destino);
                }
                else
                {
                    Escrever($"    FALHOU  A exportação terminou sem criar o PDF. {detalhe}");
                }
            }
        }
        catch (Exception ex)
        {
            Escrever($"    FALHOU  {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (aplicativo is not null)
            {
                try
                {
                    dynamic app = aplicativo;
                    app.Quit();
                }
                catch (Exception)
                {
                    // O programa pode já ter fechado; não há o que fazer aqui.
                }

                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(aplicativo);
            }
        }

        Escrever("");
    }

    private static string GerarPdfComWord(object aplicativo, string destino)
    {
        dynamic word = aplicativo;
        word.Visible = false;
        word.DisplayAlerts = 0;
        dynamic documento = word.Documents.Add();
        documento.Content.Text = "Teste de exportação para PDF a partir do app empacotado.";
        const int formatoPdf = 17; // wdExportFormatPDF
        documento.ExportAsFixedFormat(destino, formatoPdf);
        documento.Close(false);
        return "Word: ExportAsFixedFormat.";
    }

    private static string GerarPdfComExcel(object aplicativo, string destino)
    {
        dynamic excel = aplicativo;
        excel.Visible = false;
        excel.DisplayAlerts = false;
        dynamic pasta = excel.Workbooks.Add();
        pasta.Worksheets[1].Cells[1, 1].Value = "Teste de exportação para PDF";
        const int tipoPdf = 0; // xlTypePDF
        pasta.ExportAsFixedFormat(tipoPdf, destino);
        pasta.Close(false);
        return "Excel: ExportAsFixedFormat.";
    }

    private void TestarLibreOffice()
    {
        Escrever("[4] LibreOffice instalado");
        string[] candidatos =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program", "soffice.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program", "soffice.exe"),
        ];

        var encontrado = candidatos.FirstOrDefault(File.Exists);
        Escrever(encontrado is null ? "    AUSENTE  Não encontrado nas pastas padrão." : $"    OK  {encontrado}");
        Escrever("");
    }

    // Saída ---------------------------------------------------------------------

    private void Escrever(string linha)
    {
        lock (_log)
        {
            _log.AppendLine(linha);
        }

        DispatcherQueue.TryEnqueue(() => CaixaResultado.Text = _log.ToString());
    }

    private void SalvarResultado()
    {
        try
        {
            var arquivo = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "ValidacaoMsix-resultado.txt");
            File.WriteAllText(arquivo, _log.ToString(), Encoding.UTF8);
            TextoArquivo.Text = $"Resultado salvo em {arquivo}";
        }
        catch (Exception ex)
        {
            TextoArquivo.Text = $"Não foi possível salvar o resultado: {ex.Message}";
        }
    }
}

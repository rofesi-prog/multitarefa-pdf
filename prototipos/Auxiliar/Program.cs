using System.Text.Json;

// Executável auxiliar do protótipo. Simula um motor externo (como o futuro
// motor de conversão): recebe um pedido em JSON por linha na entrada padrão e
// devolve uma resposta em JSON por linha na saída padrão.

string? linha;
while ((linha = Console.ReadLine()) is not null)
{
    if (linha.Trim() == "sair")
    {
        break;
    }

    string pedido;
    try
    {
        using var doc = JsonDocument.Parse(linha);
        pedido = doc.RootElement.TryGetProperty("pedido", out var p) ? p.GetString() ?? "" : "";
    }
    catch (JsonException)
    {
        pedido = "(entrada invalida)";
    }

    var pastaDoExe = AppContext.BaseDirectory;
    var resposta = new Dictionary<string, object?>
    {
        ["eco"] = pedido,
        ["pid"] = Environment.ProcessId,
        ["pastaDoExe"] = pastaDoExe,
        ["pastaDoExeGravavel"] = ConsegueGravar(pastaDoExe),
        ["pastaTemporaria"] = Path.GetTempPath(),
        ["pastaTemporariaGravavel"] = ConsegueGravar(Path.GetTempPath()),
    };

    Console.WriteLine(JsonSerializer.Serialize(resposta));
    Console.Out.Flush();
}

static bool ConsegueGravar(string pasta)
{
    try
    {
        var arquivo = Path.Combine(pasta, $"teste-gravacao-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(arquivo, "ok");
        File.Delete(arquivo);
        return true;
    }
    catch (Exception)
    {
        return false;
    }
}

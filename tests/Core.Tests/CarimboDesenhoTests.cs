using System.Diagnostics;
using System.Globalization;
using System.Text;
using MultitarefaPdf.Core;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MultitarefaPdf.Core.Tests;

/// <summary>Testes do carimbo que olham o desenho renderizado pelo Ghostscript: sentido da inclinação, centralização, cor e páginas com conteúdo mal formado.</summary>
public sealed class CarimboDesenhoTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "multitarefa-testes-" + Guid.NewGuid().ToString("N"));
    public CarimboDesenhoTests() { Directory.CreateDirectory(_pasta); PdfSharp.PdfSharpLicense.SetAgplLicense(); }
    public void Dispose() => Directory.Delete(_pasta, recursive: true);
    private string Caminho(string n) => Path.Combine(_pasta, n);

    private string Branco(int w, int h)
    {
        var c = Caminho("in-" + Guid.NewGuid().ToString("N")[..6] + ".pdf");
        using var d = new PdfDocument();
        var p = d.AddPage(); p.Width = XUnit.FromPoint(w); p.Height = XUnit.FromPoint(h);
        d.Save(c);
        return c;
    }

    /// <summary>Render ppm; devolve (largura, altura, rgb).</summary>
    private (int W, int H, byte[] Rgb) Render(string pdf, int dpi)
    {
        var saida = Caminho("r-" + Guid.NewGuid().ToString("N")[..8] + ".ppm");
        Rodar(MotoresExternos.Ghostscript, "-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER", "-sDEVICE=ppmraw", "-r" + dpi, "-dFirstPage=1", "-dLastPage=1", "-sOutputFile=" + saida, pdf);
        var b = File.ReadAllBytes(saida);
        // Cabecalho: P6\n[# comentario\n]W H\n255\n
        var pos = 0; var campos = new List<string>();
        while (campos.Count < 4)
        {
            while (b[pos] is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t') pos++;
            if (b[pos] == (byte)'#') { while (b[pos] != (byte)'\n') pos++; continue; }
            var ini = pos; while (!(b[pos] is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t')) pos++;
            campos.Add(Encoding.ASCII.GetString(b, ini, pos - ini));
        }
        pos++;
        int w = int.Parse(campos[1]), h = int.Parse(campos[2]);
        Assert.Equal(w * h * 3, b.Length - pos);
        return (w, h, b[pos..]);
    }

    private static bool Tinta(byte[] rgb, int w, int x, int y) { var i = ((y * w) + x) * 3; return rgb[i] < 200 || rgb[i + 1] < 200 || rgb[i + 2] < 200; }

    [Fact]
    public void Carimbo_inclinado_sobe_para_a_direita()
    {
        var saida = Caminho("s.pdf");
        CarimboPdf.Aplicar(new ArquivoPdf(Branco(400, 600)), new OpcoesCarimbo("RECEBIDO", "20/12/2026", Posicao: PosicaoCarimbo.Centro, Inclinado: true), saida);
        var (w, h, rgb) = Render(saida, 144);
        int x1 = w, x2 = -1, y1 = h, y2 = -1;
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) if (Tinta(rgb, w, x, y)) { x1 = Math.Min(x1, x); x2 = Math.Max(x2, x); y1 = Math.Min(y1, y); y2 = Math.Max(y2, y); }
        double Media(int y) => Enumerable.Range(0, w).Where(x => Tinta(rgb, w, x, y)).Average();
        var meio = (x1 + x2) / 2.0;
        Assert.True(Media(y1) > meio + ((x2 - x1) * 0.2), "o canto mais alto deve ficar do lado direito");
        Assert.True(Media(y2) < meio - ((x2 - x1) * 0.2), "o canto mais baixo deve ficar do lado esquerdo");
    }

    [Theory]
    [InlineData("APROVADO", "")]
    [InlineData("RECEBIDO", "20/12/2026")]
    [InlineData("OK", "Conferido por Maria da Silva em 20/12/2026")]
    public void Dizer_fica_centrado_dentro_da_moldura(string texto, string segunda)
    {
        const double letra = 22; const int dpi = 288; const double px = dpi / 72.0;
        var saida = Caminho("s.pdf");
        CarimboPdf.Aplicar(new ArquivoPdf(Branco(400, 600)), new OpcoesCarimbo(texto, segunda, Posicao: PosicaoCarimbo.Centro, Inclinado: false, TamanhoFonte: letra), saida);
        var (w, h, rgb) = Render(saida, dpi);
        int x1 = w, x2 = -1, y1 = h, y2 = -1;
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) if (Tinta(rgb, w, x, y)) { x1 = Math.Min(x1, x); x2 = Math.Max(x2, x); y1 = Math.Min(y1, y); y2 = Math.Max(y2, y); }
        var traco = (int)Math.Ceiling(letra * 0.09 * px) + 3;
        var canto = (int)Math.Ceiling(letra * 0.5 * px) + traco;
        // Miolo: dentro da moldura, descontando o traco; os cantos arredondados sao pulados.
        int tx1 = w, tx2 = -1, ty1 = h, ty2 = -1;
        for (var y = y1 + traco; y <= y2 - traco; y++)
            for (var x = x1 + traco; x <= x2 - traco; x++)
            {
                var noCanto = (x < x1 + canto || x > x2 - canto) && (y < y1 + canto || y > y2 - canto);
                if (!noCanto && Tinta(rgb, w, x, y)) { tx1 = Math.Min(tx1, x); tx2 = Math.Max(tx2, x); ty1 = Math.Min(ty1, y); ty2 = Math.Max(ty2, y); }
            }
        double esq = (tx1 - x1) / px, dir = (x2 - tx2) / px, cima = (ty1 - y1) / px, baixo = (y2 - ty2) / px;
        Assert.InRange(Math.Abs(esq - dir), 0, letra * 0.15);
        Assert.True(esq > letra * 0.3 && dir > letra * 0.3, "folga lateral");
        Assert.True(cima > letra * 0.2 && baixo > letra * 0.2, "folga em cima e embaixo");
    }

    [Theory]
    [InlineData(CorMarca.Vermelho, 0)]
    [InlineData(CorMarca.Verde, 1)]
    [InlineData(CorMarca.Azul, 2)]
    public void Carimbo_sai_na_cor_pedida(CorMarca cor, int canalForte)
    {
        var saida = Caminho("s.pdf");
        CarimboPdf.Aplicar(new ArquivoPdf(Branco(300, 500)), new OpcoesCarimbo("APROVADO", Cor: cor, Inclinado: false), saida);
        var (w, h, rgb) = Render(saida, 72);
        // O ponto mais carregado de tinta (menor soma dos canais).
        var melhor = Enumerable.Range(0, w * h).MinBy(i => rgb[i * 3] + rgb[(i * 3) + 1] + rgb[(i * 3) + 2]);
        var canais = new[] { rgb[melhor * 3], rgb[(melhor * 3) + 1], rgb[(melhor * 3) + 2] };
        Assert.Equal(canalForte, Array.IndexOf(canais, canais.Max()));
        Assert.True(canais.Max() - canais.Min() > 60, "cor bem definida");
    }

    private string Cru(string nome, int w, int h, string conteudo)
    {
        var sb = new StringBuilder(); var offs = new List<int>();
        void Obj(string s) { offs.Add(sb.Length); sb.Append(s); }
        sb.Append("%PDF-1.4\n");
        Obj("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Obj("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        Obj($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n");
        Obj($"4 0 obj\n<< /Length {conteudo.Length} >>\nstream\n{conteudo}\nendstream\nendobj\n");
        Obj("5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");
        var xref = sb.Length;
        sb.Append("xref\n0 6\n0000000000 65535 f \n");
        foreach (var o in offs) sb.Append(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        sb.Append($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        var c = Caminho(nome); File.WriteAllText(c, sb.ToString(), Encoding.ASCII); return c;
    }

    [Theory]
    [InlineData("qsolto", "Q 0.9 g 0 0 400 600 re f BT /F1 12 Tf 3 Tr 1 0 0 1 10 10 Tm (ocr) Tj ET 0.5 0 0 0.5 100 100 cm")]
    [InlineData("qfim", "q 0.9 g 0 0 400 600 re f Q Q")]
    [InlineData("qmeio", "q 1 0 0 1 0 0 cm Q Q 0.5 0 0 0.5 100 100 cm q")]
    [InlineData("controle", "0.9 g 0 0 400 600 re f 0.5 0 0 0.5 100 100 cm")]
    public void Pagina_com_fechamento_de_estado_sobrando_recebe_o_carimbo_no_lugar(string nome, string conteudo)
    {
        var entrada = Cru(nome + ".pdf", 400, 600, conteudo);
        var saida = Caminho("s.pdf");
        Assert.Equal(1, CarimboPdf.Aplicar(new ArquivoPdf(entrada), new OpcoesCarimbo("APROVADO", "20/12/2026", TamanhoFonte: 32, Inclinado: false), saida));
        var (w, h, rgb) = Render(saida, 72);
        int x1 = w, x2 = -1, y1 = h, y2 = -1;
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) { var i = ((y * w) + x) * 3; if (rgb[i] - rgb[i + 2] > 60) { x1 = Math.Min(x1, x); x2 = Math.Max(x2, x); y1 = Math.Min(y1, y); y2 = Math.Max(y2, y); } }
        var txt = Caminho("t.txt"); ConversorPdf.ParaTexto(new ArquivoPdf(saida), txt); var texto = File.ReadAllText(txt);
        Assert.InRange(x2, 400 - 36 - 3, 400 - 36 + 1);
        Assert.InRange(y1, 36 - 1, 36 + 3);
        Assert.InRange(x2 - x1, 150, 260);
        Assert.Contains("APROVADO", texto);
        // O dizer aparece de fato (nao so a moldura): ha tinta vermelha no miolo.
        var miolo = 0;
        for (var y = y1 + 8; y <= y2 - 8; y++) for (var x = x1 + 8; x <= x2 - 8; x++) { var i = ((y * w) + x) * 3; if (rgb[i] - rgb[i + 2] > 60) miolo++; }
        Assert.True(miolo > 300, "dizer visivel");
    }

    [Theory]
    [InlineData(30, 40, 0)]
    [InlineData(60, 40, 0)]
    [InlineData(72, 40, 60)]
    [InlineData(100, 40, 0)]
    [InlineData(100, 40, 60)]
    [InlineData(150, 40, 60)]
    [InlineData(226, 40, 60)]
    [InlineData(283, 40, 60)]
    public void Carimbo_cabe_ate_em_pagina_minuscula(int lado, int n, int m)
    {
        var saida = Caminho("s.pdf");
        CarimboPdf.Aplicar(new ArquivoPdf(Branco(lado, lado)), new OpcoesCarimbo(new string('W', n), new string('m', m), Posicao: PosicaoCarimbo.Centro, Inclinado: false, TamanhoFonte: 22), saida);
        // Amplia a MediaBox para ver tinta fora.
        var amp = Caminho("amp.pdf");
        using (var d = PdfSharp.Pdf.IO.PdfReader.Open(saida, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify))
        {
            d.Pages[0].MediaBox = new PdfRectangle(new XPoint(-200, -200), new XPoint(lado + 200, lado + 200));
            d.Save(amp);
        }
        var bb = Rodar(MotoresExternos.Ghostscript, "-dNOPAUSE", "-dBATCH", "-dQUIET", "-dSAFER", "-sDEVICE=bbox", "-r600", amp).Split('\n').First(l => l.StartsWith("%%HiRes")).Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var margem = Math.Min(36, lado / 4.0);
        Assert.True(bb[2] - bb[0] <= lado - (2 * margem) + 0.05, "cabe");
    }

    private static string Rodar(string programa, params string[] argumentos)
    {
        var inicio = new ProcessStartInfo(programa) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in argumentos) inicio.ArgumentList.Add(a);
        using var p = Process.Start(inicio)!;
        var erro = p.StandardError.ReadToEndAsync(); var saida = p.StandardOutput.ReadToEnd(); p.WaitForExit();
        return saida + "\n" + erro.Result.Replace("\r", "");
    }
}

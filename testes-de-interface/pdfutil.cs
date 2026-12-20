#:package PDFsharp@6.5.1
using PdfSharp;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

// Uso: pdfutil criar <arquivo> <paginas> <primeiraLargura>
//      pdfutil ver <arquivo>...
PdfSharpLicense.SetAgplLicense();
if (args[0] == "imagem")
{
    int w = 1200, h = 1600, linha = (w * 3 + 3) / 4 * 4;
    var b = new byte[54 + linha * h];
    using (var e = new BinaryWriter(new MemoryStream(b)))
    {
        e.Write((byte)'B'); e.Write((byte)'M'); e.Write(b.Length); e.Write(0); e.Write(54); e.Write(40); e.Write(w); e.Write(h);
        e.Write((short)1); e.Write((short)24); e.Write(0); e.Write(linha * h); e.Write(2835); e.Write(2835); e.Write(0); e.Write(0);
    }
    var r = new Random(7);
    for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) { var i = 54 + y * linha + x * 3; var n = r.Next(48); b[i] = (byte)(x * 255 / w + n); b[i + 1] = (byte)(y * 255 / h + n); b[i + 2] = (byte)((x + y) * 255 / (w + h) + n); }
    using var doc = new PdfDocument();
    for (var k = 0; k < 2; k++)
    {
        var pg = doc.AddPage();
        using var img = PdfSharp.Drawing.XImage.FromStream(new MemoryStream(b));
        using var g = PdfSharp.Drawing.XGraphics.FromPdfPage(pg);
        g.DrawImage(img, 0, 0, pg.Width.Point, pg.Height.Point);
    }
    doc.Save(args[1]);
}
else if (args[0] == "criar")
{
    using var doc = new PdfDocument();
    for (var i = 0; i < int.Parse(args[2]); i++)
    {
        var p = doc.AddPage();
        p.Width = PdfSharp.Drawing.XUnit.FromPoint(int.Parse(args[3]) + i);
        p.Height = PdfSharp.Drawing.XUnit.FromPoint(300);
    }
    doc.Save(args[1]);
}
else
{
    foreach (var arquivo in args.Skip(1))
    {
        if (!File.Exists(arquivo)) { Console.WriteLine($"{Path.GetFileName(arquivo)}: NAO EXISTE"); continue; }
        using var doc = PdfReader.Open(arquivo, PdfDocumentOpenMode.Import);
        var desc = string.Join(" ", doc.Pages.Cast<PdfPage>().Select(p => $"{(int)Math.Round(p.Width.Point)}r{p.Rotate}"));
        Console.WriteLine($"{Path.GetFileName(arquivo)}: {desc}");
    }
}

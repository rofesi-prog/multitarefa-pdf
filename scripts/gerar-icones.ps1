# Gera os ícones do app (src\App\Assets) a partir de um desenho feito em código.
# Uso: powershell -ExecutionPolicy Bypass -File scripts\gerar-icones.ps1
# Desenho: placa arredondada em degradê vermelho com duas folhas brancas sobrepostas
# (a de trás mais transparente), a da frente com o canto dobrado e linhas de texto.
param([string]$Destino = (Join-Path $PSScriptRoot '..\src\App\Assets'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing @"
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;

public static class Icone
{
    static GraphicsPath Arredondado(RectangleF r, float raio)
    {
        var p = new GraphicsPath();
        float d = raio * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Folha com o canto de cima, à direita, dobrado.
    static GraphicsPath Folha(RectangleF r, float dobra, float raio)
    {
        var p = new GraphicsPath();
        float d = raio * 2;
        p.AddLine(r.X + raio, r.Y, r.Right - dobra, r.Y);
        p.AddLine(r.Right - dobra, r.Y, r.Right, r.Y + dobra);
        p.AddLine(r.Right, r.Y + dobra, r.Right, r.Bottom - raio);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.CloseFigure();
        return p;
    }

    public static void Desenhar(Graphics g, float x, float y, float s)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        var placa = new RectangleF(x + s * 0.04f, y + s * 0.04f, s * 0.92f, s * 0.92f);
        using (var caminho = Arredondado(placa, s * 0.2f))
        using (var degrade = new LinearGradientBrush(placa, Color.FromArgb(255, 255, 112, 92), Color.FromArgb(255, 196, 30, 58), 45f))
        {
            g.FillPath(degrade, caminho);
        }

        // Folha de trás.
        var tras = new RectangleF(x + s * 0.36f, y + s * 0.17f, s * 0.40f, s * 0.50f);
        using (var f = Folha(tras, s * 0.11f, s * 0.04f))
        using (var b = new SolidBrush(Color.FromArgb(120, 255, 255, 255)))
        {
            g.FillPath(b, f);
        }

        // Folha da frente, com sombra leve.
        var frente = new RectangleF(x + s * 0.22f, y + s * 0.29f, s * 0.44f, s * 0.54f);
        float dobra = s * 0.13f;
        using (var sombra = Folha(new RectangleF(frente.X + s * 0.012f, frente.Y + s * 0.02f, frente.Width, frente.Height), dobra, s * 0.045f))
        using (var bs = new SolidBrush(Color.FromArgb(55, 90, 0, 20)))
        {
            g.FillPath(bs, sombra);
        }
        using (var f = Folha(frente, dobra, s * 0.045f))
        {
            g.FillPath(Brushes.White, f);
        }
        using (var canto = new GraphicsPath())
        using (var bc = new SolidBrush(Color.FromArgb(255, 255, 200, 192)))
        {
            canto.AddPolygon(new[] {
                new PointF(frente.Right - dobra, frente.Y),
                new PointF(frente.Right - dobra, frente.Y + dobra * 0.85f),
                new PointF(frente.Right, frente.Y + dobra) });
            g.FillPath(bc, canto);
        }

        // Linhas de texto: somem nos tamanhos muito pequenos, onde só borrariam.
        if (s >= 28)
        {
            using (var bl = new SolidBrush(Color.FromArgb(255, 214, 40, 57)))
            {
                float lx = frente.X + s * 0.07f, larg = frente.Width - s * 0.14f, alt = Math.Max(1.5f, s * 0.035f);
                float[] fracoes = { 0.55f, 1f, 1f, 0.7f };
                for (int i = 0; i < fracoes.Length; i++)
                {
                    float ly = frente.Y + s * 0.13f + i * s * 0.085f;
                    using (var l = Arredondado(new RectangleF(lx, ly, larg * fracoes[i], alt), alt / 2))
                        g.FillPath(bl, l);
                }
            }
        }
    }

    public static Bitmap Quadrado(int lado)
    {
        var bmp = new Bitmap(lado, lado, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.Transparent); Desenhar(g, 0, 0, lado); }
        return bmp;
    }

    // Ícone centralizado numa área maior e transparente (bloco largo, tela de abertura).
    public static Bitmap Centralizado(int largura, int altura, int lado)
    {
        var bmp = new Bitmap(largura, altura, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.Transparent); Desenhar(g, (largura - lado) / 2f, (altura - lado) / 2f, lado); }
        return bmp;
    }

    // Arquivo .ico com várias resoluções, cada uma guardada como PNG.
    public static void SalvarIco(string arquivo, int[] lados)
    {
        var imagens = new List<byte[]>();
        foreach (var l in lados)
            using (var b = Quadrado(l)) using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); imagens.Add(ms.ToArray()); }
        using (var fs = new FileStream(arquivo, FileMode.Create))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)lados.Length);
            int deslocamento = 6 + 16 * lados.Length;
            for (int i = 0; i < lados.Length; i++)
            {
                w.Write((byte)(lados[i] >= 256 ? 0 : lados[i])); w.Write((byte)(lados[i] >= 256 ? 0 : lados[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(imagens[i].Length); w.Write(deslocamento);
                deslocamento += imagens[i].Length;
            }
            foreach (var img in imagens) w.Write(img);
        }
    }
}
"@

$Destino = (Resolve-Path $Destino).Path
function Salvar($bmp, [string]$nome) { $bmp.Save((Join-Path $Destino $nome), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose(); "  $nome" }

Salvar ([Icone]::Quadrado(88)) 'Square44x44Logo.scale-200.png'
Salvar ([Icone]::Quadrado(24)) 'Square44x44Logo.targetsize-24_altform-unplated.png'
Salvar ([Icone]::Quadrado(48)) 'Square44x44Logo.targetsize-48_altform-lightunplated.png'
Salvar ([Icone]::Quadrado(300)) 'Square150x150Logo.scale-200.png'
Salvar ([Icone]::Quadrado(50)) 'StoreLogo.png'
Salvar ([Icone]::Quadrado(48)) 'LockScreenLogo.scale-200.png'
Salvar ([Icone]::Centralizado(620, 300, 220)) 'Wide310x150Logo.scale-200.png'
Salvar ([Icone]::Centralizado(1240, 600, 360)) 'SplashScreen.scale-200.png'
Salvar ([Icone]::Quadrado(256)) 'Logo-256.png'
[Icone]::SalvarIco((Join-Path $Destino 'AppIcon.ico'), [int[]](16, 20, 24, 32, 40, 48, 64, 256)); '  AppIcon.ico'

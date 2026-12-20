# Gera os ícones do app (src\App\Assets) a partir da arte em arte\.
# Uso: powershell -ExecutionPolicy Bypass -File scripts\gerar-icones.ps1
# arte\icone.png: ícone completo, 1024x1024, fundo transparente fora do quadrado arredondado.
# arte\icone-simples.png: o mesmo sem as linhas de texto, usado nos tamanhos pequenos,
# onde as linhas virariam borrão.
param(
    [string]$Destino = (Join-Path $PSScriptRoot '..\src\App\Assets'),
    [string]$Arte = (Join-Path $PSScriptRoot '..\arte'),
    [int]$LimiteSimples = 32
)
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
    public static Bitmap Completo, Simples;
    public static int LimiteSimples;

    static Bitmap Redimensionar(Bitmap origem, int lado)
    {
        var bmp = new Bitmap(lado, lado, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var atributos = new ImageAttributes())
        {
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            atributos.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(origem, new Rectangle(0, 0, lado, lado), 0, 0, origem.Width, origem.Height, GraphicsUnit.Pixel, atributos);
        }
        return bmp;
    }

    // Reduz pela metade até chegar perto do tamanho, para não perder nitidez nem serrilhar.
    public static Bitmap Quadrado(int lado) { return Quadrado(lado, lado <= LimiteSimples); }

    public static Bitmap Quadrado(int lado, bool simples)
    {
        Bitmap atual = simples ? Simples : Completo;
        bool proprio = false;
        while (atual.Width / 2 >= lado * 2)
        {
            var menor = Redimensionar(atual, atual.Width / 2);
            if (proprio) atual.Dispose();
            atual = menor; proprio = true;
        }
        var final = Redimensionar(atual, lado);
        if (proprio) atual.Dispose();
        return final;
    }

    // Ícone centralizado numa área maior e transparente (bloco largo, tela de abertura).
    public static Bitmap Centralizado(int largura, int altura, int lado)
    {
        var bmp = new Bitmap(largura, altura, PixelFormat.Format32bppArgb);
        using (var icone = Quadrado(lado))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.DrawImage(icone, (largura - lado) / 2, (altura - lado) / 2, lado, lado);
        }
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
$Arte = (Resolve-Path $Arte).Path
[Icone]::Completo = New-Object System.Drawing.Bitmap (Join-Path $Arte 'icone.png')
[Icone]::Simples = New-Object System.Drawing.Bitmap (Join-Path $Arte 'icone-simples.png')
[Icone]::LimiteSimples = $LimiteSimples
function Salvar($bmp, [string]$nome) { $bmp.Save((Join-Path $Destino $nome), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose(); "  $nome" }

try {
    Salvar ([Icone]::Quadrado(88)) 'Square44x44Logo.scale-200.png'
    Salvar ([Icone]::Quadrado(24)) 'Square44x44Logo.targetsize-24_altform-unplated.png'
    Salvar ([Icone]::Quadrado(48)) 'Square44x44Logo.targetsize-48_altform-lightunplated.png'
    Salvar ([Icone]::Quadrado(300)) 'Square150x150Logo.scale-200.png'
    Salvar ([Icone]::Quadrado(50)) 'StoreLogo.png'
    Salvar ([Icone]::Quadrado(48)) 'LockScreenLogo.scale-200.png'
    Salvar ([Icone]::Centralizado(620, 300, 220)) 'Wide310x150Logo.scale-200.png'
    Salvar ([Icone]::Centralizado(1240, 600, 360)) 'SplashScreen.scale-200.png'
    Salvar ([Icone]::Quadrado(256)) 'Logo-256.png'
    # Barra de título: aparece com 16 a 32 px conforme a escala da tela, então vai sem as linhas.
    Salvar ([Icone]::Quadrado(64, $true)) 'Logo-Barra.png'
    [Icone]::SalvarIco((Join-Path $Destino 'AppIcon.ico'), [int[]](16, 20, 24, 32, 40, 48, 64, 256)); '  AppIcon.ico'
    # Logo para a página da loja no Partner Center (campo 1:1, 300x300).
    $loja = Join-Path $PSScriptRoot '..\loja'
    if (Test-Path $loja) { [Icone]::Quadrado(300).Save((Join-Path (Resolve-Path $loja).Path 'logo-300.png'), [System.Drawing.Imaging.ImageFormat]::Png); '  loja\logo-300.png' }
}
finally { [Icone]::Completo.Dispose(); [Icone]::Simples.Dispose() }

param([string]$Exe, [string]$Dados)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ErrorActionPreference = 'Stop'
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$PC = [System.Windows.Automation.PropertyCondition]

function Esperar([scriptblock]$Teste, [int]$Seg = 15, [string]$Oque = 'condicao') {
    $fim = (Get-Date).AddSeconds($Seg)
    while ((Get-Date) -lt $fim) { $r = & $Teste; if ($r) { return $r }; Start-Sleep -Milliseconds 300 }
    throw "Tempo esgotado esperando: $Oque"
}
function Todos($raiz) { $raiz.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
function PorNome($raiz, [string]$padrao, $tipo = $null) {
    foreach ($e in (Todos $raiz)) {
        try { if ($e.Current.Name -like $padrao -and (-not $tipo -or $e.Current.ControlType -eq $tipo)) { return $e } } catch {}
    }
    return $null
}
function PorId($raiz, [string]$id, $tipo = $null) {
    foreach ($e in (Todos $raiz)) {
        try { if ($e.Current.AutomationId -eq $id -and (-not $tipo -or $e.Current.ControlType -eq $tipo)) { return $e } } catch {}
    }
    return $null
}
function Clicar($e) {
    $p = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke(); return }
    throw "Elemento '$($e.Current.Name)' nao aceita Invoke"
}
function Digitar($e, [string]$texto) {
    $p = $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern); $p.SetValue($texto)
}
function Janela { $AE::FromHandle((Get-Process -Id $script:proc.Id).MainWindowHandle) }
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class Dlg {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h); [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  public static IntPtr Filho(IntPtr dlg, int id, string classe) {
    IntPtr achado = IntPtr.Zero;
    EnumChildWindows(dlg, (h, l) => { if (GetDlgCtrlID(h) == id) { var sb = new StringBuilder(64); GetClassName(h, sb, 64); var pb = new StringBuilder(64); GetClassName(GetParent(h), pb, 64); if ((classe == null || sb.ToString() == classe) && (id != 1001 || pb.ToString() == "ComboBox")) { achado = h; return false; } } return true; }, IntPtr.Zero);
    return achado;
  }
  public static void Texto(IntPtr h, string t) { SendMessage(h, 0x000C, IntPtr.Zero, t); }
  public static void Clique(IntPtr h) { PostMessage(h, 0x00F5, IntPtr.Zero, IntPtr.Zero); }
}
"@
function Dialogo([int]$idCampo, [string]$valor) {
    # Dialogo comum de arquivos do Windows: campo 1148 (abrir), 1001 (salvar) ou 1152 (pasta); botao 1 confirma.
    $classe = if ($idCampo -eq 1148) { 'ComboBoxEx32' } else { 'Edit' }
    $achado = Esperar {
        foreach ($e in (Todos (Janela))) {
            try {
                if ($e.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window) {
                    $h = [IntPtr]$e.Current.NativeWindowHandle
                    $campo = [Dlg]::Filho($h, $idCampo, $classe)
                    if ($campo -ne [IntPtr]::Zero) { return @($h, $campo) }
                }
            } catch {}
        }
        return $null
    } 15 "dialogo de arquivo ($idCampo)"
    Start-Sleep -Milliseconds 500
    [Dlg]::Texto($achado[1], $valor)
    Start-Sleep -Milliseconds 400
    [Dlg]::Clique([Dlg]::Filho($achado[0], 1, 'Button'))
    Start-Sleep -Milliseconds 1000
}
function AbrirFerramenta([string]$padrao) {
    $texto = Esperar { PorNome (Janela) $padrao ([System.Windows.Automation.ControlType]::Text) } 15 "cartao $padrao"
    $item = $texto
    while ($item -and $item.Current.ControlType -ne [System.Windows.Automation.ControlType]::ListItem) { $item = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($item) }
    Clicar $item
    Start-Sleep -Milliseconds 800
}
function Botao([string]$padrao) { Esperar { PorNome (Janela) $padrao ([System.Windows.Automation.ControlType]::Button) } 15 "botao $padrao" }
function Voltar { Clicar (Botao 'Voltar'); Start-Sleep -Milliseconds 800 }
function EsperarSucesso([string]$rotulo) {
    $e = Esperar { PorNome (Janela) 'PDF criado*' } 20 "sucesso em $rotulo"
    if (-not $e) { $e = PorNome (Janela) 'Arquivo dividido*' }
    "  ${rotulo}: aviso de sucesso exibido"
}

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Foto { [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r); [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int hh,bool r);
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; } }
"@
function Fotografar([string]$arquivo) { $h=(Get-Process -Id $proc.Id).MainWindowHandle; $r=New-Object Foto+RECT; [Foto]::GetWindowRect($h,[ref]$r) | Out-Null; $b=New-Object Drawing.Bitmap ($r.R-$r.L),($r.B-$r.T); $g=[Drawing.Graphics]::FromImage($b); $dc=$g.GetHdc(); [Foto]::PrintWindow($h,$dc,2) | Out-Null; $g.ReleaseHdc($dc); $b.Save($arquivo); $g.Dispose(); $b.Dispose() }
$script:proc = Start-Process $Exe -PassThru
try {
    Esperar { (Get-Process -Id $proc.Id).MainWindowHandle -ne 0 } 30 'janela do app' | Out-Null
    Start-Sleep -Seconds 3
    [Foto]::MoveWindow((Get-Process -Id $proc.Id).MainWindowHandle, 0, 0, 1200, 900, $true) | Out-Null
    Start-Sleep 1; Fotografar "$Dados\..\ver\inicio.png"

    function Mensagem([string]$padrao, [int]$seg = 90) { $m = Esperar { PorNome (Janela) $padrao } $seg "mensagem $padrao"; $m.Current.Name }
    function Marcar([string]$padrao) { $r = Esperar { PorNome (Janela) $padrao ([System.Windows.Automation.ControlType]::RadioButton) } 10 "opcao $padrao"; $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 600 }

    AbrirFerramenta 'Dividir PDF'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\texto.pdf"
    Esperar { PorNome (Janela) 'texto.pdf' } 15 'arquivo carregado' | Out-Null
    Marcar 'Por intervalos'
    Digitar (PorId (Janela) 'IntervalosDividir') "1-2`r3"
    Clicar (Botao 'Dividir e salvar')
    Dialogo 1152 "$Dados\..\ver"
    "  Dividir: " + (Mensagem '2 arquivos criados*' 60)
    Voltar

    AbrirFerramenta 'Comprimir PDF'
    Clicar (Botao 'Escolher arquivos')
    Dialogo 1148 "$Dados\texto.pdf"
    Esperar { PorNome (Janela) 'texto.pdf' } 15 'arquivo carregado' | Out-Null
    Marcar 'At? um tamanho*'
    Clicar (Botao 'Comprimir e salvar')
    Dialogo 1001 "$Dados\x.pdf"
    $m = Esperar { $a = PorNome (Janela) 'Nada foi gravado'; if (-not $a) { $a = PorNome (Janela) 'PDF criado*' }; $a } 90 'resultado da compressao'
    "  Comprimir ate tamanho: $($m.Current.Name)"
    Voltar

    AbrirFerramenta 'Numerar p*'
    Clicar (Botao 'Escolher arquivos')
    Dialogo 1148 "$Dados\comsenha.pdf"
    "  Senha: dialogo = " + (Mensagem 'Arquivo protegido por senha' 20)
    $caixa = Esperar { (Todos (Janela)) | Where-Object { try { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit -and $_.Current.Name -eq 'Senha' } catch { $false } } | Select-Object -First 1 } 10 'campo de senha'
    Digitar $caixa 'senha-errada'
    Clicar (Botao 'Abrir'); Start-Sleep 2
    "  Senha: errada = " + (Mensagem 'A senha n?o confere*' 15)
    $caixa = Esperar { (Todos (Janela)) | Where-Object { try { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit -and $_.Current.Name -eq 'Senha' } catch { $false } } | Select-Object -First 1 } 10 'campo de senha'
    Digitar $caixa 'abre-teste-7'
    Clicar (Botao 'Abrir'); Start-Sleep 2
    "  Senha: carregado = " + (Mensagem '*protegido ?*' 15)
    Clicar (Botao 'Numerar e salvar')
    Dialogo 1001 "$Dados\x.pdf"
    "  Senha: resultado = " + (Mensagem 'comsenha_numerado.pdf*' 60)
    "  app continua aberto: $(-not $proc.HasExited)"
    "FIM: todos os fluxos concluidos"
}
catch {
    "FALHA: $($_.Exception.Message)"
    try { Fotografar "$Dados\..\ver\falha.png" } catch {}
    try { (Todos (Janela)) | ForEach-Object { try { $n = $_.Current.Name; if ($n) { "   [$($_.Current.ControlType.ProgrammaticName -replace 'ControlType.','')] $n | id=$($_.Current.AutomationId)" } } catch {} } | Select-Object -First 60 } catch { "   (janela indisponivel)" }
}
finally { if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Confirm:$false } }
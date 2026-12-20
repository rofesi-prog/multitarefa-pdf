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

$script:proc = Start-Process $Exe -PassThru
try {
    Esperar { (Get-Process -Id $proc.Id).MainWindowHandle -ne 0 } 30 'janela do app' | Out-Null
    Start-Sleep -Seconds 3

    AbrirFerramenta "Marca d*"
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\texto.pdf"
    Esperar { PorNome (Janela) 'texto.pdf' } 15 'arquivo carregado' | Out-Null
    Clicar (Botao 'Aplicar e salvar')
    $m = Esperar { PorNome (Janela) 'Escreva o texto da marca*' } 15 'aviso de texto vazio'
    "  Marca: sem texto = $($m.Current.Name)"
    Digitar (PorId (Janela) 'TextoDaMarca') 'PAGO ✔'
    Clicar (Botao 'Aplicar e salvar')
    $m = Esperar { PorNome (Janela) '*que a letra usada*' } 15 'recusa de simbolo antes de salvar'
    "  Marca: simbolo = $($m.Current.Name)"
    Digitar (PorId (Janela) 'TextoDaMarca') 'CÓPIA NÃO VÁLIDA'
    Clicar (Botao 'Aplicar e salvar')
    Dialogo 1001 "$Dados\x.pdf"
    $m = Esperar { PorNome (Janela) 'texto_marca.pdf*' } 60 'sucesso em Marca'
    "  Marca: $($m.Current.Name)"
    Voltar

    AbrirFerramenta 'Cabe*'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\texto.pdf"
    Esperar { PorNome (Janela) 'texto.pdf' } 15 'arquivo carregado' | Out-Null
    Digitar (PorId (Janela) 'CabecalhoEsquerda') '{arquivo} - Escritório'
    Digitar (PorId (Janela) 'CabecalhoDireita') '{data}'
    Digitar (PorId (Janela) 'RodapeCentro') 'Página {pagina} de {total}'
    Clicar (Botao 'Aplicar e salvar')
    Dialogo 1001 "$Dados\x.pdf"
    $m = Esperar { PorNome (Janela) 'texto_cabecalho.pdf*' } 60 'sucesso em Cabecalho'
    "  Cabecalho: $($m.Current.Name)"
    "  app continua aberto: $(-not $proc.HasExited)"
    "FIM: todos os fluxos concluidos"
}
catch {
    "FALHA: $($_.Exception.Message)"
    "--- nomes visiveis na janela:"
    try { (Todos (Janela)) | ForEach-Object { try { $n = $_.Current.Name; if ($n) { "   [$($_.Current.ControlType.ProgrammaticName -replace 'ControlType.','')] $n | id=$($_.Current.AutomationId)" } } catch {} } | Select-Object -First 60 } catch { "   (janela indisponivel)" }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Confirm:$false }
}
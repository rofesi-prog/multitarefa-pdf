param([string]$Exe, [string]$Dados, [string]$Saida, [string]$Prefixo = "tela", [string]$Tema, [string]$Aumid)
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
# Auditoria visual: fotografa cada tela do app. Uso:
#   visual.ps1 -Exe <MultitarefaPdf.App.exe> -Dados <testes-de-interface\dados\ados> -Saida <pasta> [-Prefixo claro] [-Tema Claro|Escuro]
# Com -Aumid <familia_do_pacote>!App no lugar de -Exe, abre o app empacotado instalado.
# Com -Tema, escolhe o tema em Configuracoes antes das fotos e, no fim, volta para "Usar o tema do Windows".
New-Item -ItemType Directory -Force $Saida | Out-Null
function Foto([string]$nome) { Start-Sleep -Milliseconds 900; Fotografar (Join-Path $Saida "$Prefixo-$nome.png") }
function Tamanho([int]$w, [int]$h) { [Foto]::MoveWindow((Get-Process -Id $proc.Id).MainWindowHandle, 40, 40, $w, $h, $true) | Out-Null; Start-Sleep -Milliseconds 700 }
$CT = [System.Windows.Automation.ControlType]
function EscolherTema([string]$nome) {
    Clicar (Esperar { PorNome (Janela) 'Configura*' $CT::Button } 10 'botao Configuracoes')
    $op = Esperar { PorNome (Janela) $nome $CT::RadioButton } 10 "opcao $nome"
    $op.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}
function Rolar([double]$pct) {
    foreach ($e in (Todos (Janela))) { $p = $null; try { if ($e.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$p) -and $p.Current.VerticallyScrollable) { $p.SetScrollPercent(-1, $pct); return } } catch {} }
}
if ($Aumid) {
    $antes = @(Get-Process MultitarefaPdf.App -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    Start-Process "shell:AppsFolder\$Aumid"
    $script:proc = Esperar { Get-Process MultitarefaPdf.App -ErrorAction SilentlyContinue | Where-Object { $antes -notcontains $_.Id } | Select-Object -First 1 } 30 'processo do app'
}
else { $script:proc = Start-Process $Exe -PassThru }
try {
    Esperar { (Get-Process -Id $proc.Id).MainWindowHandle -ne 0 } 30 'janela do app' | Out-Null
    Start-Sleep -Seconds 3
    Tamanho 1280 860
    if ($Tema) { EscolherTema $Tema; Foto 'configuracoes'; Voltar }
    Foto 'inicio'
    $busca = Esperar { PorNome (Janela) 'Procurar ferramenta' $CT::Edit } 10 'caixa de busca'
    Digitar $busca 'senha'; Foto 'busca'; Digitar $busca 'xyz'; Foto 'busca-vazia'; Digitar $busca ''
    Rolar 100; Foto 'inicio-fim'; Rolar 0
    Tamanho 700 760; Foto 'inicio-estreita'; Tamanho 1280 860

    foreach ($f in 'Juntar PDF', 'Dividir PDF', 'Comprimir PDF', 'PDF em imagem', 'Imagem em PDF', 'Office em PDF', 'Numerar p*', "Marca d*", 'Cabe*', 'Carimbar', 'Proteger com senha') {
        AbrirFerramenta $f
        Foto ($f -replace '[^A-Za-z]', '').ToLower()
        Voltar
    }

    # Com arquivo carregado: miniaturas e opcoes.
    AbrirFerramenta 'Dividir PDF'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\texto.pdf"
    Start-Sleep 2; Foto 'dividir-com-arquivo'
    Voltar
    AbrirFerramenta 'Comprimir PDF'
    Clicar (Botao 'Escolher arquivos')
    Dialogo 1148 "$Dados\texto.pdf"
    Start-Sleep 2; Foto 'comprimir-com-arquivo'
    Rolar 100; Foto 'comprimir-com-arquivo-fim'
    Voltar
    AbrirFerramenta 'Juntar PDF'
    Clicar (Botao 'Adicionar arquivos')
    Dialogo 1148 "$Dados"
    Dialogo 1148 '"a.pdf" "b.pdf" "texto.pdf"'
    Start-Sleep 2; Foto 'juntar-com-arquivos'
    Voltar

    Clicar (Esperar { PorNome (Janela) 'Sobre o app' } 10 'link Sobre')
    Foto 'sobre'
    Rolar 100; Foto 'sobre-fim'
    Voltar
    if ($Tema) { EscolherTema 'Usar o tema do Windows'; Voltar }
    "FIM: $((Get-ChildItem $Saida -Filter "$Prefixo-*.png").Count) fotos em $Saida"
}
catch {
    "FALHA: $($_.Exception.Message)"
    try { Foto 'falha' } catch {}
}
finally { if (-not $proc.HasExited) { $proc.CloseMainWindow() | Out-Null; Start-Sleep 2; if (-not $proc.HasExited) { $proc.Kill() } } }

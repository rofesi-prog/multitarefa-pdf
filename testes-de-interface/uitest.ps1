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

    # Juntar: b.pdf + a.pdf
    AbrirFerramenta 'Juntar PDF'
    Clicar (Botao 'Adicionar arquivos')
    Dialogo 1148 "`"$Dados\b.pdf`" `"$Dados\a.pdf`""
    Esperar { PorNome (Janela) '2 arquivos*' } 15 'resumo de 2 arquivos' | Out-Null
    Clicar (Botao 'Juntar e salvar')
    Dialogo 1001 "$Dados\saida_junto.pdf"
    EsperarSucesso 'Juntar'
    Voltar

    # Girar: pagina 2 em 90 graus
    AbrirFerramenta 'Girar p*'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\a.pdf"
    Esperar { PorNome (Janela) 'a.pdf' } 15 'arquivo carregado' | Out-Null
    Digitar (Esperar { PorNome (Janela) 'P*ginas para girar' ([System.Windows.Automation.ControlType]::Edit) } 10 'caixa de paginas') '2'
    Clicar (Botao 'Girar e salvar')
    Dialogo 1001 "$Dados\saida_girado.pdf"
    EsperarSucesso 'Girar'
    Voltar

    # Extrair: 3,1
    AbrirFerramenta 'Extrair p*'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\a.pdf"
    Esperar { PorNome (Janela) 'a.pdf' } 15 'arquivo carregado' | Out-Null
    Digitar (Esperar { PorNome (Janela) 'P*ginas para extrair' ([System.Windows.Automation.ControlType]::Edit) } 10 'caixa de paginas') '3,1'
    Clicar (Botao 'Extrair e salvar')
    Dialogo 1001 "$Dados\saida_extraido.pdf"
    EsperarSucesso 'Extrair'
    Voltar

    # Excluir: pagina 1; antes, um intervalo invalido deve dar erro sem abrir o dialogo de salvar
    AbrirFerramenta 'Excluir p*'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\a.pdf"
    Esperar { PorNome (Janela) 'a.pdf' } 15 'arquivo carregado' | Out-Null
    $caixa = Esperar { PorNome (Janela) 'P*ginas para excluir' ([System.Windows.Automation.ControlType]::Edit) } 10 'caixa de paginas'
    Digitar $caixa '9'
    Clicar (Botao 'Excluir e salvar')
    Esperar { PorNome (Janela) 'Confira o que foi informado*' } 10 'erro de pagina inexistente' | Out-Null
    "  Excluir: erro de pagina inexistente exibido"
    Digitar $caixa '1'
    Clicar (Botao 'Excluir e salvar')
    Dialogo 1001 "$Dados\saida_excluido.pdf"
    EsperarSucesso 'Excluir'
    Voltar

    # Reordenar: seleciona a pagina 3 e sobe duas vezes -> 3,1,2
    AbrirFerramenta 'Reordenar p*'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\a.pdf"
    $p3 = Esperar { PorNome (Janela) 'P*gina 3' ([System.Windows.Automation.ControlType]::ListItem) } 15 'item Pagina 3'
    $p3.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 400
    Clicar (Botao 'Subir'); Start-Sleep -Milliseconds 400
    Clicar (Botao 'Subir'); Start-Sleep -Milliseconds 400
    Clicar (Botao 'Salvar nova ordem')
    Dialogo 1001 "$Dados\saida_reordenado.pdf"
    EsperarSucesso 'Reordenar'
    Voltar

    # Dividir: a cada 1 pagina, na pasta "partes"
    AbrirFerramenta 'Dividir PDF'
    Clicar (Botao 'Escolher arquivo')
    Dialogo 1148 "$Dados\a.pdf"
    Esperar { PorNome (Janela) 'a.pdf' } 15 'arquivo carregado' | Out-Null
    Clicar (Botao 'Dividir e salvar')
    # Seletor de pasta: campo de nome da pasta tem id 1152
    Dialogo 1152 "$Dados\partes"
    Esperar { PorNome (Janela) 'Arquivo dividido*' } 20 'sucesso em Dividir' | Out-Null
    "  Dividir: aviso de sucesso exibido"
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



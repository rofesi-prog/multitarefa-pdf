param([string]$Exe)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ErrorActionPreference = 'Stop'
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
function Esperar([scriptblock]$Teste, [int]$Seg = 20, [string]$Oque = 'condicao') {
    $fim = (Get-Date).AddSeconds($Seg)
    while ((Get-Date) -lt $fim) { $r = & $Teste; if ($r) { return $r }; Start-Sleep -Milliseconds 300 }
    throw "Tempo esgotado esperando: $Oque"
}
function Todos($raiz) { $raiz.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
function PorNome($raiz, [string]$padrao) {
    foreach ($e in (Todos $raiz)) { try { if ($e.Current.Name -like $padrao) { return $e } } catch {} }
    return $null
}
function Clicar($e) { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Janela { $AE::FromHandle((Get-Process -Id $script:proc.Id).MainWindowHandle) }

$script:proc = Start-Process $Exe -PassThru
try {
    Esperar { (Get-Process -Id $proc.Id).MainWindowHandle -ne 0 } 30 'janela' | Out-Null
    Clicar (Esperar { PorNome (Janela) 'Sobre o app' } 20 'link Sobre')
    $v = Esperar { PorNome (Janela) 'Versão *' } 15 'versao'
    "versao: $($v.Current.Name)"
    foreach ($n in 'Ghostscript 10.08.1*', 'QPDF 12.4.3*', 'PDFsharp 6.5.1*', 'Windows App SDK 2.7.2*', 'Site do QPDF*') {
        "componente '$n': $([bool](PorNome (Janela) $n))"
    }
    "linha de codigo-fonte visivel: $([bool](PorNome (Janela) 'Código-fonte:'))"
    foreach ($par in @(@('Ver o texto da AGPL-3.0', '*GNU AFFERO GENERAL PUBLIC LICENSE*'), @('Ver o texto da Apache License 2.0', '*Apache License*Version 2.0, January 2004*'))) {
        Clicar (Esperar { PorNome (Janela) $par[0] } 10 $par[0])
        $t = Esperar { PorNome (Janela) $par[1] } 15 "texto de $($par[0])"
        "dialogo '$($par[0])': texto com $($t.Current.Name.Length) caracteres"
        Clicar (Esperar { PorNome (Janela) 'Fechar' } 10 'Fechar')
        Start-Sleep -Milliseconds 800
    }
    Clicar (Esperar { PorNome (Janela) 'Voltar' } 10 'Voltar')
    "voltou para o inicio: $([bool](Esperar { PorNome (Janela) 'O que você precisa fazer?' } 10 'inicio'))"
    "processo vivo: $(-not (Get-Process -Id $proc.Id).HasExited)"
}
finally { if (-not $proc.HasExited) { $proc.Kill() } }

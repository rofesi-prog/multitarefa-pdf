# Registra o protótipo como pacote (com identidade, como na Store) e abre o app.
# Exige o Modo de Desenvolvedor do Windows ligado:
#   Configurações > Sistema > Para desenvolvedores > Modo de Desenvolvedor
# Uso: clique direito > Executar com o PowerShell, ou:  .\rodar-empacotado.ps1
# Testado em 19/12/2026 no Windows Server 2022 (sem Office instalado).

$ErrorActionPreference = 'Stop'
$pasta = Join-Path $PSScriptRoot 'ValidacaoMsix\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64'
if (-not (Test-Path (Join-Path $pasta 'AppxManifest.xml'))) {
    # Permite rodar o script de dentro de uma cópia só da pasta compilada.
    $pasta = $PSScriptRoot
}
$manifesto = Join-Path $pasta 'AppxManifest.xml'
if (-not (Test-Path $manifesto)) {
    throw "Não encontrei AppxManifest.xml em $pasta. Compile o projeto antes."
}

Add-AppxPackage -Register $manifesto
$pacote = Get-AppxPackage | Where-Object { $_.InstallLocation -eq $pasta } | Select-Object -First 1
if (-not $pacote) {
    throw 'O pacote foi registrado, mas não o encontrei na lista de pacotes.'
}

Start-Process "shell:AppsFolder\$($pacote.PackageFamilyName)!App"
Write-Host "Aberto. O resultado fica em Documentos\ValidacaoMsix-resultado.txt"
Write-Host "Para remover depois:  Remove-AppxPackage $($pacote.PackageFullName)"

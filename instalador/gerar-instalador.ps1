<#
.SYNOPSIS
    Roda os testes, publica o aplicativo (executável único, já com o .NET embutido) e gera o instalador.

.DESCRIPTION
    O instalador é gerado com o Inno Setup 6 (https://jrsoftware.org/isinfo.php). Sem ele instalado, o script
    para depois de publicar e mostra a pasta com o aplicativo pronto para copiar.
    A versão vem de <Version> em src\ControleFinanceiro.App\ControleFinanceiro.App.csproj.

.EXAMPLE
    .\instalador\gerar-instalador.ps1
    .\instalador\gerar-instalador.ps1 -Runtime win-x86 -PularTestes
#>
param(
    [ValidateSet('win-x64', 'win-x86', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$PularTestes
)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot -Parent
$projeto = Join-Path $raiz 'src\ControleFinanceiro.App\ControleFinanceiro.App.csproj'
$versao = ([xml](Get-Content $projeto -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $versao) { throw "Defina <Version> em $projeto." }

if (-not $PularTestes) {
    Write-Host "Rodando os testes..." -ForegroundColor Cyan
    dotnet test (Join-Path $raiz 'ControleFinanceiro.slnx') --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Os testes falharam; o instalador não foi gerado.' }
}

$publicado = Join-Path $raiz 'publicar\instalador'
if (Test-Path $publicado) { Remove-Item $publicado -Recurse -Force }

Write-Host "Publicando a versão $versao ($Runtime)..." -ForegroundColor Cyan
dotnet publish $projeto -c Release -r $Runtime --self-contained true -o $publicado --nologo `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'A publicação falhou.' }
# Símbolos de depuração das bibliotecas nativas (SkiaSharp etc.) não são necessários para usar o aplicativo.
Get-ChildItem $publicado -Filter *.pdb | Remove-Item -Force

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if (-not $iscc) {
    Write-Host ""
    Write-Host "Inno Setup 6 não encontrado: o instalador não foi gerado." -ForegroundColor Yellow
    Write-Host "Instale em https://jrsoftware.org/isdl.php e rode este script de novo."
    Write-Host "O aplicativo publicado está em: $publicado"
    return
}

$parametros = @("/DVersao=$versao", "/DOrigem=$publicado")
if ($Runtime -eq 'win-x64') { $parametros += '/DX64' }
& $iscc @parametros (Join-Path $PSScriptRoot 'ControleFinanceiro.iss')
if ($LASTEXITCODE -ne 0) { throw 'O Inno Setup falhou ao gerar o instalador.' }

Write-Host ""
Write-Host "Instalador gerado em: $(Join-Path $PSScriptRoot "saida\ControleFinanceiro-Setup-$versao.exe")" -ForegroundColor Green

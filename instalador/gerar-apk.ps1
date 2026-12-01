<#
.SYNOPSIS
    Gera o APK do aplicativo Android assinado com a chave própria (a mesma em todas as versões).

.DESCRIPTION
    Compila do zero (sem aproveitar compilações anteriores, que já geraram APK incompleto) e copia o resultado para
    instalador\saida\ControleFinanceiro-Android-<versão>.apk. A versão vem de <ApplicationDisplayVersion> em
    src\ControleFinanceiro.Movel.Android\ControleFinanceiro.Movel.Android.csproj.

    A chave: -Chave (padrão: %USERPROFILE%\ControleFinanceiro-Assinatura\controlefinanceiro.keystore) e a senha na
    variável CF_ANDROID_KEYSTORE_SENHA ou no arquivo senha.txt ao lado da chave. Nunca no Git.
    Requer a carga de trabalho android do .NET, um JDK 17+ (JAVA_HOME) e o Android SDK (ANDROID_HOME).

    -SemNotificacoes gera o APK sem a leitura das notificações dos bancos (...-<versão>-sem-notificacoes.apk).

.EXAMPLE
    .\instalador\gerar-apk.ps1
#>
param(
    [string]$Chave = (Join-Path $env:USERPROFILE 'ControleFinanceiro-Assinatura\controlefinanceiro.keystore'),
    [switch]$SemNotificacoes
)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot -Parent
$pastaProjeto = Join-Path $raiz 'src\ControleFinanceiro.Movel.Android'
$projeto = Join-Path $pastaProjeto 'ControleFinanceiro.Movel.Android.csproj'
$versao = ([xml](Get-Content $projeto -Raw)).Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1
if (-not $versao) { throw "Defina <ApplicationDisplayVersion> em $projeto." }

# Chave e senha
if (-not (Test-Path $Chave)) { throw "Chave de assinatura não encontrada: $Chave" }
if (-not $env:CF_ANDROID_KEYSTORE_SENHA) {
    $arquivoSenha = Join-Path (Split-Path $Chave -Parent) 'senha.txt'
    if (-not (Test-Path $arquivoSenha)) { throw 'Informe a senha da chave em CF_ANDROID_KEYSTORE_SENHA (ou senha.txt ao lado da chave).' }
    $env:CF_ANDROID_KEYSTORE_SENHA = (Get-Content $arquivoSenha -Raw).Trim()
}
$env:CF_ANDROID_KEYSTORE = (Resolve-Path $Chave).Path

# JDK e Android SDK: das variáveis de ambiente ou dos lugares de costume.
$jdk = @($env:JAVA_HOME) + (Get-ChildItem "$env:ProgramFiles\Microsoft\jdk-*" -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending | ForEach-Object FullName) |
    Where-Object { $_ -and (Test-Path (Join-Path $_ 'bin\keytool.exe')) } | Select-Object -First 1
$sdk = @($env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, (Join-Path $env:LOCALAPPDATA 'Android\Sdk')) |
    Where-Object { $_ -and (Test-Path (Join-Path $_ 'platform-tools')) } | Select-Object -First 1
$extras = @()
if ($jdk) { $extras += "-p:JavaSdkDirectory=$jdk"; $env:JAVA_HOME = $jdk }
if ($sdk) { $extras += "-p:AndroidSdkDirectory=$sdk" }
$sufixo = ''
if ($SemNotificacoes) { $extras += '-p:LerNotificacoes=false'; $sufixo = '-sem-notificacoes' }

# Sempre do zero.
foreach ($pasta in 'bin', 'obj') {
    $caminho = Join-Path $pastaProjeto $pasta
    if (Test-Path $caminho) { Remove-Item $caminho -Recurse -Force }
}

Write-Host "Gerando o APK $versao$sufixo..." -ForegroundColor Cyan
dotnet publish $projeto -c Release -f net10.0-android --nologo @extras
if ($LASTEXITCODE -ne 0) { throw 'A geração do APK falhou.' }

$gerado = Get-ChildItem (Join-Path $pastaProjeto 'bin\Release\net10.0-android\publish') -Filter '*-Signed.apk' | Select-Object -First 1
if (-not $gerado) { throw 'O APK assinado não foi encontrado na pasta de publicação.' }

$saida = Join-Path $raiz 'instalador\saida'
New-Item -ItemType Directory -Force $saida | Out-Null
$destino = Join-Path $saida "ControleFinanceiro-Android-$versao$sufixo.apk"
Copy-Item $gerado.FullName $destino -Force

# Confere a assinatura (com o apksigner do SDK, se houver).
$apksigner = if ($sdk) { Get-ChildItem (Join-Path $sdk 'build-tools') -Recurse -Filter 'apksigner.bat' -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1 }
if ($apksigner) {
    $certificado = (& $apksigner.FullName verify --print-certs $destino 2>&1 | Out-String) -split "`n" | Where-Object { $_ -match 'certificate DN' } | Select-Object -First 1
    if (-not $certificado -or $certificado -notmatch 'Controle Financeiro') { throw "O APK não ficou assinado com a chave própria: $certificado" }
    Write-Host "Assinatura conferida: $($certificado.Trim())" -ForegroundColor Green
}

Write-Host ""
Write-Host "APK pronto: $destino" -ForegroundColor Green

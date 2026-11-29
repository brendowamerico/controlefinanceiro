; Instalador do Controle Financeiro (Inno Setup 6). Gere com instalador\gerar-instalador.ps1,
; que publica o aplicativo e passa a versão (/DVersao) e a pasta publicada (/DOrigem).
;
; Instala na pasta do usuário (sem pedir administrador). Os dados ficam em %LOCALAPPDATA%\ControleFinanceiro
; e não são tocados pela instalação nem pela desinstalação. Para atualizar, basta rodar o instalador de uma
; versão nova por cima: o aplicativo faz um backup do banco antes de atualizar a estrutura.

#ifndef Versao
  #define Versao "1.0.0"
#endif
#ifndef Origem
  #define Origem "..\publicar\instalador"
#endif

[Setup]
AppId={{8F1B6C2E-4D7A-4B9E-9C1F-3A5D2E7B6C90}
AppName=Controle Financeiro
AppVersion={#Versao}
AppVerName=Controle Financeiro {#Versao}
AppPublisher=Controle Financeiro
DefaultDirName={localappdata}\Programs\ControleFinanceiro
DefaultGroupName=Controle Financeiro
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=saida
OutputBaseFilename=ControleFinanceiro-Setup-{#Versao}
SetupIconFile=..\src\ControleFinanceiro.App\Recursos\lucro-financeiro.ico
UninstallDisplayIcon={app}\ControleFinanceiro.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
#ifdef X64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Origem}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Controle Financeiro"; Filename: "{app}\ControleFinanceiro.exe"
Name: "{autodesktop}\Controle Financeiro"; Filename: "{app}\ControleFinanceiro.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ControleFinanceiro.exe"; Description: "{cm:LaunchProgram,Controle Financeiro}"; Flags: nowait postinstall skipifsilent
; Atualização automática: o aplicativo roda o instalador em modo silencioso e fecha; aqui ele é aberto de novo.
Filename: "{app}\ControleFinanceiro.exe"; Flags: nowait skipifnotsilent

; Inno Setup 6 script for the per-user installer (no admin rights needed).
; Build the app in Release first, then: ISCC.exe installer\NautaConnectPlus.iss
; Output: dist\NautaConnectPlus-Setup.exe

#define AppName "NautaConnectPlus"
#define AppExe "NautaConnectPlus.exe"
#define AppUrl "https://github.com/ppmaluch/nautaconnectplus-windows"
#define SourceExe AddBackslash(SourcePath) + "..\src\NautaConnect.App\bin\Release\net48\" + AppExe

#if !FileExists(SourceExe)
  #error Build the app first: dotnet build src/NautaConnect.App/NautaConnect.App.csproj -c Release
#endif

; The version comes from the exe, so the two can never disagree.
#define VerMajor
#define VerMinor
#define VerPatch
#define VerBuild
#expr GetVersionComponents(SourceExe, VerMajor, VerMinor, VerPatch, VerBuild)
#define AppVersion Str(VerMajor) + "." + Str(VerMinor) + "." + Str(VerPatch)

[Setup]
; Never change AppId: upgrades and uninstall find the existing install through it.
AppId={{7B0E5C1D-3F62-4A8B-9C47-5D1E2A96F0B3}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
; Windows 10 1903, the first version that ships .NET Framework 4.8.
MinVersion=10.0.18362
; Same mutex as Program.cs: setup and uninstall ask the user to quit a running app.
AppMutex=Local\NautaConnectPlus.SingleInstance
OutputDir=..\dist
OutputBaseFilename={#AppName}-Setup
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

// The app itself writes the "Start with Windows" entry (StartupRegistration.cs).
// Remove it only when it points at this install, not at a portable copy.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if (CurUninstallStep = usUninstall)
    and RegQueryStringValue(HKCU, RunKey, '{#AppName}', Command)
    and (CompareText(Command, '"' + ExpandConstant('{app}\{#AppExe}') + '"') = 0) then
    RegDeleteValue(HKCU, RunKey, '{#AppName}');
end;

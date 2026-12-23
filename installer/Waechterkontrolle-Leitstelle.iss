; Inno-Setup-Skript für Wächterkontrolle Leitstelle. Aufruf über bauen.ps1 (übergibt Version und Quellordner).
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef Quelle
  #define Quelle "..\publish"
#endif

[Setup]
AppId={{DFAB1839-B8AA-4BD6-B305-890B04E673C6}
AppName=Wächterkontrolle Leitstelle
AppVersion={#AppVersion}
AppPublisher=WsISMoto
AppPublisherURL=https://github.com/WsISMoto/Waechterkontrolle
DefaultDirName={autopf}\Waechterkontrolle-Leitstelle
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\ausgabe
OutputBaseFilename=Waechterkontrolle-Leitstelle-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE
SetupIconFile=..\src\Waechterkontrolle.Leitstelle.App\Ressourcen\leitstelle.ico
UninstallDisplayIcon={app}\Waechterkontrolle-Leitstelle.exe
CloseApplications=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "Symbol auf dem Desktop erstellen"; GroupDescription: "Zusätzliche Verknüpfungen:"; Flags: unchecked

[Files]
Source: "{#Quelle}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\DRITTLIZENZEN.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\Apache-2.0.txt"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Wächterkontrolle Leitstelle"; Filename: "{app}\Waechterkontrolle-Leitstelle.exe"
Name: "{autodesktop}\Wächterkontrolle Leitstelle"; Filename: "{app}\Waechterkontrolle-Leitstelle.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Waechterkontrolle-Leitstelle.exe"; Description: "Wächterkontrolle Leitstelle starten"; Flags: nowait postinstall skipifsilent

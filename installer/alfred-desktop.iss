#ifndef MyAppVersion
  #error MyAppVersion is required
#endif
#ifndef SourceDir
  #error SourceDir is required
#endif

[Setup]
AppId={{BE45BE5C-BA8D-4D36-AB89-03D9ED358CB7}
AppName=Alfred Desktop
AppVersion={#MyAppVersion}
AppPublisher=Alfred
DefaultDirName={localappdata}\Programs\Alfred Desktop
DefaultGroupName=Alfred Desktop
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\ui\Alfred.UI\Assets\icon.ico
UninstallDisplayIcon={app}\Alfred.Desktop.exe
LicenseFile=..\LICENSE.txt
CloseApplications=no
RestartApplications=no
UninstallDisplayName=Alfred Desktop

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear acceso directo de Alfred Desktop en el escritorio"; Flags: checkedonce

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Alfred Desktop"; Filename: "{app}\Alfred.Desktop.exe"; WorkingDir: "{app}"
Name: "{group}\Primeros pasos"; Filename: "{sys}\notepad.exe"; Parameters: """{app}\PRIMEROS-PASOS.txt"""
Name: "{group}\Desinstalar Alfred Desktop"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Alfred Desktop"; Filename: "{app}\Alfred.Desktop.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Alfred.Desktop.exe"; Description: "Abrir Alfred Desktop"; Flags: nowait postinstall skipifsilent unchecked

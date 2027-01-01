[Setup]
AppId=NanzLab.EasyDeX
AppName=EasyDeX
AppVersion={#GetStringFileInfo("..\artifacts\win-x64\EasyDeX.exe", "ProductVersion")}
AppPublisher=NanzLab
DefaultDirName={localappdata}\Programs\EasyDeX
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\EasyDeX.exe
SetupIconFile=..\assets\EasyDeX.ico
OutputDir=..\artifacts
OutputBaseFilename=EasyDeX-Setup-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "..\artifacts\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\EasyDeX"; Filename: "{app}\EasyDeX.exe"

[Run]
Filename: "{app}\EasyDeX.exe"; Description: "Launch EasyDeX"; Flags: nowait postinstall skipifsilent

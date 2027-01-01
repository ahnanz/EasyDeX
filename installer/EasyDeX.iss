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
AppPublisherURL=https://github.com/ahnanz/EasyDeX
AppUpdatesURL=https://github.com/ahnanz/EasyDeX/releases

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\EasyDeX"; Filename: "{app}\EasyDeX.exe"
Name: "{autodesktop}\EasyDeX"; Filename: "{app}\EasyDeX.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\EasyDeX.exe"; Description: "Launch EasyDeX"; Flags: nowait postinstall skipifsilent

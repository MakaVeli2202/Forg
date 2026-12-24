[Setup]
AppId=Forg.MakaVeli2202
AppName=Forge
AppVersion={#BuildVersion}
DefaultDirName={localappdata}\Programs\Forge
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=dist
OutputBaseFilename=Forge-Setup
SetupIconFile=Forge\Assets\Icons\Designer.ico
UninstallDisplayIcon={app}\Forge.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no

[Files]
Source: "publish\Forge.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\Config\apps.json"; DestDir: "{app}\Config"; Flags: ignoreversion
Source: "publish\Config\dns.json"; DestDir: "{app}\Config"; Flags: ignoreversion
Source: "publish\Config\tweaks.json"; DestDir: "{app}\Config"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Forge"; Filename: "{app}\Forge.exe"; WorkingDir: "{app}"

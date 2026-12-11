#define MyAppName "Belal"
#define MyAppVersion "1.0.0"
#define MyAppExeName "Belal.exe"
#define ProjectDir AddBackslash(SourcePath)

[Setup]
AppId={{A6C2F8D1-4B73-4D90-9E2A-7C1F5B8D3A61}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={autopf}\Belal
DefaultGroupName=Belal
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
SetupIconFile={#ProjectDir}Belal.App\Assets\belal.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName=Belal
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir={#ProjectDir}dist
OutputBaseFilename=Belal-Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#ProjectDir}publish\Belal-Windows-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Icons]
Name: "{autoprograms}\Belal"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\Belal"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch Belal"; Flags: postinstall nowait skipifsilent

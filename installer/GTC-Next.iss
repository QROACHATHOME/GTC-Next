; Build the app first:  dotnet publish src/ThemeStudio -c Release -o dist/app --self-contained true
; Then:                 ISCC installer\GTC-Next.iss
#define AppVersion "1.1.0"
[Setup]
AppId={{6B0E3C52-3D0B-4B7E-9A51-0F5C7C2B8E11}
AppName=GTC-Next
AppVerName=GTC-Next {#AppVersion}
AppVersion={#AppVersion}
AppPublisher=GTC-Next
AppPublisherURL=https://github.com/QROACHATHOME/GTC-Next
AppSupportURL=https://github.com/QROACHATHOME/GTC-Next/issues
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\GTC-Next
DefaultGroupName=GTC-Next
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile=..\LICENSE
SetupIconFile=..\src\ThemeStudio\GTC-Next.ico
UninstallDisplayIcon={app}\GTC-Next.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename=GTC-Next-{#AppVersion}-Setup
[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
[Files]
Source: "..\dist\app\*"; DestDir: "{app}"; Excludes: "UserData"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{autoprograms}\GTC-Next"; Filename: "{app}\GTC-Next.exe"; Comment: "Game Theme Creator"
Name: "{autodesktop}\GTC-Next"; Filename: "{app}\GTC-Next.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\GTC-Next.exe"; Description: "{cm:LaunchProgram,GTC-Next}"; Flags: nowait postinstall skipifsilent

[Setup]
AppId=MiniChatGPTCleaner
AppName=Mini ChatGPT Cleaning Agent
AppVersion=1.8.0
DefaultDirName={localappdata}\Programs\MiniChatGPTCleaner
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\MiniCleaner.exe
SetupIconFile=Cleaner.ico
OutputDir=dist
OutputBaseFilename=MiniCleaner-Setup
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
[Files]
Source: "bin\setup-files\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
[Icons]
Name: "{userprograms}\Mini Cleaner"; Filename: "{app}\MiniCleaner.exe"
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "MiniChatGPTCleaner"; Flags: dontcreatekey uninsdeletevalue
[Run]
Filename: "{app}\MiniCleaner.exe"; Description: "Open Mini Cleaner"; Flags: postinstall nowait skipifsilent

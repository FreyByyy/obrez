; Установщик Obrez. Запускается из build.ps1, который передаёт версию и папки.
[Setup]
AppId={{7C0B1A52-5D0E-4B7E-9C39-0B7E2A41D6F3}
AppName=Obrez
AppVersion={#Version}
AppVerName=Obrez {#Version}
DefaultDirName={autopf}\Obrez
DisableProgramGroupPage=yes
DisableDirPage=auto
; Ставится для текущего пользователя, права администратора не нужны
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#Output}
OutputBaseFilename=Obrez-{#Version}-setup
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\Obrez.exe
WizardStyle=modern
; ffmpeg.exe и ffprobe.exe почти одинаковые: большой словарь сжимает второй почти в ноль
Compression=lzma2/fast
LZMADictionarySize=196608
LZMAUseSeparateProcess=yes
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\Obrez"; Filename: "{app}\Obrez.exe"
Name: "{autodesktop}\Obrez"; Filename: "{app}\Obrez.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Obrez.exe"; Description: "{cm:LaunchProgram,Obrez}"; Flags: nowait postinstall skipifsilent

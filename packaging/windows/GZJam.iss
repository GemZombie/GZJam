; Windows installer for GZJam (Inno Setup 6). Built by .github/workflows/release.yml:
;   iscc /DVersion=1.2.0 /DSourceDir=<publish folder> /DOutputDir=<dir> packaging\windows\GZJam.iss
;
; Installs for the current user (no administrator prompt) into %LOCALAPPDATA%\Programs\GZJam.
; GZCrate, the collection's companion app (#76), is a component, a preview left unticked: its few files
; go in the same folder, sharing GZJam's .NET runtime and libraries, with its own Start menu entry.
; Uninstalling removes the program only: settings, the library database and the DJ's data in
; %APPDATA%\GZJam and %LOCALAPPDATA%\GZJam are left alone, and music files are never touched.

#ifndef Version
  #define Version "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\publish"
#endif

[Setup]
AppId={{6D3F3C2A-8E54-4B1F-9C6E-2A7F0B9D4E11}
AppName=GZJam
AppVersion={#Version}
AppVerName=GZJam {#Version}
AppPublisher=GemZombie
DefaultDirName={autopf}\GZJam
DefaultGroupName=GZJam
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=GZJam-{#Version}-windows-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\GZJam.exe
SetupIconFile=..\..\src\GZJam.App\Assets\gzjam.ico
CloseApplications=yes
; Song files open with GZJam (#336): Explorer is told the file types changed
ChangesAssociations=yes

[Types]
Name: "gzjam"; Description: "GZJam"
Name: "full"; Description: "GZJam and GZCrate (preview)"
Name: "custom"; Description: "Choose"; Flags: iscustom

[Components]
Name: "gzjam"; Description: "GZJam, the DJ app"; Types: gzjam full custom; Flags: fixed
Name: "gzcrate"; Description: "GZCrate (preview): tidy your music collection's tags and covers, and rip CDs"; Types: full

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; Excludes: "\GZCrate.*,\basscd.dll,\bassenc*.dll"; DestDir: "{app}"; Components: gzjam; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\GZCrate.*"; DestDir: "{app}"; Components: gzcrate; Flags: ignoreversion
; Reading CDs, and the FLAC and MP3 encoders (#41)
Source: "{#SourceDir}\basscd.dll"; DestDir: "{app}"; Components: gzcrate; Flags: ignoreversion
Source: "{#SourceDir}\bassenc*.dll"; DestDir: "{app}"; Components: gzcrate; Flags: ignoreversion

[InstallDelete]
; GZCrate left out of an install over one that had it: its files go, its shortcut with them.
Type: files; Name: "{app}\GZCrate.*"; Components: not gzcrate
Type: files; Name: "{app}\basscd.dll"; Components: not gzcrate
Type: files; Name: "{app}\bassenc*.dll"; Components: not gzcrate
Type: files; Name: "{autoprograms}\GZCrate.lnk"; Components: not gzcrate

[Registry]
; GZJam as a player for song files (#336): in Explorer's "Open with" for each kind it plays,
; per user (or for everyone, if installed so). It never takes over a default: Windows leaves
; that to the DJ ("Always", or Settings > Default apps).
Root: HKA; Subkey: "Software\Classes\GZJam.Song"; ValueType: string; ValueName: ""; ValueData: "Song"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\GZJam.Song\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\GZJam.exe,0"
Root: HKA; Subkey: "Software\Classes\GZJam.Song\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\GZJam.exe"" ""%1"""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "GZJam"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\GZJam.exe"" ""%1"""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".mp3"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".mp2"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".ogg"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".wav"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".aif"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".aiff"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".flac"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".opus"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".m4a"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".aac"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\GZJam.exe\SupportedTypes"; ValueType: string; ValueName: ".wma"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\.mp3\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.mp2\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.ogg\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.wav\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.aif\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.aiff\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.flac\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.opus\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.m4a\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.aac\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.wma\OpenWithProgids"; ValueType: string; ValueName: "GZJam.Song"; ValueData: ""; Flags: uninsdeletevalue

[Icons]
Name: "{autoprograms}\GZJam"; Filename: "{app}\GZJam.exe"
Name: "{autodesktop}\GZJam"; Filename: "{app}\GZJam.exe"; Tasks: desktopicon
Name: "{autoprograms}\GZCrate"; Filename: "{app}\GZCrate.exe"; Components: gzcrate

[Run]
Filename: "{app}\GZJam.exe"; Description: "{cm:LaunchProgram,GZJam}"; Flags: nowait postinstall skipifsilent

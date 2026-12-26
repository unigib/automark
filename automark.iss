[Setup]
AppName=AutoMark
AppVersion=1.0.0
AppPublisher=University of Gibraltar
AppPublisherURL=https://github.com/unigib/automark
AppSupportURL=https://github.com/unigib/automark
AppUpdatesURL=https://github.com/unigib/automark
AppId={{6A86F1B5-0C74-4F3D-9EAF-2D4B8C0E3B21}
DefaultDirName={autopf}\AutoMark
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=AutoMark.ico
UninstallDisplayIcon={app}\AutoMark.exe
OutputDir=Output
OutputBaseFilename=AutoMark-Setup
Compression=lzma
SolidCompression=yes
PrivilegesRequired=lowest

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\AutoMark"; Filename: "{app}\AutoMark.exe"
Name: "{autodesktop}\AutoMark"; Filename: "{app}\AutoMark.exe"
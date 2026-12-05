; DeployOps.Desktop Inno Setup 7 安装脚本
; 适配 ReleaseStudio 宏参数，同时支持在 Inno Setup IDE 中直接打开编译

#ifndef AppVersion
  #define AppVersion "V0.0.0+3"
#endif
#ifndef AppNumericVersion
  #define AppNumericVersion "0.0.0.3"
#endif
#ifndef SourceDir
  #define SourceDir "Publish"
#endif
#ifndef OutputDir
  #define OutputDir "dist\Installer"
#endif

#ifndef MyAppName
  #define MyAppName "DeployOps"
#endif
#ifndef MyAppPublisher
  #define MyAppPublisher "DeployOps"
#endif
#ifndef MyAppExeName
  #define MyAppExeName "DeployOps.exe"
#endif

[Setup]
AppId={{31748027-8B51-4ED2-83B5-D02D4B375165}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppVerName={#MyAppName} {#AppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#AppNumericVersion}
VersionInfoDescription=DeployOps 远端部署与服务管理安装包
VersionInfoProductName={#MyAppName}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=no
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#if FileExists(SourcePath + "src\DeployOps.Desktop\项目2.ico")
SetupIconFile=src\DeployOps.Desktop\项目2.ico
#elif FileExists(SourcePath + "项目2.ico")
SetupIconFile=项目2.ico
#endif
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
OutputDir={#OutputDir}
OutputBaseFilename={#MyAppName}_Setup_{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no

[Languages]
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; 升级/覆盖安装前先清理旧版前端静态资源，避免旧 hash 文件残留；不触碰 %LocalAppData%\DeployOps 用户数据
Type: filesandordirs; Name: "{app}\wwwroot"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.staticwebassets.endpoints.json,appsettings.Development.json,web.config"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
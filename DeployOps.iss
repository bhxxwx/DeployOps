; DeployOps Inno Setup 打包脚本
; 默认打包项目根目录下的 Publish\ 文件夹输出到 dist\Installer\
; 可通过 ISCC /DMyAppVersion=1.0.1 /DSourceDirPath=dist\DeployOps DeployOps.iss 覆盖参数

#ifndef MyAppName
  #define MyAppName "DeployOps"
#endif
#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif
#ifndef MyAppPublisher
  #define MyAppPublisher "DeployOps"
#endif
#ifndef MyAppExeName
  #define MyAppExeName "DeployOps.exe"
#endif
#ifndef SourceDirPath
  #define SourceDirPath "Publish"
#endif

[Setup]
AppId={{31748027-8B51-4ED2-83B5-D02D4B375165}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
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
SetupIconFile=项目2.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
OutputDir=dist\Installer
OutputBaseFilename=DeployOps-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; 升级/覆盖安装前先清理旧版前端静态资源，避免旧 hash 文件残留；不触碰 %LocalAppData%\DeployOps 用户数据
Type: filesandordirs; Name: "{app}\wwwroot"

[Files]
Source: "{#SourceDirPath}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.staticwebassets.endpoints.json,appsettings.Development.json,web.config"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

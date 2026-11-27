; SwiftDL 安装脚本（Inno Setup 6.3+）
; 安装范围：当前用户，无需管理员权限；协议、开机自启均写入 HKCU。
; 编译前先生成发布目录：powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
; 编译方式：Inno Setup Compiler 打开本文件 → Build，或 ISCC.exe installer\SwiftDL.iss

#define AppName "SwiftDL"
#define AppVersion "0.3.0"
#define AppPublisher "SwiftDL"
#define AppExe "SwiftDL.App.exe"
#define SourceDir "..\dist\SwiftDL-0.3.0-win-x64"

[Setup]
AppId={{9D3A6E2C-4F71-4B0E-9C1A-3B8E5D2F7A61}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\{#AppName}
; 安装向导允许用户自选或直接输入任意目录（如 D:\Tools\SwiftDL），不存在的目录会自动创建。
DisableDirPage=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist\installer
OutputBaseFilename=SwiftDL-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
CloseApplications=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 如需中文安装界面：下载 ChineseSimplified.isl 放入 Inno Setup 的 Languages 目录，
; 然后取消下面两行注释。
; Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式:"
Name: "autostart"; Description: "开机时自动启动（托盘运行）"; GroupDescription: "启动选项:"
Name: "launchapp"; Description: "安装完成后启动 SwiftDL"; GroupDescription: "启动选项:"

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\extension\*"; DestDir: "{app}\extension"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\SwiftDL"; Filename: "{app}\{#AppExe}"
Name: "{group}\卸载 SwiftDL"; Filename: "{uninstallexe}"
Name: "{autodesktop}\SwiftDL"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; swiftdl:// 协议：浏览器在客户端未运行时可通过它唤起应用并弹出下载确认窗口。
Root: HKCU; Subkey: "Software\Classes\swiftdl"; ValueType: string; ValueName: ""; ValueData: "URL:SwiftDL Protocol"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\swiftdl"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\swiftdl\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKCU; Subkey: "Software\Classes\swiftdl\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
; 资源管理器 .torrent 文件右键「用 SwiftDL 下载」。
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.torrent\shell\SwiftDL"; ValueType: string; ValueName: ""; ValueData: "用 SwiftDL 下载"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.torrent\shell\SwiftDL"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#AppExe},0"
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.torrent\shell\SwiftDL\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" --torrent ""%1"""
; 开机自启（勾选任务时写入）。
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SwiftDL"; ValueData: """{app}\{#AppExe}"" --tray"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "启动 SwiftDL"; Flags: nowait postinstall skipifsilent; Tasks: launchapp
Filename: "{app}\extension"; Description: "打开浏览器扩展目录（用于加载扩展）"; Flags: shellexec nowait postinstall skipifsilent

[Code]
procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpFinished then
    WizardForm.FinishedLabel.Caption :=
      'SwiftDL 已安装完成。' + #13#10 + #13#10 +
      '启用浏览器右键下载（只需设置一次）：' + #13#10 +
      '1. 在 Edge 打开 edge://extensions，打开「开发者模式」' + #13#10 +
      '2. 点「加载解压缩的扩展」' + #13#10 +
      '3. 选择：' + ExpandConstant('{app}') + '\extension' + #13#10 + #13#10 +
      '本地种子文件：在资源管理器右键 .torrent 文件，选择「用 SwiftDL 下载」。' + #13#10 + #13#10 +
      '提示：DASH 音视频合并需要 ffmpeg（LGPL 构建），放入 PATH 或设置 SWIFTLD_FFMPEG 环境变量。';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\SwiftDL');
    if DirExists(DataDir) then
      if MsgBox('是否同时删除配置、任务记录与 torrent 缓存？' + #13#10 + DataDir, mbConfirmation, MB_YESNO) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;

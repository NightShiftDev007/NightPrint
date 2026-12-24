#define AppName "NightPrint"
#define Exe "NightPrint.exe"
#define Home "https://github.com/NightShiftDev007/NightPrint"
[Setup]
AppId=NightShiftDev007.NightPrint
AppName={#AppName}
AppVersion={#Version}
AppPublisher=NightShiftDev007
AppPublisherURL={#Home}
AppSupportURL={#Home}/issues
AppUpdatesURL={#Home}/releases
VersionInfoVersion={#Version}.0
VersionInfoCompany=NightShiftDev007
VersionInfoDescription=NightPrint Windows x64
DefaultDirName={localappdata}\Programs\NightPrint
DefaultGroupName={#AppName}
UsePreviousGroup=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableDirPage=no
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
SetupIconFile=..\prototypes\Argus\Assets\NightPrint.ico
UninstallDisplayIcon={app}\{#Exe}
OutputDir={#OutDir}
OutputBaseFilename=NightPrint-{#Version}-win-x64-Setup
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes
UsePreviousTasks=yes
ShowLanguageDialog=auto

[Languages]
Name: "zhcn"; MessagesFile: "compiler:Default.isl,{#ZhFile}"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Messages]
zhcn.WelcomeLabel2=基于 PrintPile 二次开发，界面灵感来自 Argus。%n%n安装包包含 .NET 8 和中英文离线 OCR 模型。仅为当前用户安装，保留独立的应用数据。
en.WelcomeLabel2=Based on PrintPile, with interface inspiration from Argus.%n%nIncludes .NET 8 and local Chinese and English OCR models. This installation is for your Windows account.

[CustomMessages]
zhcn.MenuTask=在资源管理器右键菜单中添加「加入 NightPrint 打印队列」
en.MenuTask=Add NightPrint to the File Explorer context menu

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "explorer"; Description: "{cm:MenuTask}"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "NightPrint.installed"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Parameters: "--register-menu"; Tasks: explorer; Flags: runhidden waituntilterminated
Filename: "{app}\{#Exe}"; Parameters: "--unregister-menu"; Tasks: not explorer; Flags: runhidden waituntilterminated
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#Exe}"; Parameters: "--uninstall-integration"; RunOnceId: "RemoveNightPrintIntegration"; Flags: runhidden waituntilterminated skipifdoesntexist

[Code]
const
  PreviousName = '夜印 NightPrint';

// Upgrade only the old installer-created links pointing at this installation.
procedure RetireOldLink(const ShortcutPath: String);
var
  Shell, Link: Variant;
begin
  if not FileExists(ShortcutPath) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(ShortcutPath);
    if (CompareText(Link.TargetPath, ExpandConstant('{app}\{#Exe}')) = 0) and
       (Link.Arguments = '') then
      DeleteFile(ShortcutPath);
  except
    Log('Could not verify the previous shortcut. Leaving it unchanged.');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  OldGroup: String;
begin
  if CurStep <> ssPostInstall then Exit;
  OldGroup := ExpandConstant('{userprograms}\') + PreviousName;
  RetireOldLink(OldGroup + '\' + PreviousName + '.lnk');
  RetireOldLink(ExpandConstant('{userdesktop}\') + PreviousName + '.lnk');
  if DirExists(OldGroup) then RemoveDir(OldGroup);
end;

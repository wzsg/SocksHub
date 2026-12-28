[Setup]
AppId=SocksHub
AppName=SocksHub
AppVersion={#Version}
AppPublisher=SocksHub
AppPublisherURL=https://github.com/wzsg/SocksHub
DefaultDirName={autopf}\SocksHub
DefaultGroupName=SocksHub
DisableProgramGroupPage=yes
DisableDirPage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
WizardStyle=modern
SetupIconFile=..\assets\SocksHub.ico
UninstallDisplayIcon={app}\SocksHub.exe
Compression=lzma2/fast
SolidCompression=yes
OutputDir=..\artifacts\release
OutputBaseFilename=SocksHub-{#Version}-win-x64-Setup
[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "{#Stage}\ChineseSimplified.isl"
[CustomMessages]
zh.Auto=登录时启动 SocksHub
en.Auto=Launch SocksHub at sign-in
zh.Service=安装 Windows 服务（独立账号库，限当前安装管理员管理）
en.Service=Install Windows service (separate accounts, managed by installing admin)
zh.Firewall=允许专用网络的本地子网访问（默认 TCP 1080 和 UDP 中继）
en.Firewall=Allow local subnet on Private networks (TCP 1080 and UDP relay)
zh.Purge=删除此用户的桌面版账号、配置和统计？
en.Purge=Delete this user's desktop accounts, settings and statistics?
[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
Name: login; Description: "{cm:Auto}"; Flags: unchecked
Name: service; Description: "{cm:Service}"; Flags: unchecked; Check: IsAdminInstallMode
Name: firewall; Description: "{cm:Firewall}"; Flags: unchecked; Check: IsAdminInstallMode
[Files]
Source: "{#Stage}\Desktop\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "{#Stage}\Service\*"; DestDir: "{app}\Service"; Tasks: service; Flags: recursesubdirs ignoreversion
[Icons]
Name: "{group}\SocksHub"; Filename: "{app}\SocksHub.exe"
Name: "{autodesktop}\SocksHub"; Filename: "{app}\SocksHub.exe"; Tasks: desktopicon
Name: "{autostartup}\SocksHub"; Filename: "{app}\SocksHub.exe"; Tasks: login
[Run]
Filename: "{app}\SocksHub.exe"; Description: "SocksHub"; Flags: nowait postinstall skipifsilent
[Code]
function GetUserNameEx(Format: Integer; Buffer: String; var Size: Cardinal): Boolean;
 external 'GetUserNameExW@secur32.dll stdcall';
function Owner(Param: string): string;
var N: Cardinal;
begin
 N:=512;
 SetLength(Result,N);
 if not GetUserNameEx(2,Result,N) then RaiseException('Cannot identify administrator');
 SetLength(Result,N);
end;
function NextButtonClick(CurPageID: Integer): Boolean;
begin
 Result:=True;
 if (CurPageID=wpSelectTasks) and (WizardIsTaskSelected('service') or WizardIsTaskSelected('firewall')) and
 (CompareText(WizardDirValue,ExpandConstant('{commonpf64}\SocksHub'))<>0) then begin
 MsgBox('Please use the default Program Files directory for system components.',mbError,MB_OK);
 Result:=False;
 end;
end;
procedure InvokeTool(Tool, Args: string; Required: Boolean);
var Code: Integer;
begin
 if (not Exec(ExpandConstant('{sys}\'+Tool+'.exe'),Args,'',SW_HIDE,ewWaitUntilTerminated,Code)) or (Code<>0) then
 if Required then RaiseException(Tool+' failed: '+IntToStr(Code));
end;
procedure RemoveRules;
begin
 InvokeTool('netsh','advfirewall firewall delete rule name="SocksHub.Private.TCP"',False);
 InvokeTool('netsh','advfirewall firewall delete rule name="SocksHub.Private.UDP"',False);
end;
procedure RemoveHost;
begin
 if FileExists(ExpandConstant('{app}\Service\SocksHub.Service.exe')) and RegKeyExists(HKLM,'SYSTEM\CurrentControlSet\Services\SocksHub') then begin
 InvokeTool('sc','stop SocksHub',False);
 Sleep(1500);
 InvokeTool('sc','delete SocksHub',True);
 end;
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
 Result:='';
 if IsAdminInstallMode and (CompareText(WizardDirValue,ExpandConstant('{commonpf64}\SocksHub'))=0) then begin
 RemoveHost;
 RemoveRules;
 end else if WizardIsTaskSelected('service') or WizardIsTaskSelected('firewall') then Result:='System components require default machine installation.';
end;
procedure CurStepChanged(Step: TSetupStep);
var AppPath, Rule: String;
begin
 if (Step=ssPostInstall) and IsAdminInstallMode then begin
 AppPath:=ExpandConstant('{app}\SocksHub.exe');
 if WizardIsTaskSelected('service') then begin
 AppPath:=ExpandConstant('{app}\Service\SocksHub.Service.exe');
 InvokeTool('sc','create SocksHub binPath= "\"'+AppPath+'\" \"'+Owner('')+'\"" start= auto obj= "NT AUTHORITY\LocalService"',True);
 InvokeTool('sc','start SocksHub',True);
 end;
 if WizardIsTaskSelected('firewall') then begin
 Rule:=' dir=in action=allow profile=private remoteip=localsubnet program="'+AppPath+'"';
 InvokeTool('netsh','advfirewall firewall add rule name="SocksHub.Private.TCP" protocol=TCP localport=1080'+Rule,True);
 InvokeTool('netsh','advfirewall firewall add rule name="SocksHub.Private.UDP" protocol=UDP'+Rule,True);
 end;
 end;
end;
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
 if (Step=usUninstall) and IsAdminInstallMode then begin RemoveRules; RemoveHost; end;
 if (Step=usPostUninstall) and not UninstallSilent then
 if MsgBox(ExpandConstant('{cm:Purge}'),mbConfirmation,MB_YESNO or MB_DEFBUTTON2)=IDYES then begin
  DeleteFile(ExpandConstant('{localappdata}\SocksHub\hub.db'));
  DeleteFile(ExpandConstant('{localappdata}\SocksHub\preferences.json'));
 end;
end;

#ifndef Feed
  #define Feed "https://thankful.top/api/CloudSync/GetVersion?Client=WatermarkV3"
#endif
#ifndef Cdn
  #define Cdn "https://cdn.thankful.top"
#endif

[Setup]
AppId=Watermark.Win
AppName=轻影
AppVersion={#DesktopVersion}
VersionInfoProductName=Watermark.Win.Update
VersionInfoVersion={#DesktopVersion}.0
DefaultDirName={code:DefaultDirectory}
DisableDirPage=no
DirExistsWarning=no
UsePreviousAppDir=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed=x64compatible
Uninstallable=no
CreateUninstallRegKey=no
OutputBaseFilename=Watermark.Win.Update
SetupIconFile=..\..\Watermark.Avalonia\Assets\app.ico
ArchiveExtraction=full
CloseApplications=yes
RestartApplications=no

[Files]
Source: "Resolve-WindowsRelease.ps1"; Flags: dontcopy
Source: "{tmp}\payload.zip"; DestDir: "{app}"; ExternalSize: {#PayloadSize}; Flags: external extractarchive ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"

[Icons]
Name: "{userdesktop}\DaVinci Frame Master"; Filename: "{app}\Watermark.Win.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Watermark.Win.exe"; WorkingDir: "{app}"; Description: "打开轻影"; Flags: nowait postinstall skipifsilent

[Code]
function DefaultDirectory(Param: String): String;
var
  Shell, Shortcut: Variant;
  Path, Link: String;
begin
  Result := ExpandConstant('{localappdata}\Programs\Litograph');
  Path := ExpandConstant('{src}');
  if FileExists(AddBackslash(Path) + 'Watermark.Win.exe') then begin
    Result := Path;
    exit;
  end;
  Link := ExpandConstant('{userdesktop}\DaVinci Frame Master.lnk');
  if FileExists(Link) then try
    Shell := CreateOleObject('WScript.Shell');
    Shortcut := Shell.CreateShortcut(Link);
    Path := Shortcut.TargetPath;
    if (CompareText(ExtractFileName(Path), 'Watermark.Win.exe') = 0) and FileExists(Path) then
      Result := ExtractFileDir(Path);
  except
    Log('Could not read the legacy shortcut');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Page: TDownloadWizardPage;
  Status: Integer;
  VersionText: AnsiString;
  Args, Hash, URL: String;
begin
  Result := '';
  ExtractTemporaryFile('Resolve-WindowsRelease.ps1');
  Args := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "' +
    ExpandConstant('{tmp}\Resolve-WindowsRelease.ps1') + '" "{#Feed}" "{#Cdn}" "' +
    WizardDirValue + '" "' + ExpandConstant('{tmp}\release.txt') + '"';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Args, '',
      SW_HIDE, ewWaitUntilTerminated, Status) or
      not LoadStringFromFile(ExpandConstant('{tmp}\release.txt'), VersionText) then begin
    Result := '无法读取轻影 Windows 更新渠道。';
    exit;
  end;
  if Status <> 0 then begin
    Result := '检查更新失败。' + #13#10 + String(VersionText);
    exit;
  end;
  URL := '{#Cdn}/releases/windows/Litograph-Windows-' + String(VersionText) + '.zip';
  Page := CreateDownloadPage('正在下载轻影 ' + String(VersionText), '', nil);
  Page.Show;
  try
    try
      // The matching installer embeds the ZIP digest. An older installer obtains
      // the digest for the new release from its immutable CDN sidecar.
      if String(VersionText) = '{#DesktopVersion}' then Hash := '{#PayloadSHA256}'
      else begin
        DownloadTemporaryFile(URL + '.sha256', 'payload.sha256', '', nil);
        if not LoadStringFromFile(ExpandConstant('{tmp}\payload.sha256'), VersionText) then
          RaiseException('无法读取更新包校验值。');
        Hash := Trim(String(VersionText));
        if Length(Hash) <> 64 then RaiseException('无效的更新包校验值。');
      end;
      Page.Add(URL, 'payload.zip', Hash);
      Page.Download;
    except
      Result := GetExceptionMessage;
    end;
  finally
    Page.Hide;
  end;
end;

; Kariera per-user installer (Inno Setup 6).
; Build with scripts/build-installer.ps1, or directly:
;   ISCC /DMyAppVersion=0.1.0 /DPublishDir=..\artifacts\publish\win-x64 ^
;        /DWebView2Bootstrapper=..\installer\redist\MicrosoftEdgeWebview2Setup.exe kariera.iss
; No administrator rights are needed: everything installs under %LOCALAPPDATA%.
; The only network access at install time is the WebView2 Evergreen bootstrapper,
; and only when the runtime is missing (see docs/INSTALLER.md).

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0-dev"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif
#ifndef WebView2Bootstrapper
  #define WebView2Bootstrapper "..\installer\redist\MicrosoftEdgeWebview2Setup.exe"
#endif

#define MyAppName "Kariera"
#define MyAppExeName "Kariera.exe"
#define MyAppPublisher "Kariera"

[Setup]
; Stable GUID: never change it between releases, or upgrades stop replacing the old install.
AppId={{AC1D1C2B-7F46-47A2-A2C6-902EF4D930C1}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
; Per-user install: no UAC prompt, no HKLM writes.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts\installer
OutputBaseFilename=Kariera-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
; Close a running Kariera before replacing or removing files; do not restart it afterwards.
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
RestartApplications=no
ShowLanguageDialog=auto
; The installer is not signed by default. See docs/INSTALLER.md (SmartScreen) and scripts/sign-win.ps1.

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"

[CustomMessages]
english.TaskDesktop=Create a desktop shortcut
polish.TaskDesktop=Utwórz skrót na pulpicie
english.WebViewInstalling=Installing the Microsoft Edge WebView2 Runtime (required by Kariera)...
polish.WebViewInstalling=Instalowanie środowiska Microsoft Edge WebView2 (wymaganego przez Kariera)...
english.WebViewFailed=The Microsoft Edge WebView2 Runtime could not be installed. Kariera will not start until it is installed. Download it from https://developer.microsoft.com/microsoft-edge/webview2/ and run this installer again.
polish.WebViewFailed=Nie udało się zainstalować środowiska Microsoft Edge WebView2. Kariera nie uruchomi się bez niego. Pobierz je ze strony https://developer.microsoft.com/microsoft-edge/webview2/ i uruchom instalator ponownie.
english.UninstallDataQuestion=Delete all Kariera user data (documents, profile, applications) in %LOCALAPPDATA%\Kariera\Data?%n%nThis cannot be undone. The in-app "Delete everything" option does the same and also destroys the encryption key.
polish.UninstallDataQuestion=Usunąć wszystkie dane użytkownika Kariera (dokumenty, profil, aplikacje) z %LOCALAPPDATA%\Kariera\Data?%n%nTej operacji nie można cofnąć. Opcja „Usuń wszystko” w aplikacji robi to samo i dodatkowo niszczy klucz szyfrujący.

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The self-contained single-file app (produced by scripts/publish-win.ps1 or .sh).
Source: "{#PublishDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
; The WebView2 Evergreen bootstrapper is supplied at build time (not committed).
; It is copied to a temporary folder and only run when the runtime is missing.
Source: "{#WebView2Bootstrapper}"; DestDir: "{tmp}"; DestName: "MicrosoftEdgeWebview2Setup.exe"; Flags: deleteafterinstall; Check: NeedsWebView2

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Program files only; user data is handled in [Code] behind a question.
Type: filesandordirs; Name: "{app}"

[Code]
const
  // Evergreen WebView2 Runtime client key (Microsoft EdgeUpdate).
  WebView2ClientKey = '\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  // Silent, per-user when run without elevation. Downloads the runtime online.
  WebView2Switches = '/silent /install';

// Returns True when a non-empty, non-zero "pv" value exists in any location Microsoft documents.
function WebView2Installed(): Boolean;
var
  Version: String;
begin
  Result := False;
  if RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node' + WebView2ClientKey, 'pv', Version) then
    if (Version <> '') and (Version <> '0.0.0.0') then Result := True;
  if (not Result) and RegQueryStringValue(HKLM, 'SOFTWARE' + WebView2ClientKey, 'pv', Version) then
    if (Version <> '') and (Version <> '0.0.0.0') then Result := True;
  if (not Result) and RegQueryStringValue(HKCU, 'Software' + WebView2ClientKey, 'pv', Version) then
    if (Version <> '') and (Version <> '0.0.0.0') then Result := True;
end;

function NeedsWebView2(): Boolean;
begin
  Result := not WebView2Installed();
end;

// Runs the bootstrapper only when the runtime is missing, then checks again.
// A failure is reported with the manual download page; the app files stay installed.
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Path: String;
begin
  if CurStep = ssPostInstall then
  begin
    if NeedsWebView2() then
    begin
      Path := ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe');
      WizardForm.StatusLabel.Caption := ExpandConstant('{cm:WebViewInstalling}');
      if (not Exec(Path, WebView2Switches, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)) or
         (ResultCode <> 0) or NeedsWebView2() then
        MsgBox(ExpandConstant('{cm:WebViewFailed}'), mbError, MB_OK);
    end;
  end;
end;

// Asks before deleting user data. Default answer is "No" so an accidental Enter keeps the data.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\Kariera\Data');
    if DirExists(DataDir) then
      if MsgBox(ExpandConstant('{cm:UninstallDataQuestion}'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
        // Remove the empty parent folder too, if nothing else is in it.
        RemoveDir(ExpandConstant('{localappdata}\Kariera'));
      end;
  end;
end;

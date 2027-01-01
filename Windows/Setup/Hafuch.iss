; The installer, made with Inno Setup 6. First build the app, then this:
;   dotnet build Windows/App -c Release
;   iscc Windows\Setup\Hafuch.iss
; The result is build\windows\Hafuch-Setup.exe. It installs for the current user only, so Windows asks for no permission.

#define App "..\..\build\windows\Hafuch\bin\Release\net48\Hafuch.exe"

[Setup]
AppId=Hafuch
AppName=Hafuch
AppVersion={#GetStringFileInfo(App, "ProductVersion")}
UninstallDisplayName=Hafuch
AppPublisher=Gilad Kingsley
AppPublisherURL=https://github.com/GiladKingsley/hafuch
VersionInfoVersion={#GetVersionNumbersString(App)}
MinVersion=10.0
PrivilegesRequired=lowest
DefaultDirName={autopf}\Hafuch
DisableDirPage=yes
DisableProgramGroupPage=yes
; One that does not leave when asked, below, is closed.
CloseApplications=force
RestartApplications=no
UninstallDisplayIcon={app}\Hafuch.exe
SetupIconFile=..\App\Icons\hafuch.ico
; The colors of the settings window, and its keyboard.
WizardStyle=modern dark hidebevels
WizardSizePercent=100
WizardBackColor=#3A241A
WizardBackImageFile=back.png
WizardImageFile=side.png
WizardSmallImageFile=corner.png
ShowLanguageDialog=no
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\..\build\windows
OutputBaseFilename=Hafuch-Setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "he"; MessagesFile: "compiler:Languages\Hebrew.isl"

[Messages]
en.FinishedHeadingLabel=Hafuch is installed
en.FinishedLabel=It runs next to the clock, and you can always open it from the Start menu.
he.ReadyLabel1=הכול מוכן להתקנת [name] במחשב.
he.ReadyLabel2b=כדי להמשיך, לוחצים על "התקנה".
he.ButtonInstall=&התקנה
he.FinishedHeadingLabel=Hafuch מותקן
he.FinishedLabel=הוא פועל ליד השעון, ותמיד אפשר לפתוח אותו מתפריט התחל.
he.ClickFinish=כדי לצאת, לוחצים על "סיום".
he.ButtonFinish=&סיום

[CustomMessages]
he.LaunchProgram=לפתוח את %1

[Files]
Source: "{#App}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Hafuch"; Filename: "{app}\Hafuch.exe"

[Run]
Filename: "{app}\Hafuch.exe"; Description: "{cm:LaunchProgram,Hafuch}"; Flags: nowait postinstall skipifsilent

; What the app itself may have written, so that nothing stays behind.
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Hafuch"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "Hafuch"; Flags: uninsdeletevalue

[UninstallDelete]
Type: files; Name: "{userappdata}\Hafuch\settings.txt"
Type: dirifempty; Name: "{userappdata}\Hafuch"

[Code]
function OpenEvent(Access: Cardinal; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';
function DwmSetWindowAttribute(Window: HWND; What: Integer; var Value: Integer; Size: Integer): Integer; external 'DwmSetWindowAttribute@dwmapi.dll stdcall';

// Makes the title bar one with what is below it, where Windows lets us.
procedure InitializeWizard;
var
  Coffee: Integer;
begin
  Coffee := $1A243A;
  if not HighContrastActive then DwmSetWindowAttribute(WizardForm.Handle, 35, Coffee, 4);
end;

// Asks a Hafuch that is running to quit, and waits until it has. That way it takes its icon along and puts Sticky Keys back.
procedure LetItLeave;
var
  Leave: THandle;
  Tries: Integer;
begin
  for Tries := 1 to 50 do
  begin
    // It is there for as long as the app is.
    Leave := OpenEvent(2, False, 'Local\Hafuch.Leave');
    if Leave = 0 then exit;
    if Tries = 1 then SetEvent(Leave);
    CloseHandle(Leave);
    Sleep(100);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  LetItLeave;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usUninstall then LetItLeave;
end;

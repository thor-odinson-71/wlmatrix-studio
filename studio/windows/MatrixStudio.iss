; MS09.4 Windows 11 x64 developer offer. No system-wide changes.
; Use the actual compiler-reported version, not ISCC.exe's PE resource.
#if Ver < EncodeVer(6, 7, 1, 0) || Ver >= EncodeVer(6, 7, 2, 0)
  #error Inno Setup 6.7.1 is required to match the included installer license evidence.
#endif
#ifndef Staging
  #error Staging directory is required
#endif
#ifndef Output
  #error Output directory is required
#endif
#define Product "Matrix Screensaver Studio"
#define ProductId "MatrixScreensaverStudio-windows-x64"
#define Version "0.2.0"
#define Receipt "payload-manifest.txt"

[Setup]
AppId={#ProductId}
AppName={#Product}
AppVersion={#Version}
AppPublisher=thor-odinson-71
AppPublisherURL=https://github.com/thor-odinson-71/wlmatrix-studio
AppSupportURL=https://github.com/thor-odinson-71/wlmatrix-studio/issues
DefaultDirName={localappdata}\Programs\{#Product}
DefaultGroupName={#Product}
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
CloseApplications=no
RestartApplications=no
AppMutex=Local\MatrixScreensaverStudio.StudioProcess.v1,Local\MatrixScreensaverStudio.RendererProcess.v1,Local\MatrixScreensaverStudio.Renderer.v1
SetupMutex=Local\MatrixScreensaverStudio.Setup.v1
UninstallDisplayIcon={app}\matrix-studio.ico
UninstallDisplayName={#Product}
OutputDir={#Output}
OutputBaseFilename=MatrixStudio-windows-x64-Setup
SetupIconFile={#Staging}\payload\matrix-studio.ico
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
VersionInfoVersion=0.2.0.0
LicenseFile={#Staging}\payload\credits\LICENSE.studio

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Files]
Source: "{#Staging}\payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Staging}\{#Receipt}"; Flags: dontcopy

[Icons]
Name: "{userprograms}\{#Product}"; Filename: "{app}\MatrixStudio.Desktop.exe"; WorkingDir: "{app}"; IconFilename: "{app}\matrix-studio.ico"

[CustomMessages]
english.Unsafe=Installation or removal stopped. An existing file or registration is unmanaged, changed, or cannot be verified.
german.Unsafe=Installation oder Deinstallation abgebrochen. Eine vorhandene Datei oder Registrierung ist fremd, geaendert oder nicht pruefbar.
spanish.Unsafe=Instalacion o desinstalacion detenida. Un archivo o registro existente es ajeno, ha cambiado o no se puede verificar.
english.Selected=First select another screen saver (or None) in Windows Screen Saver Settings. Your Windows security settings will not be changed.
german.Selected=Bitte zuerst in den Windows-Bildschirmschonereinstellungen einen anderen Bildschirmschoner oder Kein waehlen. Windows-Sicherheitseinstellungen bleiben unveraendert.
spanish.Selected=Seleccione primero otro protector de pantalla (o Ninguno) en la configuracion de Windows. No se modificara la seguridad de Windows.
english.Autostart=The Studio login entry has been changed. Disable or correct it before uninstalling.
german.Autostart=Der Studio-Autostarteintrag wurde geaendert. Bitte vor der Deinstallation deaktivieren oder korrigieren.
spanish.Autostart=La entrada de inicio del Studio ha cambiado. Desactivela o corrijala antes de desinstalar.

[Code]
const
  Header = 'MatrixStudio Windows receipt v1';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#ProductId}_is1';
  MissingAttributes = $FFFFFFFF;
  ReparsePoint = $400;
  Allowed = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._+() @-';
  Hex = '0123456789abcdef';

var
  Incoming, Previous, FinalReceipt: TArrayOfString;
  HasPrevious: Boolean;

function NativeAttributes(FileName: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function NativeMove(ExistingName, NewName: String; Flags: LongWord): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

procedure Require(Condition: Boolean; Detail: String);
begin
  if not Condition then
    RaiseException(CustomMessage('Unsafe') + #13#10 + Detail);
end;

function RootDir: String;
begin
  Result := ExpandConstant('{localappdata}\Programs\{#Product}');
end;

function ReceiptPath: String;
begin
  Result := AddBackslash(RootDir) + '{#Receipt}';
end;

function ShortcutPath: String;
begin
  Result := ExpandConstant('{userprograms}\{#Product}.lnk');
end;

// Do not traverse redirected directories or overwrite junction/symlink targets.
procedure CheckPath(Path: String);
var
  Parent: String;
  Attr: LongWord;
begin
  while Length(Path) > 3 do begin
    Attr := NativeAttributes(Path);
    Require((Attr = MissingAttributes) or ((Attr and ReparsePoint) = 0), Path);
    Parent := ExtractFileDir(Path);
    if (Parent = Path) or (Parent = '') then break;
    Path := Parent;
  end;
end;

function EntryPath(Line: String): String;
var
  I, J: Integer;
  Part, Base: String;
begin
  Require((Length(Line) > 65) and (Line[65] = '|'), 'Receipt line format');
  for I := 1 to 64 do
    Require(Pos(Line[I], Hex) > 0, 'Receipt SHA-256');
  Result := Copy(Line, 66, Length(Line) - 65);
  Base := Lowercase(Result);
  Require((Base <> '{#Receipt}') and (Base <> '{#Receipt}.new') and (Copy(Base, 1, 5) <> 'unins'), Result);
  Part := '';
  for I := 1 to Length(Result) + 1 do begin
    if I > Length(Result) then J := 0
    else if Result[I] = '\' then J := 0
    else J := Pos(Result[I], Allowed);
    if J = 0 then begin
      if I <= Length(Result) then Require(Result[I] = '\', Result);
      Require(Part <> '', Result);
      Require((Part[Length(Part)] <> '.') and (Part[Length(Part)] <> ' '), Result);
      Base := Uppercase(Part);
      J := Pos('.', Base);
      if J > 0 then Base := Copy(Base, 1, J - 1);
      Require((Base <> 'CON') and (Base <> 'PRN') and (Base <> 'AUX') and
              (Base <> 'NUL') and not ((Length(Base) = 4) and
              ((Copy(Base, 1, 3) = 'COM') or (Copy(Base, 1, 3) = 'LPT')) and
              (Pos(Copy(Base, 4, 1), '123456789') > 0)), Result);
      Part := '';
    end else Part := Part + Result[I];
  end;
end;

function FindEntry(const Lines: TArrayOfString; Name: String): Integer;
var I: Integer;
begin
  Result := -1;
  for I := 1 to GetArrayLength(Lines) - 1 do
    if CompareText(Copy(Lines[I], 66, Length(Lines[I])), Name) = 0 then begin
      Result := I;
      exit;
    end;
end;

procedure ReadReceipt(Path: String; var Lines: TArrayOfString);
var I: Integer; Name: String;
begin
  CheckPath(Path);
  Require(LoadStringsFromFile(Path, Lines), Path);
  Require(GetArrayLength(Lines) > 1, Path);
  Require(Lines[0] = Header, Path);
  for I := 1 to GetArrayLength(Lines) - 1 do begin
    Name := EntryPath(Lines[I]);
    Require(FindEntry(Lines, Name) = I, 'Duplicate: ' + Name);
  end;
  Require(FindEntry(Lines, 'MatrixStudio.Desktop.exe') > 0, Path);
  Require(FindEntry(Lines, 'wlmatrix.scr') > 0, Path);
end;

procedure VerifyFiles(const Lines: TArrayOfString; AllRequired: Boolean);
var I: Integer; Path: String;
begin
  for I := 1 to GetArrayLength(Lines) - 1 do begin
    Path := AddBackslash(RootDir) + EntryPath(Lines[I]);
    CheckPath(Path);
    Require(not DirExists(Path), Path);
    if FileExists(Path) then
      Require(CompareText(GetSHA256OfFile(Path), Copy(Lines[I], 1, 64)) = 0, Path)
    else Require(not AllRequired, Path);
  end;
end;

procedure VerifyShortcut(Owned: Boolean);
var Shell, Link: Variant; Path: String;
begin
  Path := ShortcutPath;
  CheckPath(Path);
  Require(not DirExists(Path), Path);
  if not FileExists(Path) then exit;
  Require(Owned, Path);
  Shell := CreateOleObject('WScript.Shell');
  Link := Shell.CreateShortcut(Path);
  Require((CompareText(Link.TargetPath, AddBackslash(RootDir) + 'MatrixStudio.Desktop.exe') = 0)
          and (Link.Arguments = ''), Path);
end;

procedure VerifyInstalled;
var Location: String;
begin
  CheckPath(RootDir);
  Require(CompareText(ExpandConstant('{app}'), RootDir) = 0, 'Fixed installation directory required');
  Require(RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Location), UninstallKey);
  Require(CompareText(RemoveBackslashUnlessRoot(Location), RootDir) = 0, Location);
  ReadReceipt(ReceiptPath, Previous);
  VerifyFiles(Previous, False);
  VerifyShortcut(True);
  CheckPath(AddBackslash(RootDir) + 'unins000.exe');
  CheckPath(AddBackslash(RootDir) + 'unins000.dat');
end;

procedure BackupPrevious;
var Base, Dir, Source, Dest, Name: String; I, N: Integer;
begin
  Base := ExpandConstant('{localappdata}\MatrixStudio\installer-backups');
  CheckPath(Base);
  Dir := AddBackslash(Base) + GetDateTimeString('yyyymmdd-hhnnss', '-', ':');
  N := 0;
  while DirExists(Dir) or FileExists(Dir) do begin
    N := N + 1;
    Dir := AddBackslash(Base) + GetDateTimeString('yyyymmdd-hhnnss', '-', ':') + '-' + IntToStr(N);
  end;
  Require(ForceDirectories(Dir), Dir);
  Require(CopyFile(ReceiptPath, AddBackslash(Dir) + '{#Receipt}', True), 'Receipt backup');
  for I := 1 to GetArrayLength(Previous) - 1 do begin
    Name := EntryPath(Previous[I]);
    Source := AddBackslash(RootDir) + Name;
    Dest := AddBackslash(Dir) + Name;
    if FileExists(Source) then begin
      Require(ForceDirectories(ExtractFileDir(Dest)), Dest);
      Require(CopyFile(Source, Dest, True), Dest);
      Require(CompareText(GetSHA256OfFile(Dest), Copy(Previous[I], 1, 64)) = 0, Dest);
    end;
  end;
  Log('Verified installation backup: ' + Dir);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var I, N: Integer; Name, Path: String;
begin
  Result := '';
  try
    Require(CompareText(ExpandConstant('{app}'), RootDir) = 0, 'Fixed installation directory required');
    CheckPath(RootDir);
    CheckPath(ReceiptPath);
    CheckPath(ReceiptPath + '.new');
    Require(not FileExists(ReceiptPath + '.new') and not DirExists(ReceiptPath + '.new'), ReceiptPath + '.new');
    ExtractTemporaryFile('{#Receipt}');
    ReadReceipt(ExpandConstant('{tmp}\{#Receipt}'), Incoming);
    HasPrevious := FileExists(ReceiptPath);
    if HasPrevious then VerifyInstalled
    else begin
      Require(not DirExists(RootDir) and not FileExists(RootDir), RootDir);
      Require(not RegKeyExists(HKCU, UninstallKey), UninstallKey);
      VerifyShortcut(False);
    end;

    for I := 1 to GetArrayLength(Incoming) - 1 do begin
      Name := EntryPath(Incoming[I]);
      Path := AddBackslash(RootDir) + Name;
      CheckPath(Path);
      Require(not DirExists(Path), Path);
      if FileExists(Path) then Require(HasPrevious and (FindEntry(Previous, Name) > 0), Path);
    end;
    FinalReceipt := Incoming;
    // Keep ownership evidence for old files still present after an upgrade.
    if HasPrevious then begin
      for I := 1 to GetArrayLength(Previous) - 1 do begin
        Name := EntryPath(Previous[I]);
        if FindEntry(Incoming, Name) < 0 then begin
          N := GetArrayLength(FinalReceipt);
          SetArrayLength(FinalReceipt, N + 1);
          FinalReceipt[N] := Previous[I];
        end;
      end;
      BackupPrevious;
    end;
  except
    Result := GetExceptionMessage;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var Temp, Path: String;
begin
  if CurStep = ssPostInstall then begin
    VerifyFiles(Incoming, True);
    VerifyFiles(FinalReceipt, False);
    Path := ReceiptPath;
    Temp := Path + '.new';
    CheckPath(Temp);
    Require(not FileExists(Temp) and not DirExists(Temp), Temp);
    Require(SaveStringsToFile(Temp, FinalReceipt, False), Temp);
    Require(NativeMove(Temp, Path, 9), Path); // replace existing + write-through
  end;
end;

procedure CheckUninstallRegistration(RemoveAutostart: Boolean);
var Code: Integer; Args, Exe: String;
begin
  Exe := AddBackslash(RootDir) + 'MatrixStudio.Desktop.exe';
  if RemoveAutostart then Args := '--installer-remove-autostart'
  else Args := '--installer-check-uninstall';
  Require(Exec(Exe, Args, RootDir, SW_HIDE, ewWaitUntilTerminated, Code), Exe);
  if Code = 20 then RaiseException(CustomMessage('Selected'));
  if Code = 21 then RaiseException(CustomMessage('Autostart'));
  Require(Code = 0, 'Registration check: ' + IntToStr(Code));
end;

function InitializeUninstall: Boolean;
begin
  Result := False;
  try
    VerifyInstalled;
    CheckUninstallRegistration(False);
    Result := True;
  except
    SuppressibleMsgBox(GetExceptionMessage, mbError, MB_OK, IDOK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    try
      VerifyInstalled;
      CheckUninstallRegistration(True);
    except
      SuppressibleMsgBox(GetExceptionMessage, mbError, MB_OK, IDOK);
      Abort;
    end;
  end;
  if CurUninstallStep = usPostUninstall then begin
    // Native Inno uninstall log removes only installed entries, never the
    // configuration, profiles, backups, or arbitrary contents of the root.
    if FileExists(ReceiptPath) then DeleteFile(ReceiptPath);
    RemoveDir(RootDir);
  end;
end;

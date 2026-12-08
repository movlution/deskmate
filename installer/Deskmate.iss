; Deskmate per-user installer (Inno Setup 6)
; Installs to %LOCALAPPDATA%\Programs\Deskmate so the updater can swap Deskmate.exe in place.
; Only the Microsoft Desktop Runtime installer needs elevation. Build with build-installer.cmd.

#ifndef SourceExe
  #define SourceExe AddBackslash(SourcePath) + "..\Deskmate.exe"
#endif
#define AppVersion GetVersionNumbersString(SourceExe)
; Test builds pass their own /DAppGuid so they never replace the real install's Apps entry
#ifndef AppGuid
  #define AppGuid "4AAF7005-4904-4C42-83E7-288DF10790FE"
#endif

[Setup]
#ifdef SignedRelease
SignTool=deskmate
SignedUninstaller=yes
#endif
AppId={{{#AppGuid}}
AppName=Deskmate
AppVersion={#AppVersion}
AppVerName=Deskmate {#AppVersion}
AppPublisher=movlution
AppPublisherURL=https://github.com/movlution/deskmate
AppSupportURL=https://github.com/movlution/deskmate/issues
AppUpdatesURL=https://github.com/movlution/deskmate/releases
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Deskmate
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\release
OutputBaseFilename=Deskmate-Setup
SetupIconFile=..\src\Resources\Deskmate.ico
UninstallDisplayIcon={app}\Deskmate.exe
UninstallDisplayName=Deskmate
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; Deskmate closes itself in PrepareToInstall; Restart Manager handles agent relays and MCP copies
CloseApplications=yes
RestartApplications=no

[Languages]
; Inno Setup ships no Indonesian file: English base, with every screen this wizard shows overridden below
Name: "id"; MessagesFile: "compiler:Default.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[LangOptions]
; The language picker reads names from here, not from [Messages]
id.LanguageName=Bahasa Indonesia
id.LanguageID=$0421
en.LanguageName=English

[Messages]
id.SetupAppTitle=Pemasangan
id.SetupWindowTitle=Pemasangan - %1
id.UninstallAppTitle=Copot
id.UninstallAppFullTitle=Copot %1
id.ConfirmTitle=Konfirmasi
id.ErrorTitle=Galat
id.ExitSetupTitle=Keluar dari Pemasangan
id.ExitSetupMessage=Pemasangan belum selesai. Kalau keluar sekarang, program tidak akan terpasang.%n%nAnda bisa menjalankan pemasangan lagi kapan saja.%n%nKeluar dari pemasangan?
id.ButtonBack=< &Kembali
id.ButtonNext=&Lanjut >
id.ButtonInstall=&Pasang
id.ButtonOK=OK
id.ButtonCancel=Batal
id.ButtonYes=&Ya
id.ButtonNo=&Tidak
id.ButtonFinish=&Selesai
id.ButtonWizardBrowse=&Telusuri...
id.SelectLanguageTitle=Pilih Bahasa Pemasangan
id.SelectLanguageLabel=Pilih bahasa yang dipakai selama pemasangan.
id.WizardSelectTasks=Pilih Tugas Tambahan
id.SelectTasksDesc=Tugas tambahan apa yang ingin dijalankan?
id.SelectTasksLabel2=Pilih tugas tambahan saat memasang [name], lalu klik Lanjut.
id.AdditionalIcons=Pintasan tambahan:
id.WizardPreparing=Bersiap Memasang
id.PreparingDesc=Pemasangan sedang bersiap memasang [name] di komputer Anda.
id.CannotContinue=Pemasangan tidak bisa dilanjutkan. Klik Batal untuk keluar.
id.ApplicationsFound=Aplikasi berikut memakai file yang perlu diperbarui. Sebaiknya biarkan pemasangan menutupnya otomatis.
id.ApplicationsFound2=Aplikasi berikut memakai file yang perlu diperbarui. Sebaiknya biarkan pemasangan menutupnya otomatis. Setelah selesai, pemasangan akan mencoba membukanya lagi.
id.CloseApplications=&Tutup aplikasi secara otomatis
id.DontCloseApplications=&Jangan tutup aplikasi
id.WizardInstalling=Memasang
id.InstallingLabel=Tunggu sebentar, [name] sedang dipasang di komputer Anda.
id.FinishedHeadingLabel=Pemasangan [name] Selesai
id.FinishedLabelNoIcons=[name] sudah terpasang di komputer Anda.
id.FinishedLabel=[name] sudah terpasang di komputer Anda. Buka lewat pintasan yang telah dibuat.
id.ClickFinish=Klik Selesai untuk keluar.
id.SetupAborted=Pemasangan tidak selesai.%n%nPerbaiki masalahnya lalu jalankan pemasangan lagi.
id.StatusClosingApplications=Menutup aplikasi...
id.StatusExtractFiles=Menyalin file...
id.StatusCreateIcons=Membuat pintasan...
id.StatusRunProgram=Menyelesaikan pemasangan...
id.StatusRollback=Membatalkan perubahan...
id.ConfirmUninstall=Yakin ingin mencopot %1 sepenuhnya?
id.UninstallStatusLabel=Tunggu sebentar, %1 sedang dicopot dari komputer Anda.
id.UninstalledAll=%1 berhasil dicopot dari komputer Anda.
id.UninstalledMost=%1 selesai dicopot.%n%nAda bagian yang tidak bisa dihapus; hapus secara manual.
id.WizardUninstalling=Status Pencopotan
id.StatusUninstalling=Mencopot %1...

[CustomMessages]
id.DesktopIcon=Buat ikon di desktop
en.DesktopIcon=Create a desktop icon
id.Launch=Jalankan Deskmate
en.Launch=Launch Deskmate
id.Adopting=Menghubungkan autostart dan agent ke salinan ini...
en.Adopting=Pointing autostart and agents at this copy...
id.StillRunning=Deskmate belum bisa ditutup. Tutup dari menu island (Keluar), lalu coba lagi.
en.StillRunning=Deskmate could not be closed. Quit it from the island menu, then try again.
id.UninstallRunning=Deskmate belum tertutup, jadi hook agent dan autostart mungkin masih tertinggal. Tutup Deskmate lalu jalankan uninstall lagi kalau perlu.
en.UninstallRunning=Deskmate did not close, so agent hooks and autostart may remain. Quit Deskmate and run the uninstaller again if needed.
id.PurgeData=Hapus juga data Deskmate (pengaturan, catatan, Ingatan, pet) di:%n%1%n%nData yang dihapus tidak bisa dikembalikan.
en.PurgeData=Also delete Deskmate's data (settings, notes, Ingatan, pets) in:%n%1%n%nDeleted data cannot be recovered.
id.RuntimePrompt=Deskmate perlu .NET 10 Desktop Runtime (x64) dari Microsoft. Unduhannya gratis dan berukuran sekitar 60 MB.%n%nUnduh dan pasang sekarang?
en.RuntimePrompt=Deskmate needs the .NET 10 Desktop Runtime (x64) from Microsoft. The download is free and about 60 MB.%n%nDownload and install it now?
id.RuntimeManual=Unduh .NET 10 Desktop Runtime (x64) dari %1. Setelah memasangnya, jalankan lagi pemasangan Deskmate.
en.RuntimeManual=Download the .NET 10 Desktop Runtime (x64) from %1. After installing it, run Deskmate Setup again.
id.RuntimeDownloadTitle=Mengunduh .NET 10 Desktop Runtime
en.RuntimeDownloadTitle=Downloading the .NET 10 Desktop Runtime
id.RuntimeDownloadDesc=Setelah unduhan selesai, Windows akan meminta izin memasang runtime.
en.RuntimeDownloadDesc=After the download, Windows will ask for permission to install the runtime.
id.RuntimeDownloadFailed=Unduhan .NET 10 Desktop Runtime gagal. Periksa koneksi internet kamu dan coba lagi, atau unduh dari %1.
en.RuntimeDownloadFailed=The .NET 10 Desktop Runtime download failed. Check your internet connection and try again, or download it from %1.
id.RuntimeInstallFailed=.NET 10 Desktop Runtime (x64) belum terpasang. Coba lagi dan izinkan pemasangan saat Windows meminta konfirmasi, atau unduh dari %1.
en.RuntimeInstallFailed=The .NET 10 Desktop Runtime (x64) is missing. Try again and allow the installation when Windows prompts, or download it from %1.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked

[InstallDelete]
; Updates overwrite in place: no backups of replaced builds are kept
Type: files; Name: "{app}\Deskmate.new.exe"
Type: files; Name: "{app}\Deskmate.old.exe"
Type: files; Name: "{app}\Deskmate.previous-*.exe"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "Deskmate.exe"; Flags: ignoreversion

[Icons]
; Same name the island keeps itself, so it does not make a second one
Name: "{userprograms}\Deskmate"; Filename: "{app}\Deskmate.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Deskmate"; Filename: "{app}\Deskmate.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Deskmate.exe"; Parameters: "--adopt"; StatusMsg: "{cm:Adopting}"; Flags: runhidden waituntilterminated
Filename: "{app}\Deskmate.exe"; Description: "{cm:Launch}"; Flags: nowait postinstall skipifsilent

[Registry]
; The app's first-run setup starts in the language picked here
Root: HKCU; Subkey: "Software\Deskmate"; ValueType: string; ValueName: "SetupLang"; ValueData: "{language}"; Flags: uninsdeletekey

[UninstallDelete]
; Updater leftovers and backups of replaced builds beside the exe
Type: files; Name: "{app}\Deskmate.new.exe"
Type: files; Name: "{app}\Deskmate.old.exe"
Type: files; Name: "{app}\Deskmate.previous-*.exe"
Type: dirifempty; Name: "{app}"

[Code]
const
  StillRunning = 2;
  RuntimeDownloadUrl = 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe';
  RuntimePageUrl = 'https://dotnet.microsoft.com/download/dotnet/10.0';
  RuntimeInstaller = 'windowsdesktop-runtime-win-x64.exe';
  DesktopRuntimePath = 'shared\Microsoft.WindowsDesktop.App\';
  DotnetRegistryKey = 'SOFTWARE\dotnet\Setup\InstalledVersions\x64';

var
  RuntimeDownloadApproved: Boolean;
  RuntimeDownloadPage: TDownloadWizardPage;

function HasDesktopRuntimeAt(const DotnetPath: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(DotnetPath) + DesktopRuntimePath + '10.*', Entry) then
  try
    repeat
      Result := (Entry.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0;
    until Result or not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function HasDesktopRuntime: Boolean;
var
  InstallLocation: String;
begin
  Result := HasDesktopRuntimeAt(ExpandConstant('{commonpf64}\dotnet'));
  if Result then
    Exit;
  if RegQueryStringValue(HKLM64, DotnetRegistryKey, 'InstallLocation', InstallLocation) then
    if InstallLocation <> '' then
      Result := HasDesktopRuntimeAt(InstallLocation);
end;

function InitializeSetup: Boolean;
var
  Code: Integer;
begin
  Result := True;
  if WizardSilent or HasDesktopRuntime then
    Exit;
  RuntimeDownloadApproved := MsgBox(ExpandConstant('{cm:RuntimePrompt}'), mbConfirmation, MB_YESNO) = IDYES;
  Result := RuntimeDownloadApproved;
  if not Result then
  begin
    MsgBox(FmtMessage(CustomMessage('RuntimeManual'), [RuntimePageUrl]), mbInformation, MB_OK);
    if not ShellExec('', RuntimePageUrl, '', '', SW_SHOWNORMAL, ewNoWait, Code) then
      Log('Could not open the .NET download page: ' + SysErrorMessage(Code));
  end;
end;

procedure InitializeWizard;
begin
  if RuntimeDownloadApproved then
  begin
    RuntimeDownloadPage := CreateDownloadPage(CustomMessage('RuntimeDownloadTitle'), CustomMessage('RuntimeDownloadDesc'), nil);
    RuntimeDownloadPage.ShowBaseNameInsteadOfUrl := True;
  end;
end;

function InstallDesktopRuntime: String;
var
  Params: String;
  Code: Integer;
begin
  Result := '';
  try
    if WizardSilent then
      DownloadTemporaryFile(RuntimeDownloadUrl, RuntimeInstaller, '', nil)
    else
    begin
      RuntimeDownloadPage.Clear;
      RuntimeDownloadPage.Add(RuntimeDownloadUrl, RuntimeInstaller, '');
      RuntimeDownloadPage.Show;
      try
        RuntimeDownloadPage.Download;
      finally
        RuntimeDownloadPage.Hide;
      end;
    end;
  except
    Log(GetExceptionMessage);
    Result := FmtMessage(CustomMessage('RuntimeDownloadFailed'), [RuntimePageUrl]);
    Exit;
  end;

  if WizardSilent then
    Params := '/install /quiet /norestart'
  else
    Params := '/install /passive /norestart';

  if ShellExec('', ExpandConstant('{tmp}\' + RuntimeInstaller), Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then
    Log('.NET Desktop Runtime installer exit code: ' + IntToStr(Code))
  else
    Log('Could not start the .NET Desktop Runtime installer: ' + SysErrorMessage(Code));

  if not HasDesktopRuntime then
    Result := FmtMessage(CustomMessage('RuntimeInstallFailed'), [RuntimePageUrl]);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ErrorText: String;
begin
  Result := True;
  { The ready page is disabled. The desktop shortcut task keeps this page available. }
  if (CurPageID <> wpSelectTasks) or not RuntimeDownloadApproved or HasDesktopRuntime then
    Exit;

  ErrorText := InstallDesktopRuntime;
  Result := ErrorText = '';
  if not Result and not RuntimeDownloadPage.AbortedByUser then
    MsgBox(ErrorText, mbError, MB_OK);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if not HasDesktopRuntime then
  begin
    if WizardSilent then
      Result := InstallDesktopRuntime
    else
      Result := FmtMessage(CustomMessage('RuntimeManual'), [RuntimePageUrl]);
    if Result <> '' then
      Exit;
  end;

  { The new copy closes whatever version is running, through the island's own Quit path }
  ExtractTemporaryFile('Deskmate.exe');
  if Exec(ExpandConstant('{tmp}\Deskmate.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = StillRunning) then
    Result := CustomMessage('StillRunning');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    if Exec(ExpandConstant('{app}\Deskmate.exe'), '--uninstall', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = StillRunning) then
      if not UninstallSilent then
        MsgBox(CustomMessage('UninstallRunning'), mbError, MB_OK);
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\Deskmate');
    if (not UninstallSilent) and DirExists(DataDir) then
      if MsgBox(FmtMessage(CustomMessage('PurgeData'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;

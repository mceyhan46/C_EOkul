; E-Okul Foto Studio kurulumu (Inno Setup 6). Derleme: iscc /DAppVersion=1.0.0 installer\EOkulFotoStudio.iss
; Kaynak: publish\uygulama (dotnet publish çıktısı). .NET 10 Masaüstü Çalışma Zamanı (x64) kurulu olmalıdır.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "E-Okul Foto Studio"
#define AppExe "EOkulFotoStudio.exe"

[Setup]
AppId={{7C1E2B4A-5D3F-4B7E-9A61-2F0C8E4D91B3}
AppName={#AppName}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Yönetici yetkisi gerekmez: varsayılan olarak kullanıcının kendi programlar klasörüne kurulur.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\kurulum
OutputBaseFilename=EOkulFotoStudio-Kurulum-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
CloseApplications=yes

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\uygulama\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{#AppName} kaldır"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// .NET 10 Masaüstü Çalışma Zamanı (x64): resmî kurulum kayda "10.x.y" adlı değer yazar; dotnet-install gibi
// kayıt yazmayan yollarla gelenler için paylaşılan çalışma zamanı klasörüne de bakılır.
function DesktopRuntimeInstalled: Boolean;
var
  Names: TArrayOfString;
  I: Integer;
  Found: TFindRec;
begin
  Result := False;
  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Copy(Names[I], 1, 3) = '10.' then
      begin
        Result := True;
        Exit;
      end;

  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), Found) then
  begin
    Result := True;
    FindClose(Found);
  end;
end;

function InitializeSetup: Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  // Sessiz kurulumda soru sorulmaz; çalışma zamanı sonradan da kurulabilir.
  if not WizardSilent and not DesktopRuntimeInstalled then
  begin
    if MsgBox('Program için .NET 10 Masaüstü Çalışma Zamanı (x64) gerekir ve bu bilgisayarda bulunamadı.' + #13#10#13#10 +
              'Önce indirme sayfasını açmak ister misiniz? (Hayır: yine de kur, çalışma zamanını sonra yüklersiniz.)',
              mbConfirmation, MB_YESNO) = IDYES then
    begin
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/10.0', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
      Result := False;
    end;
  end;
end;

; Instalador da Agenda da Estética (servidor completo para o computador da estética).
; Gerado por installer\build.ps1, que publica a API, o ícone da bandeja e os apps e chama o ISCC com:
;   /DAppVersion=1.0.0 /DStage=<pasta com api, bandeja, app, celular e agenda.ico>
;
; O que faz: instala (ou usa) o SQL Server Express, cria o banco, a empresa, a filial e o dono, registra a API como
; serviço do Windows (liga sozinha e religa se cair), backup diário, firewall, monitor no navegador e ícone na bandeja.
; Rodar de novo atualiza sem perder dados.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef Stage
  #define Stage "out\stage"
#endif

[Setup]
AppId={{B6A1E7D2-4C3F-4E8A-9D2B-7A51C3E9F014}
AppName=Agenda da Estética
AppVersion={#AppVersion}
AppVerName=Agenda da Estética {#AppVersion}
AppPublisher=Agenda da Estética
DefaultDirName={autopf}\Agenda da Estetica
DefaultGroupName=Agenda da Estética
DisableProgramGroupPage=yes
#ifdef Previa
; Prévia (só para os prints do manual): as mesmas telas, sem administrador e sem instalar nada.
PrivilegesRequired=lowest
Uninstallable=no
DirExistsWarning=no
UsePreviousAppDir=no
#else
PrivilegesRequired=admin
#endif
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=out
#ifdef Previa
OutputBaseFilename=AgendaEstetica-Previa
#else
OutputBaseFilename=AgendaEstetica-Setup-{#AppVersion}
#endif
SetupIconFile={#Stage}\agenda.ico
UninstallDisplayIcon={app}\agenda.ico
UninstallDisplayName=Agenda da Estética (servidor)
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=120
CloseApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Instalador da Agenda da Estética

[Languages]
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Types]
Name: "completa"; Description: "Completa (recomendada)"
Name: "servidor"; Description: "Só o servidor"
Name: "personalizada"; Description: "Personalizada"; Flags: iscustom

[Components]
Name: "api"; Description: "Servidor: API, banco de dados, app web e backup diário"; Types: completa servidor personalizada; Flags: fixed
Name: "bandeja"; Description: "Ícone de monitoramento perto do relógio"; Types: completa servidor personalizada
Name: "app"; Description: "App da agenda para este computador"; Types: completa
Name: "celular"; Description: "App do celular (arquivo APK para instalar no Android)"; Types: completa

[Tasks]
Name: "firewall"; Description: "Liberar a porta no firewall do Windows (celulares e câmeras na rede)"
Name: "inicio"; Description: "Abrir o ícone de monitoramento ao entrar no Windows"; Components: bandeja
Name: "atalhos"; Description: "Criar atalhos na área de trabalho"

#ifdef Previa
[Files]
Source: "Como usar.txt"; DestDir: "{tmp}"; Flags: ignoreversion
#else
[Files]
Source: "{#Stage}\api\*"; DestDir: "{app}\api"; Components: api; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#Stage}\bandeja\*"; DestDir: "{app}\bandeja"; Components: bandeja; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#Stage}\app\*"; DestDir: "{app}\app"; Components: app; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#Stage}\celular\*"; DestDir: "{app}\celular"; Components: celular; Flags: ignoreversion
Source: "{#Stage}\agenda.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "scripts\*.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "Como usar.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme

#endif

[UninstallDelete]
Type: files; Name: "{app}\api\appsettings.Production.json"

[Dirs]
Name: "{commonappdata}\AgendaEstetica"

#ifndef Previa
[Icons]
Name: "{group}\Painel do servidor"; Filename: "{app}\bandeja\AgendaMonitor.exe"; Parameters: "--painel"; Components: bandeja
Name: "{group}\Monitor do servidor (navegador)"; Filename: "http://localhost:{code:Port}/monitor"; IconFilename: "{app}\agenda.ico"
Name: "{group}\Agenda da Estética (navegador)"; Filename: "http://localhost:{code:Port}/"; IconFilename: "{app}\agenda.ico"
Name: "{group}\Agenda da Estética"; Filename: "{app}\app\agenda_estetica.exe"; WorkingDir: "{app}\app"; Components: app
Name: "{group}\Ícone de monitoramento"; Filename: "{app}\bandeja\AgendaMonitor.exe"; Components: bandeja
Name: "{group}\Pasta dos backups"; Filename: "{code:BackupFolder}"
Name: "{group}\App do celular (APK)"; Filename: "{app}\celular"; Components: celular
Name: "{group}\Como usar"; Filename: "{app}\Como usar.txt"
Name: "{group}\Desinstalar"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Agenda da Estética"; Filename: "{app}\app\agenda_estetica.exe"; WorkingDir: "{app}\app"; Components: app; Tasks: atalhos
Name: "{autodesktop}\Agenda da Estética (navegador)"; Filename: "http://localhost:{code:Port}/"; IconFilename: "{app}\agenda.ico"; Tasks: atalhos
Name: "{autodesktop}\Painel do servidor"; Filename: "{app}\bandeja\AgendaMonitor.exe"; Parameters: "--painel"; Components: bandeja; Tasks: atalhos
Name: "{commonstartup}\Agenda da Estética - monitor"; Filename: "{app}\bandeja\AgendaMonitor.exe"; Components: bandeja; Tasks: inicio

[Registry]
Root: HKLM; Subkey: "SOFTWARE\AgendaEstetica"; Flags: uninsdeletekey
Root: HKLM; Subkey: "SOFTWARE\AgendaEstetica"; ValueType: string; ValueName: "Porta"; ValueData: "{code:Port}"
Root: HKLM; Subkey: "SOFTWARE\AgendaEstetica"; ValueType: string; ValueName: "Servidor"; ValueData: "{code:DbServer}"
Root: HKLM; Subkey: "SOFTWARE\AgendaEstetica"; ValueType: string; ValueName: "Banco"; ValueData: "{code:DbName}"
Root: HKLM; Subkey: "SOFTWARE\AgendaEstetica"; ValueType: string; ValueName: "PastaBackup"; ValueData: "{code:BackupFolder}"
Root: HKLM; Subkey: "SOFTWARE\AgendaEstetica"; ValueType: string; ValueName: "Versao"; ValueData: "{#AppVersion}"

#endif

[Run]
Filename: "{app}\bandeja\AgendaMonitor.exe"; Parameters: "--painel"; Description: "Abrir o painel do servidor (ligada/desligada)"; Components: bandeja; Flags: nowait postinstall runasoriginaluser skipifsilent
Filename: "http://localhost:{code:Port}/monitor"; Description: "Abrir o monitor completo no navegador"; Flags: shellexec nowait postinstall runasoriginaluser skipifsilent unchecked
Filename: "{app}\app\agenda_estetica.exe"; Description: "Abrir o app da agenda"; Components: app; Flags: nowait postinstall runasoriginaluser skipifsilent unchecked


[Code]
const
  ServiceName = 'AgendaEstetica';
  RegKey = 'SOFTWARE\AgendaEstetica';

var
  DbPage: TInputOptionWizardPage;
  DbDetailPage: TInputQueryWizardPage;
  CompanyPage: TInputQueryWizardPage;
  OwnerPage: TInputQueryWizardPage;
  NetworkPage: TInputQueryWizardPage;
  BackupPage: TInputQueryWizardPage;
  Progress: TOutputProgressWizardPage;
  LiveLog: TNewMemo;
  Upgrade: Boolean;
  InstallError: String;
  DeleteDatabase: Boolean;

{ ---------- utilidades ---------- }

function JsonEsc(S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '\', '\\', True);
  StringChangeEx(Result, '"', '\"', True);
  StringChangeEx(Result, #13, '', True);
  StringChangeEx(Result, #10, '\n', True);
  StringChangeEx(Result, #9, ' ', True);
end;

function Prop(Name, Value: String): String;
begin
  Result := '"' + Name + '": "' + JsonEsc(Value) + '"';
end;

function SqlExpressInstalled: Boolean;
var
  V: String;
begin
  Result := RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL', 'SQLEXPRESS', V);
end;

function DefaultData: String;
begin
  Result := ExpandConstant('{commonappdata}\AgendaEstetica');
end;

function Port(Param: String): String;
begin
  if NetworkPage <> nil then Result := Trim(NetworkPage.Values[0]) else Result := '5000';
  if Result = '' then Result := '5000';
end;

function DbServer(Param: String): String;
begin
  if (DbPage <> nil) and DbPage.Values[1] then Result := Trim(DbDetailPage.Values[0]) else Result := '.\SQLEXPRESS';
end;

function DbName(Param: String): String;
begin
  Result := Trim(DbDetailPage.Values[1]);
  if Result = '' then Result := 'AgendaEstetica';
end;

function BackupFolder(Param: String): String;
begin
  Result := Trim(BackupPage.Values[0]);
  if Result = '' then Result := DefaultData + '\backups';
end;

{ Roda um script do PowerShell sem travar a tela: o script grava OK ou o erro num arquivo e a página de progresso
  continua respondendo enquanto espera. Devolve vazio (deu certo) ou a mensagem de erro. }
function GetTickCount: Cardinal; external 'GetTickCount@kernel32.dll stdcall';

{ Últimas linhas de um log (lido mesmo com o script escrevendo nele), cortadas para caber na tela. }
function TailOf(FileName: String; Count, Width: Integer): String;
var
  Lines: TArrayOfString;
  I, First: Integer;
  L: String;
begin
  Result := '';
  if not FileExists(FileName) then Exit;
  if not LoadStringsFromLockedFile(FileName, Lines) then Exit;
  First := GetArrayLength(Lines) - Count;
  if First < 0 then First := 0;
  for I := First to GetArrayLength(Lines) - 1 do
  begin
    L := Trim(Lines[I]);
    if L = '' then Continue;
    if Length(L) > Width then L := Copy(L, 1, Width) + '…';
    Result := Result + L + #13#10;
  end;
end;

{ Mostra na tela os logs que o script está escrevendo (LogFiles separados por "|"). }
procedure ShowLiveLog(LogFiles: String);
var
  Text, Rest, F, T: String;
  P: Integer;
begin
  Text := '';
  Rest := LogFiles;
  while Rest <> '' do
  begin
    P := Pos('|', Rest);
    if P > 0 then begin F := Copy(Rest, 1, P - 1); Rest := Copy(Rest, P + 1, Length(Rest)); end
    else begin F := Rest; Rest := ''; end;
    if Text = '' then T := TailOf(F, 14, 150) else T := TailOf(F, 6, 150);
    if T <> '' then
    begin
      if Text <> '' then Text := Text + '--- andamento detalhado (' + ExtractFileName(F) + ') ---' + #13#10;
      Text := Text + T;
    end;
  end;
  if Text = '' then Text := 'Aguardando o primeiro registro do log...';
  if LiveLog.Text <> Text then
  begin
    LiveLog.Text := Text;
    LiveLog.SelStart := Length(Text);
  end;
end;

function RunScript(Script, Params, Title, Msg, LogFiles: String; Minutes: Integer): String;
var
  ResultFile: String;
  Lines: TArrayOfString;
  Code, Waited: Integer;
  Started: Cardinal;
  Secs: Integer;
begin
  ResultFile := ExpandConstant('{tmp}\resultado-' + IntToStr(Random(1000000)) + '.txt');
  DeleteFile(ResultFile);
  Progress.SetText(Title, Msg);
  LiveLog.Text := '';
  Progress.Show;
  Started := GetTickCount;
  try
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -ExecutionPolicy Bypass -File "' + Script + '" ' + Params + ' -Resultado "' + ResultFile + '"',
      '', SW_HIDE, ewNoWait, Code) then
    begin
      Result := 'Não consegui rodar o PowerShell: ' + SysErrorMessage(Code);
      Exit;
    end;
    Waited := 0;
    while not FileExists(ResultFile) do
    begin
      Sleep(250);
      Waited := Waited + 250;
      Progress.SetProgress((Waited div 250) mod 100, 100);
      if Waited mod 1000 = 0 then
      begin
        Secs := (GetTickCount - Started) div 1000;
        Progress.SetText(Title, Msg + '   Tempo: ' + IntToStr(Secs div 60) + ' min ' + Format('%.2d', [Secs mod 60]) + ' s');
        ShowLiveLog(LogFiles);
      end;
      if Waited > Minutes * 60000 then
      begin
        Result := 'Demorou mais que ' + IntToStr(Minutes) + ' minutos.';
        Exit;
      end;
    end;
    ShowLiveLog(LogFiles);
    Log('Log do passo "' + Title + '":' + #13#10 + TailOf(Copy(LogFiles + '|', 1, Pos('|', LogFiles + '|') - 1), 40, 400));
    Sleep(500);
    if LoadStringsFromFile(ResultFile, Lines) and (GetArrayLength(Lines) > 0) then
    begin
      if Trim(Lines[0]) = 'OK' then Result := ''
      else Result := Copy(Trim(Lines[0]), 7, 100000);
      if Result = '' then Result := '';
    end
    else
      Result := 'O script não deixou resultado. Veja o log em ' + DefaultData;
  finally
    Progress.Hide;
  end;
end;

{ ---------- assistente ---------- }

procedure InitializeWizard;
var
  V: String;
begin
  Upgrade := RegValueExists(HKLM64, RegKey, 'Porta');

  DbPage := CreateInputOptionPage(wpSelectTasks, 'Banco de dados',
    'Onde ficam os agendamentos, clientes e o estacionamento?',
    'O jeito mais simples é o SQL Server Express (gratuito, da Microsoft) neste computador. O instalador cuida de tudo.',
    True, False);
  if SqlExpressInstalled then
    DbPage.Add('Usar o SQL Server Express que já está instalado neste computador (recomendado)')
  else
    DbPage.Add('Instalar o SQL Server Express neste computador (recomendado; baixa ~270 MB da Microsoft)');
  DbPage.Add('Usar outro SQL Server (já instalado aqui ou em outro computador da rede)');
  { Parâmetros para instalar sem telas: setup.exe /VERYSILENT /EMPRESA="..." /LOGIN=... /SENHA=... (ver Como usar.txt). }
  if ExpandConstant('{param:SERVIDOR|}') <> '' then DbPage.Values[1] := True else DbPage.Values[0] := True;

  DbDetailPage := CreateInputQueryPage(DbPage.ID, 'Banco de dados',
    'Qual SQL Server usar?',
    'Servidor no formato COMPUTADOR\INSTANCIA (ex.: .\SQLEXPRESS ou SERVIDOR,1433). Deixe usuário e senha vazios para ' +
    'usar o login do Windows (quem instala precisa ser administrador do SQL Server).');
  DbDetailPage.Add('Servidor:', False);
  DbDetailPage.Add('Nome do banco:', False);
  DbDetailPage.Add('Usuário SQL (opcional):', False);
  DbDetailPage.Add('Senha SQL (opcional):', True);
  DbDetailPage.Values[0] := ExpandConstant('{param:SERVIDOR|.\SQLEXPRESS}');
  DbDetailPage.Values[1] := ExpandConstant('{param:BANCO|AgendaEstetica}');
  DbDetailPage.Values[2] := ExpandConstant('{param:USUARIOSQL|}');
  DbDetailPage.Values[3] := ExpandConstant('{param:SENHASQL|}');

  CompanyPage := CreateInputQueryPage(DbDetailPage.ID, 'Sua estética',
    'Nome da empresa e da unidade',
    'Aparecem no app e nas mensagens do WhatsApp. Outras filiais dá para criar depois, no app.');
  CompanyPage.Add('Nome da estética:', False);
  CompanyPage.Add('Nome da filial (unidade):', False);

  OwnerPage := CreateInputQueryPage(CompanyPage.ID, 'Login do dono',
    'Quem administra a agenda',
    'O dono entra no app com este login e senha e cadastra a equipe depois (Ajustes > Equipe).');
  OwnerPage.Add('Seu nome:', False);
  OwnerPage.Add('Login (sem espaços):', False);
  OwnerPage.Add('Senha:', True);
  OwnerPage.Add('Repita a senha:', True);
  CompanyPage.Values[0] := ExpandConstant('{param:EMPRESA|}');
  CompanyPage.Values[1] := ExpandConstant('{param:FILIAL|Matriz}');
  OwnerPage.Values[0] := ExpandConstant('{param:NOME|}');
  OwnerPage.Values[1] := ExpandConstant('{param:LOGIN|dono}');
  OwnerPage.Values[2] := ExpandConstant('{param:SENHA|}');
  OwnerPage.Values[3] := ExpandConstant('{param:SENHA|}');

  NetworkPage := CreateInputQueryPage(OwnerPage.ID, 'Rede',
    'Em que porta a agenda vai responder?',
    'Os celulares, o app do computador e as câmeras usam o endereço deste computador com esta porta ' +
    '(ex.: http://192.168.0.10:5000). Mude só se outro programa já usa a porta.');
  NetworkPage.Add('Porta:', False);
  NetworkPage.Values[0] := ExpandConstant('{param:PORTA|5000}');

  BackupPage := CreateInputQueryPage(NetworkPage.ID, 'Backup',
    'Backup automático do banco todo dia',
    'O backup é conferido e os mais antigos que o prazo são apagados. Recomendado: uma segunda cópia fora deste disco ' +
    '(HD externo, pendrive ou pasta do OneDrive/Google Drive), para não perder tudo se o computador estragar.');
  BackupPage.Add('Pasta dos backups:', False);
  BackupPage.Add('Segunda cópia (opcional):', False);
  BackupPage.Add('Hora do backup (HH:MM):', False);
  BackupPage.Add('Guardar por quantos dias:', False);
  BackupPage.Values[0] := ExpandConstant('{param:BACKUP|}');
  if BackupPage.Values[0] = '' then BackupPage.Values[0] := DefaultData + '\backups';
  BackupPage.Values[1] := ExpandConstant('{param:COPIA|}');
  BackupPage.Values[2] := ExpandConstant('{param:HORA|02:30}');
  BackupPage.Values[3] := ExpandConstant('{param:DIAS|14}');

  if Upgrade then
  begin
    if RegQueryStringValue(HKLM64, RegKey, 'Porta', V) then NetworkPage.Values[0] := V;
    if RegQueryStringValue(HKLM64, RegKey, 'Servidor', V) then DbDetailPage.Values[0] := V;
    if RegQueryStringValue(HKLM64, RegKey, 'Banco', V) then DbDetailPage.Values[1] := V;
    if RegQueryStringValue(HKLM64, RegKey, 'PastaBackup', V) then BackupPage.Values[0] := V;
  end;

  Progress := CreateOutputProgressPage('Instalando', '');
  LiveLog := TNewMemo.Create(Progress);
  LiveLog.Parent := Progress.Surface;
  LiveLog.Left := 0;
  LiveLog.Top := Progress.ProgressBar.Top + Progress.ProgressBar.Height + ScaleY(12);
  LiveLog.Width := Progress.SurfaceWidth;
  LiveLog.Height := Progress.SurfaceHeight - LiveLog.Top;
  LiveLog.ReadOnly := True;
  LiveLog.ScrollBars := ssVertical;
  LiveLog.WordWrap := False;
  LiveLog.Font.Name := 'Consolas';
  LiveLog.Font.Size := 8;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  { Atualização: banco, empresa e rede já estão configurados. }
  if Upgrade and ((PageID = DbPage.ID) or (PageID = DbDetailPage.ID) or (PageID = CompanyPage.ID) or (PageID = OwnerPage.ID) or
    (PageID = NetworkPage.ID) or (PageID = BackupPage.ID)) then Result := True
  else if PageID = DbDetailPage.ID then Result := not DbPage.Values[1];
end;

function ValidLogin(S: String): Boolean;
var
  I: Integer;
  C: Char;
begin
  Result := Length(S) >= 3;
  for I := 1 to Length(S) do
  begin
    C := S[I];
    if not (((C >= 'a') and (C <= 'z')) or ((C >= '0') and (C <= '9')) or (C = '.') or (C = '_') or (C = '-')) then Result := False;
  end;
end;

function PortInUse(P: String): Boolean;
var
  Code: Integer;
begin
#ifdef Previa
  Result := False;
  Exit;
#endif
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -Command "if (Get-NetTCPConnection -LocalPort ' + P + ' -State Listen -ErrorAction SilentlyContinue) { exit 1 } else { exit 0 }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 1);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Login, Pwd: String;
  P, Days: Integer;
begin
  Result := True;
#ifdef Previa
  if CurPageID = wpSelectDir then WizardForm.DirEdit.Text := ExpandConstant('{localappdata}\Temp\AgendaEstetica-Previa');
#endif
  if CurPageID = DbDetailPage.ID then
  begin
    if Trim(DbDetailPage.Values[0]) = '' then begin MsgBox('Informe o servidor do SQL Server.', mbError, MB_OK); Result := False; end
    else if Trim(DbDetailPage.Values[1]) = '' then begin MsgBox('Informe o nome do banco.', mbError, MB_OK); Result := False; end;
  end
  else if CurPageID = CompanyPage.ID then
  begin
    if Trim(CompanyPage.Values[0]) = '' then begin MsgBox('Informe o nome da estética.', mbError, MB_OK); Result := False; end
    else if Trim(CompanyPage.Values[1]) = '' then begin MsgBox('Informe o nome da filial.', mbError, MB_OK); Result := False; end;
  end
  else if CurPageID = OwnerPage.ID then
  begin
    Login := Lowercase(Trim(OwnerPage.Values[1]));
    Pwd := OwnerPage.Values[2];
    if not ValidLogin(Login) then begin MsgBox('O login precisa ter 3 ou mais letras minúsculas, números, ponto, hífen ou sublinhado, sem espaços.', mbError, MB_OK); Result := False; end
    else if Pwd = '' then begin MsgBox('Digite a senha.', mbError, MB_OK); Result := False; end
    else if Pwd = 'Admin@123' then begin MsgBox('Essa é a senha de exemplo do sistema. Escolha outra.', mbError, MB_OK); Result := False; end
    else if Pwd <> OwnerPage.Values[3] then begin MsgBox('As duas senhas não são iguais.', mbError, MB_OK); Result := False; end;
  end
  else if CurPageID = NetworkPage.ID then
  begin
    P := StrToIntDef(Trim(NetworkPage.Values[0]), 0);
    if (P < 1024) or (P > 65535) then begin MsgBox('Use uma porta entre 1024 e 65535 (o padrão é 5000).', mbError, MB_OK); Result := False; end
    else if PortInUse(IntToStr(P)) then
    begin
      MsgBox('A porta ' + IntToStr(P) + ' já está em uso por outro programa neste computador. Escolha outra (ex.: 5080).', mbError, MB_OK);
      Result := False;
    end;
  end
  else if CurPageID = BackupPage.ID then
  begin
    Days := StrToIntDef(Trim(BackupPage.Values[3]), 0);
    if Trim(BackupPage.Values[0]) = '' then begin MsgBox('Informe a pasta dos backups.', mbError, MB_OK); Result := False; end
    else if (Length(Trim(BackupPage.Values[2])) <> 5) or (Copy(Trim(BackupPage.Values[2]), 3, 1) <> ':') then
      begin MsgBox('Hora no formato HH:MM (ex.: 02:30).', mbError, MB_OK); Result := False; end
    else if (Days < 1) or (Days > 365) then begin MsgBox('Guarde os backups de 1 a 365 dias.', mbError, MB_OK); Result := False; end;
  end;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo,
  MemoGroupInfo, MemoTasksInfo: String): String;
begin
#ifdef Previa
  MemoDirInfo := 'Local de destino:' + NewLine + Space + 'C:\Program Files\Agenda da Estetica';
#endif
  Result := MemoDirInfo + NewLine + NewLine + MemoComponentsInfo + NewLine + NewLine + MemoTasksInfo;
  if Upgrade then
    Result := Result + NewLine + NewLine + 'Atualização: a configuração, o banco e os usuários são mantidos.'
  else
  begin
    Result := Result + NewLine + NewLine + 'Banco de dados:' + NewLine + Space;
    if DbPage.Values[0] then
    begin
      if SqlExpressInstalled then Result := Result + 'SQL Server Express deste computador'
      else Result := Result + 'instalar o SQL Server Express (download da Microsoft)';
    end
    else Result := Result + DbServer('');
    Result := Result + ', banco ' + DbName('') + NewLine + NewLine +
      'Estética: ' + CompanyPage.Values[0] + ' — ' + CompanyPage.Values[1] + NewLine +
      'Login do dono: ' + Lowercase(Trim(OwnerPage.Values[1])) + NewLine +
      'Endereço: http://localhost:' + Port('') + NewLine +
      'Backup: todo dia às ' + BackupPage.Values[2] + ' em ' + BackupFolder('');
    if Trim(BackupPage.Values[1]) <> '' then Result := Result + ' (cópia em ' + Trim(BackupPage.Values[1]) + ')';
  end;
end;

{ Em modo silencioso as validações das telas não rodam: confere antes de instalar. }
function SilentProblem: String;
begin
  Result := '';
  if Upgrade then Exit;
  if Trim(CompanyPage.Values[0]) = '' then Result := 'Falta /EMPRESA="Nome da estética".'
  else if not ValidLogin(Lowercase(Trim(OwnerPage.Values[1]))) then Result := 'O /LOGIN precisa ter 3 ou mais letras minúsculas ou números.'
  else if OwnerPage.Values[2] = '' then Result := 'Falta /SENHA=... (a senha do dono).'
  else if OwnerPage.Values[2] = 'Admin@123' then Result := 'A /SENHA não pode ser a senha de exemplo do sistema.'
  else if (StrToIntDef(Port(''), 0) < 1024) or (StrToIntDef(Port(''), 0) > 65535) then Result := '/PORTA inválida.'
  else if PortInUse(Port('')) then Result := 'A porta ' + Port('') + ' já está em uso (use /PORTA=...).';
end;

{ Antes de copiar os arquivos: para o serviço e o ícone (atualização) e instala o SQL Server se precisar. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  Media: String;
begin
  Result := '';
#ifdef Previa
  Exit;
#endif
  if WizardSilent then
  begin
    Result := SilentProblem;
    if Result <> '' then Exit;
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AgendaMonitor.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop ' + ServiceName, '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -Command "$s = Get-Service ' + ServiceName + ' -ErrorAction SilentlyContinue; if ($s) { $s.WaitForStatus(''Stopped'', ''00:01:00'') }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);

  if (not Upgrade) and DbPage.Values[0] and (not SqlExpressInstalled) then
  begin
    ExtractTemporaryFile('instalar-sql.ps1');
    Media := '';
    if FileExists(ExpandConstant('{src}\SQLEXPR_x64_ENU.exe')) then Media := ExpandConstant('{src}\SQLEXPR_x64_ENU.exe');
    Result := RunScript(ExpandConstant('{tmp}\instalar-sql.ps1'), '-Instance SQLEXPRESS -Midia "' + Media + '"',
      'Instalando o SQL Server Express',
      'Banco de dados da Microsoft: leva de 5 a 30 minutos. Não feche esta janela.',
      DefaultData + '\instalacao-sql.log|' + DefaultData + '\instalacao-sql-detalhe.log', 120);
    if Result <> '' then
      Result := 'O SQL Server Express não foi instalado:' + #13#10 + Result + #13#10 +
        'Log: ' + DefaultData + '\instalacao-sql.log' + #13#10 +
        'Dica: sem internet, coloque o SQLEXPR_x64_ENU.exe (do site da Microsoft) ao lado deste instalador.';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Answers: TArrayOfString;
  F, Params: String;
begin
  if CurStep <> ssPostInstall then Exit;
#ifdef Previa
  Exit;
#endif
  F := ExpandConstant('{tmp}\respostas.json');
  SetArrayLength(Answers, 1);
  Answers[0] := '{' +
    Prop('servidor', DbServer('')) + ', ' + Prop('banco', DbName('')) + ', ' +
    Prop('usuarioSql', Trim(DbDetailPage.Values[2])) + ', ' + Prop('senhaSql', DbDetailPage.Values[3]) + ', ' +
    Prop('contaServico', 'NT SERVICE\' + ServiceName) + ', ' +
    Prop('empresa', Trim(CompanyPage.Values[0])) + ', ' + Prop('filial', Trim(CompanyPage.Values[1])) + ', ' +
    Prop('nomeDono', Trim(OwnerPage.Values[0])) + ', ' + Prop('login', Lowercase(Trim(OwnerPage.Values[1]))) + ', ' +
    Prop('senha', OwnerPage.Values[2]) + ', ' +
    '"porta": ' + Port('') + ', ' + Prop('pastaDados', DefaultData) + ', ' +
    Prop('backupPasta', BackupFolder('')) + ', ' + Prop('backupCopia', Trim(BackupPage.Values[1])) + ', ' +
    '"backupDias": ' + IntToStr(StrToIntDef(Trim(BackupPage.Values[3]), 14)) + ', ' + Prop('backupHora', Trim(BackupPage.Values[2])) +
    '}';
  SaveStringsToUTF8File(F, Answers, False);
  Params := '-App "' + ExpandConstant('{app}') + '" -Respostas "' + F + '"';
  if Upgrade then Params := Params + ' -Atualizar';
  if WizardIsTaskSelected('firewall') then Params := Params + ' -Firewall';
  InstallError := RunScript(ExpandConstant('{app}\scripts\configurar.ps1'), Params, 'Configurando o servidor',
    'Criando o banco de dados, o serviço do Windows e ligando a API...', DefaultData + '\instalacao.log', 15);
  DeleteFile(F);
  if InstallError <> '' then
    Log('ERRO na configuração: ' + InstallError);
  if (InstallError <> '') and not WizardSilent then
    MsgBox('A instalação terminou com um problema:' + #13#10#13#10 + InstallError + #13#10 +
      'Log completo: ' + DefaultData + '\instalacao.log' + #13#10#13#10 +
      'Corrija e rode o instalador de novo: ele continua de onde parou.', mbError, MB_OK);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
#ifdef Previa
  { Prévia: mostra o caminho de verdade, mas "instala" numa pasta temporária. }
  if CurPageID = wpSelectDir then WizardForm.DirEdit.Text := 'C:\Program Files\Agenda da Estetica';
#endif
  if (CurPageID = wpFinished) then
  begin
    if InstallError = '' then
      WizardForm.FinishedLabel.Caption :=
        'A Agenda está rodando como serviço do Windows (liga sozinha com o computador).' + #13#10#13#10 +
        'Agenda: http://localhost:' + Port('') + #13#10 +
        'Monitor: http://localhost:' + Port('') + '/monitor' + #13#10#13#10 +
        'No celular: ícone perto do relógio > Endereços para o celular.'
    else
      WizardForm.FinishedLabel.Caption :=
        'Os arquivos foram instalados, mas a configuração não terminou:' + #13#10#13#10 + InstallError + #13#10 +
        'Rode o instalador de novo depois de corrigir.';
    { O texto mudou de tamanho: as caixas de "abrir agora" vão para baixo dele. }
    WizardForm.FinishedLabel.AdjustHeight;
    WizardForm.RunList.Top := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(12);
  end;
end;

{ ---------- desinstalação ---------- }

function InitializeUninstall: Boolean;
begin
  Result := True;
  DeleteDatabase := MsgBox('Apagar também o banco de dados?' + #13#10#13#10 +
    'Sim: apaga todos os agendamentos, clientes e o estacionamento (os arquivos de backup ficam guardados).' + #13#10 +
    'Não (recomendado): o banco fica no SQL Server e volta se você instalar de novo.',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
  Params: String;
begin
  if CurUninstallStep <> usUninstall then Exit;
  Params := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\scripts\remover.ps1') + '" -App "' + ExpandConstant('{app}') + '"';
  if DeleteDatabase then Params := Params + ' -ApagarBanco';
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

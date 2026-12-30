const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

procedure InitializeWizard;
begin
  if RegValueExists(HKCU, RunKey, 'DCopy') then
    WizardSelectTasks('startup')
  else
    WizardSelectTasks('!startup');
#ifdef Signer
  WizardSelectTasks('!modern\trust');
#endif
end;

function ManageShell(Action: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{app}\Register.ps1') + '" ' + Action,
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

#ifdef Signer
procedure TrustSigner;
var
  Code: Integer;
  Cmd: String;
begin
  if RegKeyExists(HKLM, 'Software\Microsoft\SystemCertificates\TrustedPeople\Certificates\{#Signer}') then exit;
  if WizardSilent then exit;
  if MsgBox('将证书添加到本机受信任的人，影响所有用户及此证书签署的其他程序。卸载不会移除此信任。' +
      ' ' + #13#10 + 'DCopy Local Test: {#Signer}' + #13#10 + '是否继续？', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then exit;
  Cmd := '-NoProfile -NonInteractive -Command "$ErrorActionPreference=''Stop''; ' +
    '$c=[Security.Cryptography.X509Certificates.X509Certificate2]::new([Convert]::FromBase64String(''{#CertData}'')); ' +
    'if ($c.Thumbprint -ne ''{#Signer}'') {exit 1}; ' +
    '$s=[Security.Cryptography.X509Certificates.X509Store]::new(''TrustedPeople'',''LocalMachine''); ' +
    '$s.Open(''ReadWrite''); $s.Add($c); $s.Close()"';
  ShellExec('runas', ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    Cmd, ExpandConstant('{sys}'), SW_HIDE, ewWaitUntilTerminated, Code);
end;
#endif

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then exit;
  if WizardIsTaskSelected('startup') then
    RegWriteStringValue(HKCU, RunKey, 'DCopy', ExpandConstant('"{app}\DCopy.exe"'))
  else
    RegDeleteValue(HKCU, RunKey, 'DCopy');
#ifdef Signer
  if WizardIsTaskSelected('modern') then begin
    if WizardIsTaskSelected('modern\trust') then TrustSigner;
    if ManageShell('Install') then
      RegDeleteKeyIncludingSubkeys(HKCU, '{#MenuKey}')
    else
      SuppressibleMsgBox('简化菜单注册失败，保留经典菜单。请检查证书信任。详情见 %LOCALAPPDATA%\DCopy-shell-error.log', mbInformation, MB_OK, IDOK);
    exit;
  end;
#endif
  ManageShell('Remove');
end;

Unicode true
ManifestDPIAware true
Name "Jus Sync"
!define RELEASE "1.2.0"
InstallDir "$PROGRAMFILES64\Jus Sync"
RequestExecutionLevel admin
VIProductVersion "${RELEASE}.0"
VIFileVersion "${RELEASE}.0"
SetCompressor /SOLID lzma
SetCompressorDictSize 32
ShowInstDetails show
ShowUninstDetails show

!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

!ifndef PAYLOAD
  !error "Passe o caminho do pacote publicado em PAYLOAD."
!endif
!ifndef DESTINATION
  !define DESTINATION "JusSync_V${RELEASE}_Setup_x64.exe"
!endif

!define MUI_ICON "../src/JusSync.Windows/Assets/JusSync.ico"
!define MUI_UNICON "../src/JusSync.Windows/Assets/JusSync.ico"
!define MUI_ABORTWARNING
OutFile "${DESTINATION}"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "PortugueseBR"

VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "ProductName" "Jus Sync"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "ProductVersion" "${RELEASE}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "FileVersion" "${RELEASE}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "FileDescription" "Instalador Jus Sync para Windows x64"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "LegalCopyright" "Jus Sync"

!macro RequireClosed
  System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "Local\JusSync.Desktop") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONEXCLAMATION "Feche o Jus Sync para continuar."
    Abort
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONEXCLAMATION "Este instalador requer Windows 10 ou 11 x64."
    Abort
  ${EndIf}
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONEXCLAMATION "Este instalador requer Windows x64."
    Abort
  ${EndIf}
  SetRegView 64
  !insertmacro RequireClosed
FunctionEnd

Function un.onInit
  SetRegView 64
  !insertmacro RequireClosed
FunctionEnd

Section "Jus Sync (aplicativo e documentação)" SecApp
  SectionIn RO
  SetShellVarContext all
  SetOutPath "$INSTDIR\app"
  File /r "${PAYLOAD}/*"
  SetOutPath "$INSTDIR"
  File "../README.md"
  File "../docs/CHANGELOG.md"
  File "../docs/TESTES_REAIS.md"
  File "../docs/ARQUITETURA.md"
  SetOutPath "$INSTDIR\licencas"
  File "../docs/licencas/*.txt"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Desinstalar.exe"

  CreateDirectory "$SMPROGRAMS\Jus Sync"
  CreateShortcut "$SMPROGRAMS\Jus Sync\Jus Sync.lnk" "$INSTDIR\app\JusSync.exe" "" "$INSTDIR\app\JusSync.exe"
  CreateShortcut "$SMPROGRAMS\Jus Sync\Restaurar áudio do Windows.lnk" "$INSTDIR\app\JusSync.exe" "--restore" "$INSTDIR\app\JusSync.exe"
  CreateShortcut "$SMPROGRAMS\Jus Sync\Guia de instalação.lnk" "$INSTDIR\README.md"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync" "DisplayName" "Jus Sync"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync" "DisplayVersion" "${RELEASE}"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync" "DisplayIcon" "$INSTDIR\app\JusSync.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync" "UninstallString" '"$INSTDIR\Desinstalar.exe"'
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync" "NoRepair" 1
SectionEnd

Section "Permitir controle no Wi-Fi privado (Firewall)" SecLan
  nsExec::ExecToLog '"$SYSDIR\netsh.exe" advfirewall firewall delete rule name="Jus Sync - controle no Wi-Fi privado"'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\netsh.exe" advfirewall firewall add rule name="Jus Sync - controle no Wi-Fi privado" dir=in action=allow enable=yes profile=private interfacetype=wireless protocol=TCP localport=48291-48322 remoteip=LocalSubnet edge=no program="$INSTDIR\app\JusSync.exe"'
  Pop $0
  ${If} $0 != 0
    DetailPrint "O Windows não aplicou a regra de Firewall. A reprodução por HDMI/Bluetooth continua disponível."
    MessageBox MB_OK|MB_ICONEXCLAMATION "O Firewall não aceitou a regra de Wi-Fi privado. A instalação do áudio continua. Consulte o guia para habilitar o controle remoto."
  ${EndIf}
SectionEnd

Section "Uninstall"
  SetShellVarContext all
  nsExec::ExecToLog '"$INSTDIR\app\JusSync.exe" --restore'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\netsh.exe" advfirewall firewall delete rule name="Jus Sync - controle no Wi-Fi privado"'
  Pop $0
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "JusSync"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\JusSync"
  Delete "$SMPROGRAMS\Jus Sync\Jus Sync.lnk"
  Delete "$SMPROGRAMS\Jus Sync\Restaurar áudio do Windows.lnk"
  Delete "$SMPROGRAMS\Jus Sync\Guia de instalação.lnk"
  RMDir "$SMPROGRAMS\Jus Sync"
  Delete "$INSTDIR\Firewall.ps1"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\CHANGELOG.md"
  Delete "$INSTDIR\TESTES_REAIS.md"
  Delete "$INSTDIR\ARQUITETURA.md"
  Delete "$INSTDIR\Desinstalar.exe"
  RMDir /r "$INSTDIR\app"
  Delete "$INSTDIR\licencas\AspNetCore-Third-Party.txt"
  Delete "$INSTDIR\licencas\DotNet-Third-Party.txt"
  Delete "$INSTDIR\licencas\DotNet.txt"
  Delete "$INSTDIR\licencas\NAudio.txt"
  Delete "$INSTDIR\licencas\QRCoder.txt"
  Delete "$INSTDIR\licencas\WindowsDesktop.txt"
  Delete "$INSTDIR\licencas\NSIS.txt"
  RMDir "$INSTDIR\licencas"
  RMDir "$INSTDIR"
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecApp} "Instala o Jus Sync com o .NET incluído."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecLan} "Autoriza o aplicativo na rede Wi-Fi privada para receber comandos do celular."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

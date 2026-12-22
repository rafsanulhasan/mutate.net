; The mutate.net dashboard as a Windows service. For the whole machine: a service must not run from a folder that
; users can write to. Built by build/installers.sh.
;
;   mutate-dashboard-<version>-win-x64-setup.exe [/S]

Unicode true
SetCompressor /SOLID lzma
!include MUI2.nsh
!include common.nsh

Name "mutate.net dashboard ${VERSION}"
OutFile "${OUTPUT}"
RequestExecutionLevel admin
InstallDir "$PROGRAMFILES64\mutate-dashboard"
VIProductVersion "${FILE_VERSION}"
VIAddVersionKey ProductName "mutate.net dashboard"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey FileDescription "mutate.net dashboard installer"
VIAddVersionKey CompanyName "Rafsanul Hasan"
VIAddVersionKey LegalCopyright "Copyright (c) 2026 Rafsanul Hasan"

!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\mutate-dashboard"
!define KEY_FILE "$COMMONPROGRAMDATA\mutate-dashboard\first-install.txt"

!define MUI_FINISHPAGE_TEXT "The dashboard runs at http://localhost:5080. Its upload key is in ${KEY_FILE}, which only administrators can read: store the key somewhere safe and delete the file."
!insertmacro MUI_PAGE_LICENSE "${FILES}\LICENSE"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!insertmacro PathFunctions ""
!insertmacro PathFunctions "un."

Section "mutate.net dashboard"
  SetRegView 64
  ; An earlier version's uninstaller stops the service, which locks the program, and leaves it registered.
  !insertmacro RemoveEarlierVersion
  SetOutPath "$INSTDIR"
  File /r "${FILES}\*.*"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  ${AddToPath} machine "$INSTDIR"

  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayName" "mutate.net dashboard"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "Publisher" "Rafsanul Hasan"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/rafsanulhasan/mutate.net"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKLM "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "EstimatedSize" $0

  ; 'service install' registers and starts the service, or starts it again after an upgrade. Status 4: not installed.
  nsExec::ExecToStack '"$INSTDIR\mutate-dashboard.exe" service status'
  Pop $1
  Pop $2
  nsExec::ExecToStack '"$INSTDIR\mutate-dashboard.exe" service install'
  Pop $0
  Pop $2
  ${If} $0 != 0
    ; Registered but not running, for example because another program uses the port: the install itself is complete.
    DetailPrint "$2"
    MessageBox MB_ICONEXCLAMATION "The dashboard is installed, but its service did not start. Run 'mutate-dashboard service install' in an elevated terminal to see why." /SD IDOK
  ${EndIf}
  ${If} $1 == 4
    ; The upload key is printed once and only its hash is kept: write it down for administrators only (the file is
    ; closed to others before the key goes in; S-1-5-32-544 is Administrators, S-1-5-18 is SYSTEM).
    CreateDirectory "$COMMONPROGRAMDATA\mutate-dashboard"
    FileOpen $3 "${KEY_FILE}" w
    FileClose $3
    nsExec::Exec 'icacls "${KEY_FILE}" /inheritance:r /grant:r *S-1-5-32-544:F *S-1-5-18:F'
    Pop $0
    ${If} $0 == 0
      FileOpen $3 "${KEY_FILE}" w
      FileWriteUTF16LE /BOM $3 "$2"
      FileClose $3
    ${EndIf}
  ${EndIf}
SectionEnd

Function .onInit
  SetShellVarContext all
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "The mutate.net dashboard needs 64-bit Windows." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
FunctionEnd

Function un.onInit
  SetShellVarContext all
FunctionEnd

Section "Uninstall"
  SetRegView 64
  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/UPGRADE" $0
  ${If} ${Errors}
    nsExec::ExecToLog '"$INSTDIR\mutate-dashboard.exe" service uninstall'
    Pop $0
    ${un.RemoveFromPath} machine "$INSTDIR"
    DeleteRegKey HKLM "${UNINSTALL_KEY}"
  ${Else}
    nsExec::ExecToLog '"$INSTDIR\mutate-dashboard.exe" service stop'
    Pop $0
  ${EndIf}
  ; Reports and settings are in %ProgramData%\mutate-dashboard and stay.
  !include "${FILES}\..\dashboard-uninstall.nsh"
  Delete "$INSTDIR\uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd

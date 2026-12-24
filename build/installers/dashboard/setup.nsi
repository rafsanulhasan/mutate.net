; The mutate.net dashboard for Windows. Built by build/installers/build.sh.
;
; It asks whom to install for:
;   Only me    %LocalAppData%\Programs, started at sign-in. Needs no administrator, and is the default.
;   Everyone   Program Files, as a Windows service (which must not run from a folder that users can write to). Windows
;              asks for an administrator, unless one runs the installer.
;
;   mutate-dashboard-<version>-win-x64-setup.exe [/S] [/CURRENTUSER | /ALLUSERS] [/NOPATH] [/D=C:\folder]

Unicode true
SetCompressor /SOLID lzma
!include MUI2.nsh
!include nsDialogs.nsh
!include common.nsh

Name "mutate.net dashboard ${VERSION}"
OutFile "${OUTPUT}"
RequestExecutionLevel user
VIProductVersion "${FILE_VERSION}"
VIAddVersionKey ProductName "mutate.net dashboard"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey FileDescription "mutate.net dashboard installer"
VIAddVersionKey CompanyName "Rafsanul Hasan"
VIAddVersionKey LegalCopyright "Copyright (c) 2026 Rafsanul Hasan"

!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\mutate-dashboard"

Var Scope        ; user or machine
Var ScopeGiven   ; 1 when a switch chose it
Var UserOption   ; what the dashboard's service commands need for this scope
Var KeyFile      ; where the first install writes the upload key
Var FinishText
Var MachineButton

!define MUI_FINISHPAGE_TEXT "$FinishText"
!insertmacro MUI_PAGE_LICENSE "${FILES}\LICENSE"
Page custom ScopePage ScopePageLeave
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!insertmacro PathFunctions ""
!insertmacro PathFunctions "un."

; The registry root (SHCTX) and the service commands of $Scope.
!macro ScopeFunctions un
Function ${un}UseScope
  ${If} $Scope == machine
    SetShellVarContext all
    StrCpy $UserOption ""
  ${Else}
    SetShellVarContext current
    StrCpy $UserOption " --user"
  ${EndIf}
FunctionEnd

; Returns 1 in $0 when this process may install for everyone.
Function ${un}IsAdministrator
  UserInfo::GetAccountType
  Pop $0
  ${If} $0 == "Admin"
    StrCpy $0 1
  ${Else}
    StrCpy $0 0
  ${EndIf}
FunctionEnd

; Stops a copy that was started as an administrator and is none, which would otherwise start the next one for ever.
; $1 holds the parameters.
Function ${un}StopIfElevated
  ClearErrors
  ${GetOptions} $1 "/ELEVATED" $0
  ${IfNot} ${Errors}
    MessageBox MB_ICONSTOP "Only an administrator can do this for everyone." /SD IDOK
    SetErrorLevel 1
    Quit
  ${EndIf}
FunctionEnd
!macroend
!insertmacro ScopeFunctions ""
!insertmacro ScopeFunctions "un."

; Hands over to a copy of this installer that an administrator runs, waits for it, and quits. ExecShellWait has no exit
; code, so whether it worked is read from what it registers.
Function ContinueAsAdministrator
  ${GetParameters} $1
  Call StopIfElevated
  HideWindow
  ExecShellWait "runas" "$EXEPATH" "/ELEVATED /ALLUSERS $1"
  ReadRegStr $0 HKLM "${UNINSTALL_KEY}" "DisplayVersion"
  ${If} $0 == "${VERSION}"
    SetErrorLevel 0
  ${Else}
    SetErrorLevel 1
  ${EndIf}
  Quit
FunctionEnd

Function ScopePage
  ${If} $ScopeGiven == 1
    Abort ; skips the page
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "Choose Users" "Choose for whom to install the dashboard."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateFirstRadioButton} 0 10u 100% 12u "Only for &me (needs no administrator)"
  Pop $1
  ${NSD_CreateLabel} 12u 24u 95% 20u "Starts when you sign in and stops when you sign out. Your reports are in your own profile."
  Pop $0
  ${NSD_CreateAdditionalRadioButton} 0 54u 100% 12u "For &everyone, as a Windows service (asks for an administrator)"
  Pop $MachineButton
  ${NSD_CreateLabel} 12u 68u 95% 20u "Starts with the computer and runs when nobody is signed in: for a team or a build server."
  Pop $0
  ${If} $Scope == machine
    ${NSD_Check} $MachineButton
  ${Else}
    ${NSD_Check} $1
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function ScopePageLeave
  ${NSD_GetState} $MachineButton $0
  ${If} $0 == ${BST_CHECKED}
    StrCpy $Scope machine
    Call IsAdministrator
    ${If} $0 == 0
      Call ContinueAsAdministrator
    ${EndIf}
  ${Else}
    StrCpy $Scope user
  ${EndIf}
  Call UseScope
FunctionEnd

Section "mutate.net dashboard"
  SetRegView 64
  ${If} $INSTDIR == ""
    ${If} $Scope == machine
      StrCpy $INSTDIR "$PROGRAMFILES64\mutate-dashboard"
    ${Else}
      StrCpy $INSTDIR "$LOCALAPPDATA\Programs\mutate-dashboard"
    ${EndIf}
  ${EndIf}
  ${If} $Scope == machine
    StrCpy $KeyFile "$COMMONPROGRAMDATA\mutate-dashboard\first-install.txt"
    StrCpy $FinishText "The dashboard runs at http://localhost:5080. Its upload key is in $KeyFile, which only administrators can read: store the key somewhere safe and delete the file."
  ${Else}
    StrCpy $KeyFile "$LOCALAPPDATA\mutate-dashboard\first-install.txt"
    StrCpy $FinishText "The dashboard runs at http://localhost:5080 while you are signed in. Its upload key is in $KeyFile: store the key somewhere safe and delete the file."
  ${EndIf}

  ; An earlier version's uninstaller stops the dashboard, which locks the program, and leaves it registered.
  !insertmacro RemoveEarlierVersion
  SetOutPath "$INSTDIR"
  File /r "${FILES}\*.*"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/NOPATH" $0
  ${If} ${Errors}
    ${If} $Scope == machine
      ${AddToPath} machine "$INSTDIR"
    ${Else}
      ${AddToPath} user "$INSTDIR"
    ${EndIf}
  ${EndIf}

  WriteRegStr SHCTX "${UNINSTALL_KEY}" "DisplayName" "mutate.net dashboard"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "Publisher" "Rafsanul Hasan"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/rafsanulhasan/mutate.net"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr SHCTX "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD SHCTX "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD SHCTX "${UNINSTALL_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD SHCTX "${UNINSTALL_KEY}" "EstimatedSize" $0

  ; 'service install' registers and starts the dashboard, or starts it again after an upgrade. Status 4: not installed.
  nsExec::ExecToStack '"$INSTDIR\mutate-dashboard.exe" service status$UserOption'
  Pop $1
  Pop $2
  nsExec::ExecToStack '"$INSTDIR\mutate-dashboard.exe" service install$UserOption'
  Pop $0
  Pop $2
  ${If} $0 != 0
    ; Registered but not running, for example because another program uses the port: the install itself is complete.
    DetailPrint "$2"
    MessageBox MB_ICONEXCLAMATION "The dashboard is installed, but it did not start. Run 'mutate-dashboard service install$UserOption' in a new terminal (an elevated one for the Windows service) to see why." /SD IDOK
  ${EndIf}
  ${If} $1 == 4
    ; The upload key is printed once and only its hash is kept, so write it down. The service's folder is for more than
    ; administrators, so there the file is closed to others before the key goes in (S-1-5-32-544 is Administrators,
    ; S-1-5-18 is SYSTEM); a user's own folder is closed to others already.
    ${GetParent} "$KeyFile" $4
    CreateDirectory "$4"
    FileOpen $3 "$KeyFile" w
    FileClose $3
    StrCpy $0 0
    ${If} $Scope == machine
      nsExec::Exec 'icacls "$KeyFile" /inheritance:r /grant:r *S-1-5-32-544:F *S-1-5-18:F'
      Pop $0
    ${EndIf}
    ${If} $0 == 0
      FileOpen $3 "$KeyFile" w
      FileWriteUTF16LE /BOM $3 "$2"
      FileClose $3
    ${EndIf}
  ${EndIf}
SectionEnd

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "The mutate.net dashboard needs 64-bit Windows." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  SetRegView 64
  ReadRegStr $0 HKCU "Software\mutate-dashboard" "Msi"
  ${If} $0 != ""
    MessageBox MB_ICONSTOP "The dashboard was installed with the .msi of $0. Remove it with that one first (Settings > Apps), or use it to upgrade the dashboard." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}

  ; An upgrade is for whom the earlier version is, and a first install for this user.
  StrCpy $Scope user
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  ReadRegStr $1 HKLM "${UNINSTALL_KEY}" "InstallLocation"
  ${If} $0 == ""
  ${AndIf} $1 != ""
    StrCpy $Scope machine
  ${EndIf}

  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/ALLUSERS" $0
  ${IfNot} ${Errors}
    StrCpy $Scope machine
    StrCpy $ScopeGiven 1
  ${EndIf}
  ClearErrors
  ${GetOptions} $1 "/CURRENTUSER" $0
  ${IfNot} ${Errors}
    ${If} $ScopeGiven == 1
      MessageBox MB_ICONSTOP "Use /ALLUSERS or /CURRENTUSER, not both." /SD IDOK
      SetErrorLevel 2
      Abort
    ${EndIf}
    StrCpy $Scope user
    StrCpy $ScopeGiven 1
  ${EndIf}

  ${If} $Scope == machine
    ${If} $ScopeGiven == 1
    ${OrIf} ${Silent}
      Call IsAdministrator
      ${If} $0 == 0
        Call ContinueAsAdministrator
      ${EndIf}
    ${EndIf}
  ${EndIf}
  Call UseScope
FunctionEnd

Function un.onInit
  SetRegView 64
  StrCpy $Scope user
  ReadRegStr $0 HKLM "${UNINSTALL_KEY}" "InstallLocation"
  ${If} $0 == $INSTDIR
    StrCpy $Scope machine
    Call un.IsAdministrator
    ${If} $0 == 0
      ${GetParameters} $1
      Call un.StopIfElevated
      ExecShellWait "runas" "$INSTDIR\uninstall.exe" "/ELEVATED $1"
      Quit
    ${EndIf}
  ${EndIf}
  Call un.UseScope
FunctionEnd

Section "Uninstall"
  SetRegView 64
  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/UPGRADE" $0
  ${If} ${Errors}
    nsExec::ExecToLog '"$INSTDIR\mutate-dashboard.exe" service uninstall$UserOption'
    Pop $0
    ${If} $Scope == machine
      ${un.RemoveFromPath} machine "$INSTDIR"
    ${Else}
      ${un.RemoveFromPath} user "$INSTDIR"
    ${EndIf}
    DeleteRegKey SHCTX "${UNINSTALL_KEY}"
  ${Else}
    nsExec::ExecToLog '"$INSTDIR\mutate-dashboard.exe" service stop$UserOption'
    Pop $0
  ${EndIf}
  ; Reports and settings are in the mutate-dashboard folder of %LocalAppData% or %ProgramData%, and stay.
  !include "${FILES}\..\dashboard-uninstall.nsh"
  Delete "$INSTDIR\uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd

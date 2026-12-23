; Shared by the CLI and the dashboard installers: PATH editing and the upgrade of an earlier install.

!include LogicLib.nsh
!include FileFunc.nsh
!include WinMessages.nsh
!include x64.nsh

; NSIS strings hold 1024 characters and a PATH can be longer, so writing one through NSIS variables could cut it off.
; These functions edit the registry value in memory they allocate instead.
;
;   ${AddToPath} user|machine "C:\folder"        ${un.RemoveFromPath} user|machine "C:\folder"
!macro PathFunctions un
Function ${un}FindInPath
  ; $R0: the PATH's text, $R1: the folder. Returns the whole entry's address in $R2, or 0.
  Push $0
  Push $1
  Push $2
  StrCpy $R2 $R0
  ${Do}
    System::Call 'shlwapi::StrStrIW(p R2, w R1) p .R2'
    ${If} $R2 P= 0
      ${ExitDo}
    ${EndIf}
    StrCpy $0 ";"
    ${If} $R2 P<> $R0
      IntPtrOp $1 $R2 - 2
      System::Call '*$1(&w1 .r0)'
    ${EndIf}
    StrLen $2 $R1
    IntOp $2 $2 * 2
    IntPtrOp $1 $R2 + $2
    System::Call '*$1(&i2 .r2)'
    ${If} $0 == ";"
      ${If} $2 = 0
      ${OrIf} $2 = 59
        ${ExitDo}
      ${EndIf}
    ${EndIf}
    IntPtrOp $R2 $R2 + 2
  ${Loop}
  Pop $2
  Pop $1
  Pop $0
FunctionEnd

Function ${un}EditPath
  ; Stack: the action (add or remove), the scope (user or machine), the folder.
  Exch $R1 ; folder
  Exch
  Exch $R3 ; scope
  Exch 2
  Exch $R4 ; action
  Push $R0
  Push $R2
  Push $0
  Push $1
  Push $2
  Push $3
  Push $4
  Push $5
  ${If} $R3 == machine
    ; KEY_READ | KEY_WRITE | KEY_WOW64_64KEY
    System::Call 'advapi32::RegOpenKeyExW(p 0x80000002, w "SYSTEM\CurrentControlSet\Control\Session Manager\Environment", i 0, i 0x2011F, *p .r0) i .r1'
  ${Else}
    System::Call 'advapi32::RegOpenKeyExW(p 0x80000001, w "Environment", i 0, i 0x2001F, *p .r0) i .r1'
  ${EndIf}
  ${If} $1 = 0
    System::Call 'advapi32::RegQueryValueExW(p r0, w "Path", p 0, *i .r2, p 0, *i .r3) i .r1'
    ${If} $1 = 2 ; ERROR_FILE_NOT_FOUND: there is no PATH yet, so make one (type 2 is REG_EXPAND_SZ)
      StrCpy $2 2
      StrCpy $3 0
    ${ElseIf} $1 <> 0
    ${OrIf} $3 == ""
      StrCpy $3 -1 ; unreadable: leave it alone
    ${EndIf}
    ; Room for the value, the separator, the folder and the end (the memory is zeroed).
    StrLen $4 $R1
    IntOp $4 $4 * 2
    IntOp $5 $3 + $4
    IntOp $5 $5 + 8
    System::Alloc $5
    Pop $R0
    ${If} $3 > 0
      System::Call 'advapi32::RegQueryValueExW(p r0, w "Path", p 0, p 0, p R0, *i r3) i .r1'
    ${Else}
      StrCpy $1 $3
    ${EndIf}
    ${If} $1 = 0
      Call ${un}FindInPath
      StrCpy $1 unchanged
      ${If} $R4 == add
      ${AndIf} $R2 P= 0
        System::Call 'kernel32::lstrlenW(p R0) i .r3'
        ${If} $3 > 0
          IntOp $5 $3 - 1
          IntOp $5 $5 * 2
          IntPtrOp $5 $R0 + $5
          System::Call '*$5(&i2 .r5)'
          ${If} $5 <> 59
            System::Call 'kernel32::lstrcatW(p R0, w ";")'
          ${EndIf}
        ${EndIf}
        System::Call 'kernel32::lstrcatW(p R0, w R1)'
        StrCpy $1 changed
      ${ElseIf} $R4 == remove
      ${AndIf} $R2 P<> 0
        IntPtrOp $5 $R2 + $4 ; what follows the folder
        System::Call '*$5(&i2 .r3)'
        ${If} $3 = 59
          IntPtrOp $5 $5 + 2
        ${ElseIf} $R2 P<> $R0
          IntPtrOp $R2 $R2 - 2
        ${EndIf}
        System::Call 'kernel32::lstrlenW(p r5) i .r3'
        IntOp $3 $3 + 1
        IntOp $3 $3 * 2
        System::Call 'kernel32::RtlMoveMemory(p R2, p r5, p r3)'
        StrCpy $1 changed
      ${EndIf}
      ${If} $1 == changed
        System::Call 'kernel32::lstrlenW(p R0) i .r3'
        IntOp $3 $3 + 1
        IntOp $3 $3 * 2
        System::Call 'advapi32::RegSetValueExW(p r0, w "Path", i 0, i r2, p R0, i r3) i .r1'
        SendMessage ${HWND_BROADCAST} ${WM_WININICHANGE} 0 "STR:Environment" /TIMEOUT=5000
      ${EndIf}
    ${EndIf}
    System::Free $R0
    System::Call 'advapi32::RegCloseKey(p r0)'
  ${EndIf}
  Pop $5
  Pop $4
  Pop $3
  Pop $2
  Pop $1
  Pop $0
  Pop $R2
  Pop $R0
  Pop $R4
  Pop $R1
  Pop $R3
FunctionEnd
!macroend

!macro AddToPath scope folder
  Push add
  Push ${scope}
  Push "${folder}"
  Call EditPath
!macroend
!define AddToPath "!insertmacro AddToPath"

!macro un.RemoveFromPath scope folder
  Push remove
  Push ${scope}
  Push "${folder}"
  Call un.EditPath
!macroend
!define un.RemoveFromPath "!insertmacro un.RemoveFromPath"

; Removes the files of the version in $INSTDIR, so that none it alone had stays behind. /UPGRADE keeps the PATH
; entry, the settings and the service; _?= makes the uninstaller run in place, so that ExecWait waits for it.
!macro RemoveEarlierVersion
  ${If} ${FileExists} "$INSTDIR\uninstall.exe"
    DetailPrint "Removing the earlier version"
    ExecWait '"$INSTDIR\uninstall.exe" /S /UPGRADE _?=$INSTDIR' $0
    ${If} $0 <> 0
      SetErrorLevel 1
      Abort "The earlier version could not be removed (exit code $0)."
    ${EndIf}
  ${EndIf}
!macroend

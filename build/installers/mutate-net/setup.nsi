; The mutate.net CLI for Windows: per user, so it needs no administrator. Built by build/installers/build.sh.
;
;   mutate-net-<version>-win-x64-setup.exe [/S] [/COMPONENTS=<list>] [/DASHBOARD] [/NOPATH] [/D=C:\folder]
;
; The components are those of components.tsv. /COMPONENTS takes a comma-separated list of their names. A group that the
; list names nothing of is installed whole: /COMPONENTS=js is JavaScript with every runner, framework, reporter and
; tool, /COMPONENTS=js-runner-vitest has Vitest only (JavaScript's runners and frameworks are one group, .NET's two). A minus leaves one out: /COMPONENTS=all,-rust.
; Without /COMPONENTS an upgrade keeps the components that are installed, and a first install takes them all.
; /DASHBOARD installs the dashboard too, with its own installer, which is inside this one.

Unicode true
SetCompressor /SOLID lzma
!include MUI2.nsh
!include Sections.nsh
!include WordFunc.nsh
!include common.nsh
!include "${LISTS}\names.nsh"

Name "mutate.net ${VERSION}"
OutFile "${OUTPUT}"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\mutate.net"
InstallDirRegKey HKCU "Software\mutate.net" "InstallDir"
VIProductVersion "${FILE_VERSION}"
VIAddVersionKey ProductName "mutate.net"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey FileDescription "mutate.net installer"
VIAddVersionKey CompanyName "Rafsanul Hasan"
VIAddVersionKey LegalCopyright "Copyright (c) 2026 Rafsanul Hasan"

!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\mutate.net"

Var FinishText

!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_SMALLDESC
!define MUI_FINISHPAGE_TEXT "$FinishText"
!insertmacro MUI_PAGE_LICENSE "${PARTS}\core\LICENSE"
!define MUI_PAGE_CUSTOMFUNCTION_SHOW EnlargeTree
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!insertmacro PathFunctions ""
!insertmacro PathFunctions "un."

Var Components
Var NoPath

Section "mutate.net (required)" SecCore
  SectionIn RO
  !insertmacro RemoveEarlierVersion
  SetOutPath "$INSTDIR"
  File /r "${PARTS}\core\*.*"
  StrCpy $Components ""
SectionEnd

!macro ComponentSection id title symbol
Section "${title}" ${symbol}
  SetOutPath "$INSTDIR"
  File /r "${PARTS}\${id}\*.*"
  StrCpy $Components "$Components${id},"
SectionEnd
!macroend

; Always there: the report command and the result cache read it.
!macro JsonSection
Section "JSON (required)" SecJson
  SectionIn RO
SectionEnd
!macroend

; The dashboard's own installer does the work, for this user unless the dashboard is there for everyone, and
; registers the dashboard as a program of its own.
!macro DashboardSection
Section /o "Dashboard" SecDashboard
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "/oname=dashboard-setup.exe" "${DASHBOARD}"
  DetailPrint "Installing the dashboard"
  ExecWait '"$PLUGINSDIR\dashboard-setup.exe" /S' $0
  ${If} $0 == 0
    StrCpy $FinishText "$FinishText$\r$\n$\r$\nThe dashboard runs at http://localhost:5080. Its upload key is in $LOCALAPPDATA\mutate-dashboard\first-install.txt: store the key somewhere safe and delete the file."
  ${Else}
    MessageBox MB_ICONEXCLAMATION "mutate.net is installed, but its dashboard is not. Run the dashboard's own installer to see why." /SD IDOK
  ${EndIf}
SectionEnd
!macroend

!include "${LISTS}\sections.nsh"

Section "Add to PATH" SecPath
  ${AddToPath} user "$INSTDIR"
SectionEnd

Section "-Register"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  WriteRegStr HKCU "Software\mutate.net" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\mutate.net" "Parts" "$Components"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "mutate.net"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "Rafsanul Hasan"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/rafsanulhasan/mutate.net"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\mutate.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "EstimatedSize" $0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecCore} "The program, reports and the .NET runtime it runs on."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecJson} "The report other commands read. Always installed."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDashboard} "A web page on this computer that keeps and compares your reports. It starts when you sign in. Its own installer can make it a Windows service for everyone."
  !include "${LISTS}\descriptions.nsh"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecPath} "Lets you run 'mutate' in any terminal."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; The position of a control on the components page: left $R1, top $R2, right $R3, bottom $R4.
!macro ControlPosition control
  GetDlgItem $R5 $mui.ComponentsPage ${control}
  System::Call '*(i, i, i, i) p .R6'
  System::Call 'user32::GetWindowRect(p R5, p R6)'
  System::Call 'user32::MapWindowPoints(p 0, p $mui.ComponentsPage, p R6, i 2)'
  System::Call '*$R6(i .R1, i .R2, i .R3, i .R4)'
  System::Free $R6
!macroend

; The default page shows seven lines at half the width, too little for this tree: it takes the place of the two texts
; above and beside it.
Function EnlargeTree
  !insertmacro ControlPosition 1006 ; the text above
  ShowWindow $R5 ${SW_HIDE}
  StrCpy $0 $R1
  StrCpy $1 $R2
  GetDlgItem $R5 $mui.ComponentsPage 1022 ; "Select components to install"
  ShowWindow $R5 ${SW_HIDE}
  !insertmacro ControlPosition 1032 ; the tree
  IntOp $2 $R3 - $0
  IntOp $3 $R4 - $1
  System::Call 'user32::MoveWindow(p R5, i r0, i r1, i r2, i r3, i 1)'
FunctionEnd

; ${If} ${ListHas} "text": whether $Components (",csharp,js,") holds the text.
Function ListHas
  Exch $R0
  Push $R1
  Push $R2
  Push $R3
  StrLen $R1 $R0
  StrCpy $R2 0
  loop:
    StrCpy $R3 $Components $R1 $R2
    ${If} $R3 == $R0
      StrCpy $R0 1
      Goto done
    ${EndIf}
    ${If} $R3 == ""
      StrCpy $R0 0
      Goto done
    ${EndIf}
    IntOp $R2 $R2 + 1
    Goto loop
  done:
  Pop $R3
  Pop $R2
  Pop $R1
  Exch $R0
FunctionEnd
!macro _ListHas _a _b _t _f
  !insertmacro _LOGICLIB_TEMP
  Push "${_b}"
  Call ListHas
  Pop $_LOGICLIB_TEMP
  !insertmacro _== $_LOGICLIB_TEMP 1 `${_t}` `${_f}`
!macroend
!define ListHas `"" ListHas`

Var AnyLanguage

; Selects exactly the components of $Components: what an earlier install had.
!macro RestorePart id section group parent
  !insertmacro RestoreLanguage ${id} ${section} ${parent}
!macroend
!macro RestoreLanguage id section parent
  ${If} ${ListHas} ",${id},"
    !insertmacro SelectSection ${section}
  ${Else}
    !insertmacro UnselectSection ${section}
  ${EndIf}
!macroend

; Selects the components a /COMPONENTS list asks for. Naming a runner or framework asks for its language too.
!macro ChooseLanguage id section parent
  !insertmacro UnselectSection ${section}
  ${If} $AnyLanguage == 0
  ${OrIf} ${ListHas} ",${id},"
    !insertmacro SelectSection ${section}
  ${EndIf}
  !if "${id}" == "csharp"
    ${If} ${ListHas} ",fsharp,"
    ${OrIf} ${ListHas} ",dotnet-"
      !insertmacro SelectSection ${section}
    ${EndIf}
  !else if "${id}" == "js"
    ${If} ${ListHas} ",js-"
      !insertmacro SelectSection ${section}
    ${EndIf}
  !endif
  !insertmacro LeaveOut ${id} ${section} ${parent}
!macroend
!macro ChoosePart id section group parent
  !insertmacro SelectSection ${section}
  ${If} ${ListHas} ",${group}"
  ${AndIfNot} ${ListHas} ",${id},"
    !insertmacro UnselectSection ${section}
  ${EndIf}
  !insertmacro LeaveOut ${id} ${section} ${parent}
!macroend
!macro LeaveOut id section parent
  ${If} ${ListHas} ",-${id},"
    !insertmacro UnselectSection ${section}
  ${EndIf}
  !if "${parent}" != "-1"
    ${IfNot} ${SectionIsSelected} ${parent}
      !insertmacro UnselectSection ${section}
    ${EndIf}
  !endif
!macroend

Function ChooseComponents
  StrCpy $AnyLanguage 0
  ${If} ${ListHas} ",csharp,"
  ${OrIf} ${ListHas} ",fsharp,"
  ${OrIf} ${ListHas} ",dotnet-"
  ${OrIf} ${ListHas} ",js,"
  ${OrIf} ${ListHas} ",js-"
  ${OrIf} ${ListHas} ",python,"
  ${OrIf} ${ListHas} ",go,"
  ${OrIf} ${ListHas} ",rust,"
  ${OrIf} ${ListHas} ",java,"
  ${OrIf} ${ListHas} ",cpp,"
  ${OrIf} ${ListHas} ",php,"
  ${OrIf} ${ListHas} ",wasm,"
  ${OrIf} ${ListHas} ",native,"
  ${OrIf} ${ListHas} ",llvm,"
    StrCpy $AnyLanguage 1
  ${EndIf}
  !define ACTION Choose
  !include "${LISTS}\each.nsh"
  !undef ACTION
FunctionEnd

; Stops at a name in $Components that is no component, instead of installing something else than was asked for.
Function CheckComponents
  StrCpy $R5 $Components
  StrCpy $R6 1
  next:
    ${WordFind} "$R5" "," "E+$R6" $R7
    IfErrors done
    StrCpy $R8 $R7 1
    ${If} $R8 == "-"
      StrCpy $R8 $R7 "" 1
    ${Else}
      StrCpy $R8 $R7
    ${EndIf}
    StrCpy $Components "${COMPONENT_NAMES}"
    ${IfNot} ${ListHas} ",$R8,"
      MessageBox MB_ICONSTOP "'$R8' is not a component of mutate.net. The components are:$\r$\n${COMPONENT_NAMES}" /SD IDOK
      SetErrorLevel 2
      Abort
    ${EndIf}
    IntOp $R6 $R6 + 1
    Goto next
  done:
  StrCpy $Components $R5
FunctionEnd

Function .onInit
  StrCpy $FinishText "Open a new terminal, go to a test project and run 'mutate'."
  ReadRegStr $0 HKCU "Software\mutate.net" "Msi"
  ${If} $0 != ""
    MessageBox MB_ICONSTOP "mutate.net was installed with its .msi. Remove it in Settings > Apps first, or use the .msi to upgrade it." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "mutate.net needs 64-bit Windows." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}

  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/COMPONENTS=" $Components
  ${IfNot} ${Errors}
    StrCpy $Components ",$Components,"
    Call CheckComponents
    Call ChooseComponents
  ${Else}
    ReadRegStr $Components HKCU "Software\mutate.net" "Parts"
    ${If} $Components != ""
      StrCpy $Components ",$Components"
      !define ACTION Restore
      !include "${LISTS}\each.nsh"
      !undef ACTION
    ${EndIf}
  ${EndIf}

  ; An upgrade takes the dashboard along.
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\mutate-dashboard" "InstallLocation"
  ${If} $0 != ""
    !insertmacro SelectSection ${SecDashboard}
  ${EndIf}
  ClearErrors
  ${GetOptions} $1 "/DASHBOARD" $0
  ${IfNot} ${Errors}
    !insertmacro SelectSection ${SecDashboard}
  ${EndIf}

  ClearErrors
  ${GetOptions} $1 "/NOPATH" $NoPath
  ${IfNot} ${Errors}
    !insertmacro UnselectSection ${SecPath}
  ${EndIf}
FunctionEnd

; Keeps the ticks consistent; $0 is the section the user clicked. Clearing a language clears its parts, ticking it
; ticks its runners and frameworks, and ticking a part ticks its language.
!macro FollowLanguage id section parent
  !if "${parent}" != "-1"
    ${If} $0 == ${section}
    ${AndIf} ${SectionIsSelected} ${section}
    ${AndIfNot} ${SectionIsSelected} ${parent}
      !insertmacro SelectSection ${parent}
      StrCpy $0 ${parent} ; F# ticked C#: its runners and frameworks follow as if C# was ticked
    ${EndIf}
  !endif
  !insertmacro FollowParent ${section} ${parent}
!macroend
!macro FollowPart id section group parent
  !insertmacro FollowParent ${section} ${parent}
  !if "${parent}" != "-1"
  !if "${group}" != "tool-"
    ${If} $0 == ${parent}
    ${AndIf} ${SectionIsSelected} ${parent}
      !insertmacro SelectSection ${section}
    ${EndIf}
  !endif
  !endif
!macroend
!macro FollowParent section parent
  !if "${parent}" != "-1"
    ${If} ${SectionIsSelected} ${section}
    ${AndIfNot} ${SectionIsSelected} ${parent}
      ${If} $0 == ${parent}
        !insertmacro UnselectSection ${section}
      ${Else}
        !insertmacro SelectSection ${parent}
      ${EndIf}
    ${EndIf}
  !endif
!macroend
Function .onSelChange
  !define ACTION Follow
  !include "${LISTS}\each.nsh"
  !undef ACTION
FunctionEnd

Section "Uninstall"
  !include "${PARTS}\uninstall.nsh"
  Delete "$INSTDIR\uninstall.exe"
  RMDir "$INSTDIR"
  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/UPGRADE" $0
  ${If} ${Errors}
    ${un.RemoveFromPath} user "$INSTDIR"
    DeleteRegKey HKCU "${UNINSTALL_KEY}"
    DeleteRegKey HKCU "Software\mutate.net"
  ${EndIf}
SectionEnd

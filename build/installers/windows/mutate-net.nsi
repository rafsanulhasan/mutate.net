; The mutate.net CLI for Windows: per user, so it needs no administrator. Built by build/installers.sh.
;
;   mutate-net-<version>-win-x64-setup.exe [/S] [/COMPONENTS=csharp,js|all] [/NOPATH] [/D=C:\folder]
;
; Without /COMPONENTS an upgrade keeps the components that are installed, and a first install takes them all.

Unicode true
SetCompressor /SOLID lzma
!include MUI2.nsh
!include Sections.nsh
!include WordFunc.nsh
!include common.nsh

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

!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_SMALLDESC
!define MUI_FINISHPAGE_TEXT "Open a new terminal, go to a test project and run 'mutate'."
!insertmacro MUI_PAGE_LICENSE "${PARTS}\core\LICENSE"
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

SectionGroup /e "Languages" SecLanguages
  !insertmacro ComponentSection csharp "C#" SecCSharp
  !insertmacro ComponentSection fsharp "F#" SecFSharp
  !insertmacro ComponentSection js "JavaScript and TypeScript" SecJs
  !insertmacro ComponentSection rust "Rust" SecRust
  !insertmacro ComponentSection go "Go" SecGo
  !insertmacro ComponentSection python "Python" SecPython
SectionGroupEnd

Section "Add to PATH" SecPath
  ${AddToPath} user "$INSTDIR"
SectionEnd

Section "-Register"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  WriteRegStr HKCU "Software\mutate.net" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\mutate.net" "Components" "$Components"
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
  !insertmacro MUI_DESCRIPTION_TEXT ${SecCSharp} "C# projects, on Microsoft.Testing.Platform or VSTest. Needs the .NET SDK."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecFSharp} "F# projects. Needs C# support and the .NET SDK."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecJs} "JavaScript and TypeScript projects on Vitest or Jest. Needs Node.js 20 or later."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecRust} "Rust packages (cargo test). Needs cargo."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecGo} "Go modules (go test). Needs Go 1.24 or later."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecPython} "Python projects (pytest). Needs Python 3.10 or later."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecPath} "Lets you run 'mutate' in any terminal."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; Ticks a component when the list in $Components (",csharp,js,") names it, else clears it.
!macro SelectComponent id section
  ${WordFind} "$Components" ",${id}," "E+1{" $0
  ${If} ${Errors}
    !insertmacro UnselectSection ${section}
  ${Else}
    !insertmacro SelectSection ${section}
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "mutate.net needs 64-bit Windows." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}

  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/COMPONENTS=" $Components
  ${If} ${Errors}
    ReadRegStr $Components HKCU "Software\mutate.net" "Components"
  ${EndIf}
  ${If} $Components != ""
  ${AndIf} $Components != "all"
    StrCpy $Components ",$Components,"
    !insertmacro SelectComponent csharp ${SecCSharp}
    !insertmacro SelectComponent fsharp ${SecFSharp}
    !insertmacro SelectComponent js ${SecJs}
    !insertmacro SelectComponent rust ${SecRust}
    !insertmacro SelectComponent go ${SecGo}
    !insertmacro SelectComponent python ${SecPython}
    Call .onSelChange
  ${EndIf}

  ClearErrors
  ${GetOptions} $1 "/NOPATH" $NoPath
  ${IfNot} ${Errors}
    !insertmacro UnselectSection ${SecPath}
  ${EndIf}
FunctionEnd

; F# support uses the C# part.
Function .onSelChange
  ${If} ${SectionIsSelected} ${SecFSharp}
    !insertmacro SelectSection ${SecCSharp}
  ${EndIf}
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

Unicode true
RequestExecutionLevel user
Name "JVT"
BrandingText "JVT Video Editor"
OutFile "JVT-Windows-Setup.exe"

!ifndef JVT_VERSION
  !error "Specify JVT_VERSION using Build-Installer.ps1."
!endif
VIProductVersion "${JVT_VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "JVT"
VIAddVersionKey /LANG=1033 "ProductVersion" "${JVT_VERSION}"
VIAddVersionKey /LANG=1033 "FileDescription" "JVT Windows Installer"
VIAddVersionKey /LANG=1033 "FileVersion" "${JVT_VERSION}"
VIAddVersionKey /LANG=1033 "CompanyName" "Janicxz"
VIAddVersionKey /LANG=1033 "OriginalFilename" "JVT-Windows-Setup.exe"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Janicxz"

!define JVT_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Janicxz.JVT"
!define JVT_ASSOC "Software\Classes\Applications\JVTWpf.exe"
!define JVT_VERB "Software\Classes\SystemFileAssociations\video\shell\JVT.Open"
!define MUI_ICON "JVT.ico"
!define MUI_UNICON "JVT.ico"
!define MUI_ABORTWARNING

InstallDir "$LOCALAPPDATA\Programs\JVT"
InstallDirRegKey HKCU "${JVT_KEY}" "InstallLocation"
SetCompressor /SOLID lzma
SetDateSave on
SetOverwrite on
ShowInstDetails show
ShowUninstDetails show

!include "MUI2.nsh"
!include "Sections.nsh"
!include "LogicLib.nsh"
!include "StrFunc.nsh"
${StrStr}
${UnStrStr}
!include "payload.nsh"

Var TargetPath
Var JvtStage
Var ValidationError
Var WasUpgrade
Var FolderOwner
Var StartOwner
Var DesktopOwner
Var SetupMutex

!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE JvtDirectoryLeave
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Launch JVT"
!define MUI_FINISHPAGE_RUN_FUNCTION JvtLaunch
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; Delete only one named file, never traverse directories or schedule deletion at restart.
!macro JvtDeleteIfPresent PATH ERRORLABEL
  ClearErrors
  IfFileExists "${PATH}" 0 +3
  Delete "${PATH}"
  IfErrors ${ERRORLABEL}
!macroend

!macro JvtProtectedTree PATH
  StrLen $2 "${PATH}"
  StrCpy $3 "$INSTDIR" $2
  ${If} $3 == "${PATH}"
    StrCpy $3 "$INSTDIR" 1 $2
    ${If} $3 == ""
    ${OrIf} $3 == "\"
      Goto unsafe
    ${EndIf}
  ${EndIf}
!macroend

!macro JvtCommonFunctions PREFIX
; Trace only when the GitHub Actions smoke harness explicitly opts in. Keep
; the filename fixed under the runner's temp directory, never a caller path.
Function ${PREFIX}JvtTraceFailure
  ReadEnvStr $0 "GITHUB_ACTIONS"
  StrCmp $0 "true" 0 done_trace
  ReadEnvStr $0 "JVT_INSTALLER_SMOKE_TRACE"
  StrCmp $0 "1" 0 done_trace
  ReadEnvStr $0 "RUNNER_TEMP"
  StrCpy $1 $0 2 1
  StrCmp $1 ":\" 0 done_trace
  StrCpy $1 "$0\jvt-nsis-lifecycle.log"
  Push $ValidationError
  Push $TargetPath
  Push $1
  StrCpy $TargetPath $1
  Call ${PREFIX}JvtCheckLinks
  Pop $1
  StrCpy $2 $ValidationError
  Pop $TargetPath
  Pop $ValidationError
  StrCmp $2 "" 0 done_trace
  ClearErrors
  FileOpen $0 "$1" a
  IfErrors done_trace
  FileWrite $0 "$ValidationError$\r$\n"
  FileWrite $0 "Stage: $JvtStage; target: $INSTDIR$\r$\n"
  FileClose $0
  done_trace:
FunctionEnd

Function ${PREFIX}JvtFail
  Call ${PREFIX}JvtTraceFailure
  DetailPrint "$ValidationError"
  MessageBox MB_OK|MB_ICONSTOP "$ValidationError" /SD IDOK
  SetErrorLevel 2
  Quit
FunctionEnd

Function ${PREFIX}JvtSingleOperation
  System::Call 'kernel32::SetLastError(i 0)'
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\Janicxz.JVT.Setup") p .r0 ?e'
  Pop $1
  StrCpy $SetupMutex $0
  ${If} $0 == 0
  ${OrIf} $1 == 183
    StrCpy $ValidationError "Another JVT installer or uninstaller is already running."
    Call ${PREFIX}JvtFail
  ${EndIf}
FunctionEnd

; Check the target file or folder and each of its ancestors. Installing through a
; symlink or junction could otherwise write outside the selected installation.
Function ${PREFIX}JvtCheckLinks
  StrCpy $ValidationError ""
  StrCpy $0 "$TargetPath"
  check:
    System::Call 'kernel32::GetFileAttributesW(w r0) i .r1'
    ${If} $1 != -1
      IntOp $1 $1 & 0x400
      ${If} $1 != 0
        StrCpy $ValidationError "Setup will not use a symbolic link or junction: $0"
        Return
      ${EndIf}
    ${EndIf}
    StrLen $1 $0
    IntCmp $1 3 done done +1
    ; NSIS's built-in GetFullPathName rejects a nonexistent leaf. Use the
    ; lexical Win32 call so a missing parent does not stop the ancestor walk.
    StrCpy $2 "$0\.."
    System::Call 'kernel32::GetFullPathNameW(w r2, i ${NSIS_MAX_STRLEN}, w .r1, p 0) i .r3'
    ${If} $3 == 0
    ${OrIf} $3 >= ${NSIS_MAX_STRLEN}
      StrCpy $ValidationError "Setup could not resolve an ancestor of $0."
      Return
    ${EndIf}
    StrCmp $1 $0 done
    StrCpy $0 $1
    Goto check
  done:
FunctionEnd

Function ${PREFIX}JvtValidateTarget
  StrCpy $ValidationError ""
  StrCpy $0 $INSTDIR 3
  StrCpy $1 $0 2 1
  StrCmp $1 ":\" 0 unsafe
  System::Call 'kernel32::GetDriveTypeW(w r0) i .r1'
  ${If} $1 != 2
  ${AndIf} $1 != 3
    Goto unsafe
  ${EndIf}
  ; The setup destination need not already exist. Win32 normalizes the
  ; path lexically; existence and reparse points are checked below.
  System::Call 'kernel32::GetFullPathNameW(w "$INSTDIR", i ${NSIS_MAX_STRLEN}, w .r1, p 0) i .r2'
  ${If} $2 == 0
  ${OrIf} $2 >= ${NSIS_MAX_STRLEN}
    Goto unsafe
  ${EndIf}
  StrCpy $INSTDIR $1
  StrLen $1 $INSTDIR
  IntCmp $1 3 unsafe unsafe +1
  IntOp $1 $1 + ${JVT_MAX_PAYLOAD_PATH}
  IntCmp $1 248 +1 +1 unsafe
  StrCmp $INSTDIR "$PROFILE" unsafe
  StrCmp $INSTDIR "$DESKTOP" unsafe
  StrCmp $INSTDIR "$DOCUMENTS" unsafe
  StrCmp $INSTDIR "$LOCALAPPDATA" unsafe
  StrCmp $INSTDIR "$LOCALAPPDATA\Programs" unsafe
  StrCmp $INSTDIR "$APPDATA" unsafe
  !insertmacro JvtProtectedTree "$WINDIR"
  !insertmacro JvtProtectedTree "$PROGRAMFILES32"
  !insertmacro JvtProtectedTree "$PROGRAMFILES64"
  !insertmacro JvtProtectedTree "$LOCALAPPDATA\JVT"
  !insertmacro JvtProtectedTree "$SMPROGRAMS"
  StrCpy $TargetPath "$INSTDIR"
  Call ${PREFIX}JvtCheckLinks
  ${If} $ValidationError == ""
    System::Call 'kernel32::GetFileAttributesW(w "$INSTDIR") i .r0'
    ${If} $0 != -1
      IntOp $0 $0 & 0x10
      StrCmp $0 0 unsafe
    ${EndIf}
  ${EndIf}
  Return
  unsafe:
    StrCpy $ValidationError "Choose a dedicated JVT folder on a local drive. Do not select a drive root, system folder, or the JVT data folder."
FunctionEnd

Function ${PREFIX}JvtRequireClosed
  nsExec::ExecToStack /TIMEOUT=15000 '"$SYSDIR\tasklist.exe" /NH /FI "IMAGENAME eq JVTWpf.exe"'
  Pop $0
  Pop $1
  ${If} $0 != 0
    StrCpy $ValidationError "Setup could not verify that JVT is closed. Close JVT and try again."
    Call ${PREFIX}JvtFail
  ${EndIf}
  !if "${PREFIX}" == "un."
    ${UnStrStr} $0 $1 "JVTWpf.exe"
  !else
    ${StrStr} $0 $1 "JVTWpf.exe"
  !endif
  ${If} $0 != ""
    StrCpy $ValidationError "Close all JVT windows before installing or uninstalling."
    Call ${PREFIX}JvtFail
  ${EndIf}
FunctionEnd

; Fail before changing anything when (for example) a loaded DLL is locked. The
; subsequent Delete + File sequence unlinks first rather than overwriting hard links.
Function ${PREFIX}JvtProbeFile
  Call ${PREFIX}JvtCheckLinks
  ${If} $ValidationError != ""
    Call ${PREFIX}JvtFail
  ${EndIf}
  System::Call 'kernel32::GetFileAttributesW(w "$TargetPath") i .r0'
  ${If} $0 == -1
    Return
  ${EndIf}
  IntOp $0 $0 & 0x10
  ${If} $0 == 0
    System::Call 'kernel32::CreateFileW(w "$TargetPath", i 0x10000, i 0, p 0, i 3, i 0x80, p 0) p .r0'
    ${If} $0 != -1
      System::Call 'kernel32::CloseHandle(p r0)'
      Return
    ${EndIf}
  ${EndIf}
  StrCpy $ValidationError "The installer cannot replace or remove this file. Close JVT and try again: $TargetPath"
  Call ${PREFIX}JvtFail
FunctionEnd
!macroend

!insertmacro JvtCommonFunctions ""
!insertmacro JvtCommonFunctions "un."

; For a new installation allow only an empty folder. For upgrades require both
; the registered exact path and the installer ownership marker.
Function JvtCheckChosenDirectory
  StrCpy $WasUpgrade 0
  Call JvtValidateTarget
  ${If} $ValidationError != ""
    Return
  ${EndIf}
  IfFileExists "$INSTDIR\JVT.portable" portable 0
  ReadRegStr $0 HKCU "${JVT_KEY}" "InstallLocation"
  ${If} $0 != ""
    ${If} $0 != "$INSTDIR"
      StrCpy $ValidationError "JVT is already installed in $0. Use that folder to upgrade, or uninstall it before using another folder."
      Return
    ${EndIf}
    IfFileExists "$INSTDIR\JVT.install" relative_upgrade 0
    ClearErrors
    ; A stale registration alone must not grant ownership of a different folder.
  ${EndIf}
  ClearErrors
  FindFirst $0 $1 "$INSTDIR\*"
  IfErrors missing
  check_entries:
    ${If} $1 != "."
    ${AndIf} $1 != ".."
    ${AndIf} $1 != ""
      FindClose $0
      StrCpy $ValidationError "This folder is not empty. Choose a new or empty JVT installation folder."
      Return
    ${EndIf}
    FindNext $0 $1
    IfErrors empty
    Goto check_entries
  empty:
    FindClose $0
  missing:
    ClearErrors
    Return
  relative_upgrade:
    StrCpy $WasUpgrade 1
    Return
  portable:
    StrCpy $ValidationError "This is a portable JVT folder. Choose a separate folder so it stays untouched."
FunctionEnd

Function JvtDirectoryLeave
  Call JvtCheckChosenDirectory
  ${If} $ValidationError != ""
    MessageBox MB_OK|MB_ICONEXCLAMATION "$ValidationError"
    Abort
  ${EndIf}
FunctionEnd

Function JvtLaunch
  SetOutPath "$INSTDIR"
  Exec '"$INSTDIR\JVTWpf.exe"'
FunctionEnd

Section "JVT (required)" CoreSection
  SectionIn RO
  StrCpy $JvtStage "Validate install folder"
  Call JvtCheckChosenDirectory
  ${If} $ValidationError != ""
    Call JvtFail
  ${EndIf}
  StrCpy $JvtStage "Check running instances"
  Call JvtRequireClosed
  StrCpy $FolderOwner 0
  ${If} $WasUpgrade == 1
    ReadRegDWORD $FolderOwner HKCU "${JVT_KEY}" "FolderOwned"
  ${Else}
    System::Call 'kernel32::GetFileAttributesW(w "$INSTDIR") i .r0'
    ${If} $0 == -1
      StrCpy $FolderOwner 1
    ${EndIf}
  ${EndIf}
  StrCpy $JvtStage "Check install payload"
  !insertmacro JvtInspectPayload ""
  StrCpy $TargetPath "$INSTDIR\JVT.install"
  Call JvtProbeFile
  StrCpy $TargetPath "$INSTDIR\Uninstall.exe"
  Call JvtProbeFile

  StrCpy $JvtStage "Install files and registry entries"
  ClearErrors
  !insertmacro JvtInstallPayload
  ClearErrors
  SetOutPath "$INSTDIR"
  IfErrors jvt_install_io
  !insertmacro JvtDeleteIfPresent "$INSTDIR\Uninstall.exe" jvt_install_io
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  IfErrors jvt_install_io
  !insertmacro JvtDeleteIfPresent "$INSTDIR\JVT.install" jvt_install_io
  FileOpen $0 "$INSTDIR\JVT.install" w
  IfErrors jvt_install_io
  FileWrite $0 "JVT installed via NSIS ${JVT_VERSION}$\r$\n"
  FileClose $0
  IfErrors jvt_install_io

  ; Do not replace a shortcut another program or the user already put here.
  StrCpy $StartOwner 0
  ${If} $WasUpgrade == 1
    ReadRegDWORD $StartOwner HKCU "${JVT_KEY}" "StartShortcut"
  ${EndIf}
  StrCpy $TargetPath "$SMPROGRAMS\JVT\JVT.lnk"
  Call JvtCheckLinks
  ${If} $ValidationError == ""
    ${If} $StartOwner == 1
      Delete "$TargetPath"
    ${EndIf}
    IfFileExists "$TargetPath" no_start_shortcut 0
    ClearErrors
    CreateDirectory "$SMPROGRAMS\JVT"
    CreateShortCut "$TargetPath" "$INSTDIR\JVTWpf.exe" "" "$INSTDIR\JVTWpf.exe" 0 SW_SHOWNORMAL "" "JVT Video Editor"
    IfErrors no_start_shortcut
    StrCpy $StartOwner 1
    Goto record_install
  ${EndIf}
  no_start_shortcut:
    StrCpy $StartOwner 0
    DetailPrint "Start menu shortcut was skipped to preserve an existing or redirected entry."
  record_install:
    ClearErrors
    WriteRegStr HKCU "${JVT_KEY}" "DisplayName" "JVT"
    WriteRegStr HKCU "${JVT_KEY}" "DisplayVersion" "${JVT_VERSION}"
    WriteRegStr HKCU "${JVT_KEY}" "Publisher" "Janicxz"
    WriteRegStr HKCU "${JVT_KEY}" "URLInfoAbout" "https://janicxz.github.io/JVT/"
    WriteRegStr HKCU "${JVT_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${JVT_KEY}" "DisplayIcon" '"$INSTDIR\JVTWpf.exe",0'
    WriteRegStr HKCU "${JVT_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${JVT_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKCU "${JVT_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${JVT_KEY}" "NoRepair" 1
    WriteRegDWORD HKCU "${JVT_KEY}" "StartShortcut" $StartOwner
    WriteRegDWORD HKCU "${JVT_KEY}" "FolderOwned" $FolderOwner
    IfErrors jvt_install_io
    Goto jvt_install_done
  jvt_install_io:
    StrCpy $ValidationError "Setup could not write the application files or registration. Close JVT and check the folder permissions before trying again."
    Call JvtFail
  jvt_install_done:
SectionEnd

Section /o "Desktop shortcut" DesktopSection
  StrCpy $TargetPath "$DESKTOP\JVT.lnk"
  Call JvtCheckLinks
  ${If} $ValidationError != ""
    Goto no_desktop_shortcut
  ${EndIf}
  StrCpy $DesktopOwner 0
  ${If} $WasUpgrade == 1
    ReadRegDWORD $DesktopOwner HKCU "${JVT_KEY}" "DesktopShortcut"
  ${EndIf}
  ${If} $DesktopOwner == 1
    Delete "$TargetPath"
  ${EndIf}
  IfFileExists "$TargetPath" no_desktop_shortcut 0
  SetOutPath "$INSTDIR"
  ClearErrors
  CreateShortCut "$TargetPath" "$INSTDIR\JVTWpf.exe" "" "$INSTDIR\JVTWpf.exe" 0 SW_SHOWNORMAL "" "JVT Video Editor"
  IfErrors no_desktop_shortcut
  WriteRegDWORD HKCU "${JVT_KEY}" "DesktopShortcut" 1
  Goto desktop_done
  no_desktop_shortcut:
    WriteRegDWORD HKCU "${JVT_KEY}" "DesktopShortcut" 0
    DetailPrint "Desktop shortcut was skipped to preserve an existing or redirected entry."
  desktop_done:
SectionEnd

Section -Finish
  ${IfNot} ${SectionIsSelected} ${DesktopSection}
    StrCpy $DesktopOwner 0
    ${If} $WasUpgrade == 1
      ReadRegDWORD $DesktopOwner HKCU "${JVT_KEY}" "DesktopShortcut"
    ${EndIf}
    ${If} $DesktopOwner == 1
      StrCpy $TargetPath "$DESKTOP\JVT.lnk"
      Call JvtCheckLinks
      ${If} $ValidationError == ""
        Delete "$TargetPath"
      ${EndIf}
    ${EndIf}
    WriteRegDWORD HKCU "${JVT_KEY}" "DesktopShortcut" 0
  ${EndIf}
  SetErrorLevel 0
SectionEnd

Function .onInit
  StrCpy $JvtStage "Check native processor architecture"
  SetShellVarContext current
  SetRegView 64
  ; The setup bootstrap is x86, but its actual application payload is AMD64.
  System::Alloc 64
  Pop $1
  System::Call 'kernel32::GetNativeSystemInfo(p r1)'
  System::Call '*$1(i .r0)'
  System::Free $1
  IntOp $0 $0 & 0xffff
  ${If} $0 != 9
    StrCpy $ValidationError "This JVT package requires x64 Windows."
    Call JvtFail
  ${EndIf}
  StrCpy $JvtStage "Lock install operation"
  Call JvtSingleOperation
  ReadRegDWORD $0 HKCU "${JVT_KEY}" "DesktopShortcut"
  ${If} $0 == 1
    !insertmacro SelectSection ${DesktopSection}
  ${EndIf}
FunctionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  StrCpy $JvtStage "Lock uninstall operation"
  Call un.JvtSingleOperation
  StrCpy $JvtStage "Validate uninstall folder"
  Call un.JvtValidateTarget
  ${If} $ValidationError != ""
    Call un.JvtFail
  ${EndIf}
  ReadRegStr $0 HKCU "${JVT_KEY}" "InstallLocation"
  StrCmp $0 "$INSTDIR" +3
  StrCpy $ValidationError "This uninstaller is not running from the registered JVT folder. Nothing was removed."
  Call un.JvtFail
  IfFileExists "$INSTDIR\JVT.install" +3
  StrCpy $ValidationError "The JVT installation marker is missing. Nothing was removed."
  Call un.JvtFail
  IfFileExists "$INSTDIR\JVT.portable" 0 +3
  StrCpy $ValidationError "This folder is marked portable. Nothing was removed."
  Call un.JvtFail
FunctionEnd

Section "Uninstall"
  StrCpy $JvtStage "Check running instances"
  Call un.JvtRequireClosed
  StrCpy $JvtStage "Check uninstall payload"
  !insertmacro JvtInspectPayload "un."
  StrCpy $TargetPath "$INSTDIR\JVT.install"
  Call un.JvtProbeFile
  StrCpy $TargetPath "$INSTDIR\Uninstall.exe"
  Call un.JvtProbeFile

  StrCpy $JvtStage "Remove files and registry entries"
  SetOutPath "$TEMP"
  !insertmacro JvtUninstallPayload

  ReadRegDWORD $StartOwner HKCU "${JVT_KEY}" "StartShortcut"
  ${If} $StartOwner == 1
    StrCpy $TargetPath "$SMPROGRAMS\JVT\JVT.lnk"
    Call un.JvtCheckLinks
    ${If} $ValidationError == ""
      Delete "$TargetPath"
      RMDir "$SMPROGRAMS\JVT"
    ${EndIf}
  ${EndIf}
  ReadRegDWORD $DesktopOwner HKCU "${JVT_KEY}" "DesktopShortcut"
  ${If} $DesktopOwner == 1
    StrCpy $TargetPath "$DESKTOP\JVT.lnk"
    Call un.JvtCheckLinks
    ${If} $ValidationError == ""
      Delete "$TargetPath"
    ${EndIf}
  ${EndIf}
  ReadRegStr $0 HKCU "${JVT_ASSOC}" "JVT.PortableOwner"
  ${If} $0 == "$INSTDIR\JVTWpf.exe"
    DeleteRegKey HKCU "${JVT_ASSOC}"
  ${EndIf}
  ReadRegStr $0 HKCU "${JVT_VERB}" "JVT.PortableOwner"
  ${If} $0 == "$INSTDIR\JVTWpf.exe"
    DeleteRegKey HKCU "${JVT_VERB}"
  ${EndIf}
  System::Call 'shell32::SHChangeNotify(l 0x08000000, i 0, p 0, p 0)'
  !insertmacro JvtDeleteIfPresent "$INSTDIR\JVT.install" jvt_uninstall_io
  !insertmacro JvtDeleteIfPresent "$INSTDIR\Uninstall.exe" jvt_uninstall_io
  ReadRegDWORD $FolderOwner HKCU "${JVT_KEY}" "FolderOwned"
  DeleteRegKey HKCU "${JVT_KEY}"
  ${If} $FolderOwner == 1
    RMDir "$INSTDIR"
  ${EndIf}
  SetErrorLevel 0
  Goto jvt_uninstall_done
  jvt_uninstall_io:
    StrCpy $ValidationError "Some JVT application files could not be removed. Close JVT and run uninstallation again."
    Call un.JvtFail
  jvt_uninstall_done:
SectionEnd

LangString CoreDescription ${LANG_ENGLISH} "Installs the JVT video editor for your Windows account."
LangString DesktopDescription ${LANG_ENGLISH} "Adds a JVT shortcut to your desktop."
!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${CoreSection} $(CoreDescription)
  !insertmacro MUI_DESCRIPTION_TEXT ${DesktopSection} $(DesktopDescription)
!insertmacro MUI_FUNCTION_DESCRIPTION_END

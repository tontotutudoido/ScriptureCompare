; Compile only. The build script deliberately never uses makensis /LAUNCH.
Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 32
CRCCheck on
ShowInstDetails show
ShowUninstDetails show

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "WinVer.nsh"
!include "x64.nsh"

!ifndef PAYLOAD_FILE_LIST
  !error "Use installer/build_installer.py to supply the checked payload manifest."
!endif
!ifndef OUTPUT_SETUP
  !error "OUTPUT_SETUP is required."
!endif
!ifndef PRODUCT_VERSION
  !error "PRODUCT_VERSION is required."
!endif
!ifndef PRODUCT_FILE_VERSION
  !error "PRODUCT_FILE_VERSION is required."
!endif
!include "${PAYLOAD_FILE_LIST}"

!define PRODUCT_NAME "ScriptureCompare"
!define PRODUCT_ID "ScriptureCompare.1F5B7F36-7C54-4E87-9EA4-2856FD428A62"
!define PRODUCT_KEY "Software\ScriptureCompare\Stable"
!define MARKER_FILE ".scripturecompare-install"
!define START_MENU_FOLDER "ScriptureCompare"
!define SHORTCUT_NAME "ScriptureCompare"
!define DEFAULT_INSTALL_DIRECTORY "$LOCALAPPDATA\Programs\ScriptureCompare"
!define APP_ARGUMENTS ""
!ifdef ACCEPTANCE_BUILD
  ; Explicitly opt in when compiling an isolated acceptance package. Stable
  ; registration, program files, shortcuts and application data stay separate.
  !undef PRODUCT_NAME
  !undef PRODUCT_ID
  !undef PRODUCT_KEY
  !undef MARKER_FILE
  !undef START_MENU_FOLDER
  !undef SHORTCUT_NAME
  !undef DEFAULT_INSTALL_DIRECTORY
  !undef APP_ARGUMENTS
  !define PRODUCT_NAME "ScriptureCompare Acceptance"
  !define PRODUCT_ID "ScriptureCompare.Acceptance.7826AE1C-E433-4ED1-AE1E-C2DA799A144B"
  !define PRODUCT_KEY "Software\ScriptureCompare\Acceptance"
  !define MARKER_FILE ".scripturecompare-acceptance-install"
  !define START_MENU_FOLDER "ScriptureCompare Acceptance"
  !define SHORTCUT_NAME "ScriptureCompare Acceptance"
  !define DEFAULT_INSTALL_DIRECTORY "$LOCALAPPDATA\Programs\ScriptureCompare-Acceptance"
  !define APP_ARGUMENTS '--profile-directory "$LOCALAPPDATA\ScriptureCompare-Acceptance"'
  !ifdef STRUCTURED_ACCEPTANCE_BUILD
    !undef PRODUCT_NAME
    !undef PRODUCT_ID
    !undef PRODUCT_KEY
    !undef MARKER_FILE
    !undef START_MENU_FOLDER
    !undef SHORTCUT_NAME
    !undef DEFAULT_INSTALL_DIRECTORY
    !undef APP_ARGUMENTS
    !define PRODUCT_NAME "圣经投影（测试版）"
    !define PRODUCT_ID "ScriptureCompare.Acceptance.Layout.9F5CC7C0-DC36-47A0-80E1-A58A609C04DF"
    !define PRODUCT_KEY "Software\ScriptureCompare\Acceptance-Layout"
    !define MARKER_FILE ".scripturecompare-layout-acceptance-install"
    !define START_MENU_FOLDER "圣经投影（测试版）"
    !define SHORTCUT_NAME "圣经投影（测试版）"
    !define DEFAULT_INSTALL_DIRECTORY "$LOCALAPPDATA\Programs\ScriptureCompare-Acceptance-Layout"
    !define APP_ARGUMENTS '--profile-directory "$LOCALAPPDATA\ScriptureCompare-Acceptance-Layout"'
  !endif
!endif
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${PRODUCT_ID}"

Name "${PRODUCT_NAME} ${PRODUCT_VERSION}"
OutFile "${OUTPUT_SETUP}"
InstallDir "${DEFAULT_INSTALL_DIRECTORY}"
InstallDirRegKey HKCU "${PRODUCT_KEY}" "InstallDirectory"
VIProductVersion "${PRODUCT_FILE_VERSION}"
VIAddVersionKey /LANG=1033 "ProductName" "${PRODUCT_NAME}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${PRODUCT_VERSION}"
VIAddVersionKey /LANG=1033 "FileDescription" "ScriptureCompare Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${PRODUCT_FILE_VERSION}"
; The author has not supplied a legal copyright name.
VIAddVersionKey /LANG=1033 "LegalCopyright" ""

Var MarkerHandle
Var MarkerText
Var EnumHandle
Var EnumEntry
Var InstallPathLength
Var InstalledComponent
Var RegisteredDirectory
Var RegisteredCandidate
!ifdef ACCEPTANCE_BUILD
  Var StableDirectory
!endif

!define MUI_ABORTWARNING
!define MUI_LANGDLL_ALLLANGUAGES
!define MUI_LANGDLL_REGISTRY_ROOT "HKCU"
!define MUI_LANGDLL_REGISTRY_KEY "${PRODUCT_KEY}"
!define MUI_LANGDLL_REGISTRY_VALUENAME "InstallerLanguage"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE ValidateInstallDirectory
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
; No finish-page Run setting: installing must never start a second church session.
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "$(KeepUserData)"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH

!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Arabic"
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "French"
!insertmacro MUI_LANGUAGE "Russian"
!insertmacro MUI_LANGUAGE "Spanish"
!insertmacro MUI_LANGUAGE "Japanese"
!insertmacro MUI_LANGUAGE "Korean"
!include "InstallerLanguages.nsh"

Function .onInit
  SetShellVarContext current
  !insertmacro MUI_LANGDLL_DISPLAY
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "$(UnsupportedWindows)"
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastBuild} 19041
    MessageBox MB_OK|MB_ICONSTOP "$(UnsupportedWindows)"
    Abort
  ${EndIf}
  SetRegView 64
  Call ReadRegisteredDirectory
  StrCmp $RegisteredDirectory "" init_directory_ready
  StrCpy $INSTDIR $RegisteredDirectory
init_directory_ready:
FunctionEnd

Function ReadRegisteredDirectory
  StrCpy $RegisteredDirectory ""
  ReadRegStr $RegisteredCandidate HKCU "${PRODUCT_KEY}" "InstallDirectory"
  StrCmp $RegisteredCandidate "" registered_directory_done
  GetFullPathName $RegisteredCandidate "$RegisteredCandidate"
  ClearErrors
  FileOpen $MarkerHandle "$RegisteredCandidate\${MARKER_FILE}" r
  IfErrors registered_directory_done
  FileRead $MarkerHandle $MarkerText
  FileClose $MarkerHandle
  StrCmp $MarkerText "${PRODUCT_ID}$\r$\n" 0 registered_directory_done
  StrCpy $RegisteredDirectory $RegisteredCandidate
registered_directory_done:
FunctionEnd

!ifdef ACCEPTANCE_BUILD
Function ValidateAcceptanceDirectory
  ; Even if a Stable directory is missing or empty, an acceptance setup must
  ; not register over its configured destination. Reading this key never writes it.
  ReadRegStr $StableDirectory HKCU "Software\ScriptureCompare\Stable" "InstallDirectory"
  StrCmp $StableDirectory "" acceptance_check_stable_marker
  GetFullPathName $StableDirectory "$StableDirectory\"
  StrCpy $InstallPathLength $StableDirectory 1 -1
  StrCmp $InstallPathLength "\" 0 acceptance_stable_path_normalized
  StrCpy $StableDirectory $StableDirectory -1
acceptance_stable_path_normalized:
  StrCmp $INSTDIR $StableDirectory acceptance_reject_stable
acceptance_check_stable_marker:
  IfFileExists "$INSTDIR\.scripturecompare-install" acceptance_reject_stable acceptance_directory_done
acceptance_reject_stable:
  MessageBox MB_OK|MB_ICONSTOP "$(ChooseInstallFolder)"
  Abort
acceptance_directory_done:
FunctionEnd
!endif

; A stable installation can update its own marked directory only. It may not
; overwrite an existing application, arbitrary nonempty folder or a drive root.
Function ValidateInstallDirectory
  ; NSIS treats a missing final path component as a missing file unless the
  ; input ends in a directory separator. Only trim a separator actually returned.
  GetFullPathName $INSTDIR "$INSTDIR\"
  StrCpy $InstallPathLength $INSTDIR 1 -1
  StrCmp $InstallPathLength "\" 0 install_path_normalized
  StrCpy $INSTDIR $INSTDIR -1
install_path_normalized:
!ifdef ACCEPTANCE_BUILD
  Call ValidateAcceptanceDirectory
!endif
  Call ReadRegisteredDirectory
  StrCmp $RegisteredDirectory "" check_chosen_directory
  StrCmp $RegisteredDirectory $INSTDIR check_chosen_directory
  MessageBox MB_OK|MB_ICONSTOP "$(RegisteredElsewhere)$\r$\n$\r$\n$RegisteredDirectory"
  Abort
check_chosen_directory:
  StrLen $InstallPathLength $INSTDIR
  ${If} $InstallPathLength <= 3
    MessageBox MB_OK|MB_ICONSTOP "$(ChooseInstallFolder)"
    Abort
  ${EndIf}
  IfFileExists "$INSTDIR\${MARKER_FILE}" own_marker no_marker
own_marker:
  ClearErrors
  FileOpen $MarkerHandle "$INSTDIR\${MARKER_FILE}" r
  IfErrors invalid_marker
  FileRead $MarkerHandle $MarkerText
  FileClose $MarkerHandle
  StrCmp $MarkerText "${PRODUCT_ID}$\r$\n" directory_ok invalid_marker
invalid_marker:
  MessageBox MB_OK|MB_ICONSTOP "$(ChooseInstallFolder)"
  Abort
no_marker:
  FindFirst $EnumHandle $EnumEntry "$INSTDIR\*"
check_entry:
  StrCmp $EnumEntry "" empty_directory
  StrCmp $EnumEntry "." next_entry
  StrCmp $EnumEntry ".." next_entry
  FindClose $EnumHandle
  MessageBox MB_OK|MB_ICONSTOP "$(ChooseInstallFolder)"
  Abort
next_entry:
  FindNext $EnumHandle $EnumEntry
  Goto check_entry
empty_directory:
  FindClose $EnumHandle
directory_ok:
FunctionEnd

Section "$(CoreSection)" SEC_CORE
  SectionIn RO
  SetShellVarContext current
  SetRegView 64
  Call ValidateInstallDirectory
  SetOutPath "$INSTDIR"
  ClearErrors
  FileOpen $MarkerHandle "$INSTDIR\${MARKER_FILE}" w
  IfErrors marker_write_failed
  FileWrite $MarkerHandle "${PRODUCT_ID}$\r$\n"
  FileClose $MarkerHandle
  WriteRegDWORD HKCU "${PRODUCT_KEY}" "InstalledCore" 1
  !insertmacro INSTALL_CORE_FILES
  Goto marker_written
marker_write_failed:
  MessageBox MB_OK|MB_ICONSTOP "$(CannotWriteDirectory)"
  Abort
marker_written:
  ; Missing/removed old directories may leave registry flags behind. A fresh
  ; registration must not claim components that were not selected for this folder.
  ; A reinstall of the same valid directory keeps its existing component ownership.
  ${If} $RegisteredDirectory == ""
    DeleteRegValue HKCU "${PRODUCT_KEY}" "InstalledSword"
    DeleteRegValue HKCU "${PRODUCT_KEY}" "InstalledGuides"
    DeleteRegValue HKCU "${PRODUCT_KEY}" "InstalledDesktop"
  ${EndIf}
SectionEnd

Section "$(SwordSection)" SEC_SWORD
  WriteRegDWORD HKCU "${PRODUCT_KEY}" "InstalledSword" 1
  !insertmacro INSTALL_SWORD_FILES
SectionEnd

Section "$(BibleSection)" SEC_BIBLE
  ; Users may have replaced the sample ZIP with their own download. Updating the
  ; program must never replace an existing Bible file, even with the same name.
  SetOverwrite off
  !insertmacro INSTALL_BIBLE_FILES
  SetOverwrite on
SectionEnd

Section "$(GuidesSection)" SEC_GUIDES
  WriteRegDWORD HKCU "${PRODUCT_KEY}" "InstalledGuides" 1
  !insertmacro INSTALL_GUIDES_FILES
SectionEnd

; Selected by default; deliberately not read-only so users can uncheck it.
Section "$(DesktopSection)" SEC_DESKTOP
  SetOutPath "$INSTDIR\app"
  CreateShortCut "$DESKTOP\${SHORTCUT_NAME}.lnk" "$INSTDIR\app\ScriptureCompare.exe" '${APP_ARGUMENTS}'
  WriteRegDWORD HKCU "${PRODUCT_KEY}" "InstalledDesktop" 1
SectionEnd

Section -Registration
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\${START_MENU_FOLDER}"
  SetOutPath "$INSTDIR\app"
  CreateShortCut "$SMPROGRAMS\${START_MENU_FOLDER}\${SHORTCUT_NAME}.lnk" "$INSTDIR\app\ScriptureCompare.exe" '${APP_ARGUMENTS}'
  SetOutPath "$INSTDIR"
  CreateShortCut "$SMPROGRAMS\${START_MENU_FOLDER}\Uninstall ${SHORTCUT_NAME}.lnk" "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${PRODUCT_KEY}" "InstallDirectory" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "${PRODUCT_NAME} ${PRODUCT_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${PRODUCT_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\app\ScriptureCompare.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
SectionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  !insertmacro MUI_UNGETLANGUAGE
  ClearErrors
  FileOpen $MarkerHandle "$INSTDIR\${MARKER_FILE}" r
  IfErrors un_marker_invalid
  FileRead $MarkerHandle $MarkerText
  FileClose $MarkerHandle
  StrCmp $MarkerText "${PRODUCT_ID}$\r$\n" un_marker_ok un_marker_invalid
un_marker_invalid:
  MessageBox MB_OK|MB_ICONSTOP "$(MissingInstallMarker)"
  Abort
un_marker_ok:
  ; Component flags and shortcuts are per user, so only the registered directory
  ; may uninstall them. An orphan/copy with a marker fails closed without writes.
  GetFullPathName $INSTDIR "$INSTDIR"
  ReadRegStr $RegisteredCandidate HKCU "${PRODUCT_KEY}" "InstallDirectory"
  StrCmp $RegisteredCandidate "" un_registration_invalid
  GetFullPathName $RegisteredCandidate "$RegisteredCandidate"
  StrCmp $RegisteredCandidate $INSTDIR un_registration_ok
un_registration_invalid:
  MessageBox MB_OK|MB_ICONSTOP "$(UninstallRegistrationMismatch)$\r$\n$\r$\n$INSTDIR"
  Abort
un_registration_ok:
FunctionEnd

Function un.RemoveDirectoryIfEmpty
  ; Keep the ownership marker beside retained Bible/user files. A later stable
  ; setup can then safely recognize this same directory without replacing data.
  StrCpy $EnumEntry ""
  FindFirst $EnumHandle $EnumEntry "$INSTDIR\*"
un_check_entry:
  StrCmp $EnumEntry "" un_empty_directory
  StrCmp $EnumEntry "." un_next_entry
  StrCmp $EnumEntry ".." un_next_entry
  StrCmp $EnumEntry "${MARKER_FILE}" un_next_entry
  FindClose $EnumHandle
  Return
un_next_entry:
  FindNext $EnumHandle $EnumEntry
  Goto un_check_entry
un_empty_directory:
  FindClose $EnumHandle
  Delete "$INSTDIR\${MARKER_FILE}"
  RMDir "$INSTDIR"
FunctionEnd

Section "Uninstall"
  ; Exact, generated file paths only. Unknown user files and all user data roots
  ; are intentionally outside this list; directories are removed only if empty.
  !insertmacro UNINSTALL_CORE_FILES
  ReadRegDWORD $InstalledComponent HKCU "${PRODUCT_KEY}" "InstalledSword"
  ${If} $InstalledComponent == 1
    !insertmacro UNINSTALL_SWORD_FILES
  ${EndIf}
  ReadRegDWORD $InstalledComponent HKCU "${PRODUCT_KEY}" "InstalledGuides"
  ${If} $InstalledComponent == 1
    !insertmacro UNINSTALL_GUIDES_FILES
  ${EndIf}
  ; The optional sample Bible is data, so even that original ZIP is retained.
  Delete "$INSTDIR\install-manifest.json"
  Delete "$INSTDIR\Uninstall.exe"
  ReadRegDWORD $InstalledComponent HKCU "${PRODUCT_KEY}" "InstalledDesktop"
  ${If} $InstalledComponent == 1
    Delete "$DESKTOP\${SHORTCUT_NAME}.lnk"
  ${EndIf}
  Delete "$SMPROGRAMS\${START_MENU_FOLDER}\${SHORTCUT_NAME}.lnk"
  Delete "$SMPROGRAMS\${START_MENU_FOLDER}\Uninstall ${SHORTCUT_NAME}.lnk"
  RMDir "$SMPROGRAMS\${START_MENU_FOLDER}"
  Call un.RemoveDirectoryIfEmpty
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  DeleteRegKey HKCU "${PRODUCT_KEY}"
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_CORE} "$(CoreDescription)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_SWORD} "$(SwordDescription)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_BIBLE} "$(BibleDescription)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_GUIDES} "$(GuidesDescription)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_DESKTOP} "$(DesktopDescription)"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

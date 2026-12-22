Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma

!include "MUI2.nsh"
!include "x64.nsh"
!define APP "SDK Manager for Android"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\SdkManagerForAndroid"
!define MUI_ICON "..\SdkManagerForAndroid\Assets\app-icon.ico"
!define MUI_UNICON "${MUI_ICON}"

Name "${APP}"
OutFile "..\artifacts\SDK-Manager-for-Android-v${VERSION}-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\SdkManagerForAndroid"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "${APP} Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Copyright 2026 Michał Zembroń"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP}.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Launch ${APP}"
; Use the second finish-page checkbox for the optional shortcut.
!define MUI_FINISHPAGE_SHOWREADME
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Create a desktop shortcut"
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION CreateDesktopShortcut
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "This application requires 64-bit Windows."
    Abort
  ${EndIf}
FunctionEnd

Function CreateDesktopShortcut
  ; Leave existing shortcuts alone, including those created by the user.
  IfFileExists "$DESKTOP\${APP}.lnk" done
  ClearErrors
  CreateShortcut "$DESKTOP\${APP}.lnk" "$INSTDIR\${APP}.exe"
  ${If} ${Errors}
    MessageBox MB_ICONEXCLAMATION "Could not create the desktop shortcut. You can still open ${APP} from the Start menu."
  ${Else}
    WriteRegDWORD HKCU "${KEY}" "DesktopShortcut" 1
  ${EndIf}
  done:
FunctionEnd

Section "Install"
  SetOutPath "$INSTDIR"
  File "..\publish\${APP}.exe"
  File "..\LICENSE"
  File "..\artifacts\THIRD-PARTY-NOTICES.txt"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\${APP}"
  CreateShortcut "$SMPROGRAMS\${APP}\${APP}.lnk" "$INSTDIR\${APP}.exe"
  WriteRegStr HKCU "${KEY}" "DisplayName" "${APP}"
  WriteRegStr HKCU "${KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\${APP}.exe"
  WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${KEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  Delete "$INSTDIR\${APP}.exe"
  IfFileExists "$INSTDIR\${APP}.exe" 0 +3
    MessageBox MB_ICONSTOP "Close the application before uninstalling." /SD IDOK
    Abort
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\THIRD-PARTY-NOTICES.txt"
  Delete "$INSTDIR\Uninstall.exe"
  Delete "$SMPROGRAMS\${APP}\${APP}.lnk"
  RMDir "$SMPROGRAMS\${APP}"
  ReadRegDWORD $0 HKCU "${KEY}" "DesktopShortcut"
  ${If} $0 == 1
    Delete "$DESKTOP\${APP}.lnk"
  ${EndIf}
  DeleteRegKey HKCU "${KEY}"
  RMDir "$INSTDIR"
SectionEnd

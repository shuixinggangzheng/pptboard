; Backup NSIS script (unused; primary installer is Setup.cs)
!define PRODUCT_NAME "PPTBoard"
!define PRODUCT_VERSION "1.0.0"
!define PRODUCT_PUBLISHER "PPTBoard Contributors"

Name "${PRODUCT_NAME} ${PRODUCT_VERSION}"
OutFile "..\artifacts\PPTBoard-${PRODUCT_VERSION}-setup.exe"
InstallDir "$LOCALAPPDATA\PPTBoard"
RequestExecutionLevel user
VIProductVersion "1.0.0.0"
VIAddVersionKey "ProductName" "${PRODUCT_NAME}"
VIAddVersionKey "ProductVersion" "${PRODUCT_VERSION}"
VIAddVersionKey "FileVersion" "${PRODUCT_VERSION}"

Section "Main"
  SetOutPath "$INSTDIR"
  File /r "..\artifacts\PPTBoard\*.*"
  WriteRegStr HKCU "Software\PPTBoard" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\PPTBoard" "Version" "${PRODUCT_VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "PPTBoardWatcher" '"$INSTDIR\PPTBoardWatcher.exe"'
  WriteUninstaller "$INSTDIR\uninstall.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard" "DisplayName" "${PRODUCT_NAME}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard" "DisplayVersion" "${PRODUCT_VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard" "UninstallString" '"$INSTDIR\uninstall.exe"'
  Exec '"$INSTDIR\PPTBoardWatcher.exe"'
SectionEnd

Section "Uninstall"
  ExecWait 'taskkill /F /IM PPTBoardWatcher.exe /IM PPTBoard.exe'
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "PPTBoardWatcher"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard"
  DeleteRegKey HKCU "Software\PPTBoard"
  RMDir /r "$INSTDIR"
SectionEnd

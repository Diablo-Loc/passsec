@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "WPF=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF"

if not exist "%~dp0app.ico" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make_icon.ps1"
)

"%CSC%" /nologo /target:winexe /optimize+ /platform:x64 ^
    /out:"%~dp0..\PassSec.exe" ^
    /win32icon:"%~dp0app.ico" ^
    /win32manifest:"%~dp0app.manifest" ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Xml.dll ^
    /r:System.Security.dll ^
    /r:System.Xaml.dll ^
    /r:System.IO.Compression.dll ^
    /r:System.IO.Compression.FileSystem.dll ^
    /r:"%WPF%\WindowsBase.dll" ^
    /r:"%WPF%\PresentationCore.dll" ^
    /r:"%WPF%\PresentationFramework.dll" ^
    "%~dp0CryptoVault.cs" ^
    "%~dp0DocxFlowRenderer.cs" ^
    "%~dp0NativeWin32.cs" ^
    "%~dp0MainWindow.cs" ^
    "%~dp0SecondaryWindows.cs" ^
    "%~dp0Program.cs"

if %ERRORLEVEL% EQU 0 (
    echo Build thanh cong: PassSec.exe
) else (
    echo Build that bai!
    exit /b %ERRORLEVEL%
)

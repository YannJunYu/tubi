@echo off
setlocal
cd /d "%~dp0"
echo [1/3] Copying HTML to build resources...
copy /y "%~dp0..\tubi.html" "res\index.html" >nul
if errorlevel 1 goto fail

echo [2/3] Compiling C# host (v1.8.1)...
set "CSC=C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
if not exist "%CSC%" (
  echo Cannot find compiler: %CSC%
  goto fail
)
"%CSC%" -nologo -target:winexe -platform:x64 -optimize+ -codepage:65001 ^
  -out:"out\图比.exe" -win32icon:res\app.ico -win32manifest:src\app.manifest ^
  -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll ^
  -r:deps\Microsoft.Web.WebView2.Core.dll -r:deps\Microsoft.Web.WebView2.WinForms.dll ^
  -resource:res\app.ico,app/app.ico ^
  -resource:res\index.html,app/index.html ^
  -resource:deps\WebView2Loader.dll,app/loader/WebView2Loader.dll ^
  -resource:deps\Microsoft.Web.WebView2.Core.dll,app/deps/core.dll ^
  -resource:deps\Microsoft.Web.WebView2.WinForms.dll,app/deps/winforms.dll ^
  src\Program.cs
if errorlevel 1 goto fail

echo [3/3] Build succeeded:
dir "out\图比.exe"
certutil -hashfile "out\图比.exe" SHA256
echo.
echo ============================================
echo  Build OK! Output: out\图比.exe
echo ============================================
pause
exit /b 0

:fail
echo.
echo ============================================
echo  Build FAILED. See the error messages above.
echo ============================================
pause
exit /b 1

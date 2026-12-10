@echo off
rem ---------------------------------------------------------------------------
rem Build script for QuietReader. Produces ONE folder with TWO single-file exes:
rem   publish\QuietReader.exe            lite      ~300 KB, needs .NET 8 Desktop Runtime
rem   publish\QuietReader-portable.exe  portable  ~68 MB, self-contained (Win10 1607+/11, x64)
rem
rem IncludeNativeLibrariesForSelfExtract is REQUIRED on the portable build:
rem WPF loads PresentationNative/wpfgfx by name, and if they stay compressed inside
rem the bundle the first window creation dies with DllNotFoundException.
rem
rem NOTE: keep this file ASCII-only. Chinese comments break cmd parsing because the
rem file is UTF-8 while cmd reads it as GBK.
rem ---------------------------------------------------------------------------
setlocal
cd /d "%~dp0"

echo [1/2] framework-dependent build...
dotnet publish QuietReader.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o publish\lite --nologo
if errorlevel 1 goto fail

echo.
echo [2/2] self-contained build (slow)...
dotnet publish QuietReader.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish\portable --nologo
if errorlevel 1 goto fail

move /y publish\lite\QuietReader.exe publish\QuietReader.exe >nul
move /y publish\portable\QuietReader.exe publish\QuietReader-portable.exe >nul

rd /s /q publish\lite 2>nul
rd /s /q publish\portable 2>nul
rd /s /q bin 2>nul
rd /s /q obj 2>nul

echo.
echo OK
echo   publish\QuietReader.exe            (lite, needs .NET 8 Desktop Runtime)
echo   publish\QuietReader-portable.exe   (portable, self-contained)
exit /b 0

:fail
echo.
echo BUILD FAILED
exit /b 1

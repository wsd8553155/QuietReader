@echo off
rem Build script for QuietReader.
rem Produces exactly ONE artifact folder: publish\QuietReader.exe (single file).
rem Intermediate dirs (bin\ obj\) are removed afterwards so only "publish" is left.
cd /d "%~dp0"

dotnet publish QuietReader.csproj -c Release -r win-x64 --self-contained false ^
    -p:PublishSingleFile=true -p:DebugType=none -o publish --nologo
if errorlevel 1 (
    echo.
    echo BUILD FAILED
    exit /b 1
)

rd /s /q bin 2>nul
rd /s /q obj 2>nul

echo.
echo OK -^> publish\QuietReader.exe

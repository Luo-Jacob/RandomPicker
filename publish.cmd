@echo off
chcp 65001 >nul
setlocal
set PROJ=%~dp0src\RandomPicker\RandomPicker.csproj
set OUT=%~dp0publish

echo Cleaning previous build artifacts in "%OUT%"...
if exist "%OUT%" (
  del /q "%OUT%\*.dll" "%OUT%\*.pdb" "%OUT%\*.exe" "%OUT%\*.deps.json" "%OUT%\*.runtimeconfig.json" 2>nul
  for /d %%D in ("%OUT%\*") do rd /s /q "%%~D" 2>nul
)

echo Building RandomPicker single-file executable...
dotnet publish "%PROJ%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true -p:TrimMode=partial -p:DebugType=none -p:DebugSymbols=false -o "%OUT%"
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)
echo Done. Run "%OUT%\RandomPicker.exe"
endlocal

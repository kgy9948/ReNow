@echo off
rem ReplayLite 빌드 (Windows). .NET SDK 6 이상 필요: https://dotnet.microsoft.com/download
dotnet build -c Release
if errorlevel 1 exit /b 1
echo.
echo 완료: bin\Release\net48\ReplayLite.exe
echo ffmpeg.exe(8.1 이상)를 같은 폴더에 두거나, 실행 후 설정 ^> 일반 ^> 자동 다운로드를 누르세요.

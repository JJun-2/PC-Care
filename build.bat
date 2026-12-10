@echo off
chcp 65001 >nul
rem PC Care 빌드 (Windows)
rem   build.bat           지금 버전 그대로 빌드
rem   build.bat 1.0.1     버전을 1.0.1 로 올려서 빌드 + update.json 생성
rem 필요: .NET 8 SDK  (https://dotnet.microsoft.com/download/dotnet/8.0)
cd /d "%~dp0"

if not "%~1"=="" (
  powershell -NoProfile -Command "(Get-Content PcCare.csproj -Raw) -replace '<Version>[^<]+</Version>','<Version>%~1</Version>' | Set-Content PcCare.csproj -Encoding UTF8"
)

if exist dist\PcCare rmdir /s /q dist\PcCare
dotnet publish -c Release -o dist\PcCare
if errorlevel 1 (
  echo 빌드 실패
  pause
  exit /b 1
)

powershell -NoProfile -Command ^
  "$v=([xml](Get-Content PcCare.csproj)).Project.PropertyGroup.Version | Where-Object {$_} | Select-Object -First 1;" ^
  "$h=(Get-FileHash dist\PcCare\PcCare.exe -Algorithm SHA256).Hash;" ^
  "$base=if($env:BASE_URL){$env:BASE_URL}else{'https://example.com/pccare'};" ^
  "@{version=$v;url=\"$base/PcCare.exe\";sha256=$h;notes='CHANGELOG.md 참고'} | ConvertTo-Json | Set-Content dist\PcCare\update.json -Encoding UTF8;" ^
  "Write-Host \"완료: dist\PcCare\PcCare.exe (v$v)\""
pause

@echo off
rem Bir klasoru bu dosyanin uzerine surukleyip birakin.
chcp 65001 >nul
if "%~1"=="" (
  echo Fotograf klasorunu bu dosyanin uzerine surukleyip birakin.
  pause
  exit /b 2
)
"%~dp0eokul-cli.exe" %*
echo.
echo Ciktilar: her klasorun icindeki E_Okul
echo Arka plan oldugu gibi birakildi. Temizlemek icin uygulamayi kullanin.
pause

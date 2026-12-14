@echo off
chcp 65001 >nul
cd /d "%~dp0"
set "PY=py"
where py >nul 2>&1 || set "PY=%LocalAppData%\Programs\Python\Launcher\py.exe"
"%PY%" -3 --version >nul 2>&1 && goto build

echo Brak Pythona - instaluję...
winget install -e --id Python.Python.3.12
echo.
echo Jeśli instalacja się udała, uruchom ten plik jeszcze raz.
echo Jeśli nie, zainstaluj Pythona z https://www.python.org/downloads/
pause
exit /b

:build
"%PY%" -3 -m pip install -q pillow pyinstaller || goto fail
"%PY%" -3 -m PyInstaller --noconfirm --clean --onefile --windowed --name gmod2sbox app.py || goto fail
copy /y dist\gmod2sbox.exe . >nul || goto fail
echo.
echo Gotowe: %~dp0gmod2sbox.exe
pause
exit /b

:fail
echo.
echo Budowanie się nie udało - skopiuj tekst powyżej i wklej go na czacie.
pause

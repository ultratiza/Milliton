@echo off
setlocal
set "EXE=%~dp0Milliton.exe"
if not exist "%EXE%" (
    echo No se encontro Milliton.exe en esta carpeta.
    pause
    exit /b 1
)

reg add "HKCU\Software\Classes\.mlt" /ve /d "Milliton.MLTFile" /f >nul
reg add "HKCU\Software\Classes\Milliton.MLTFile" /ve /d "Archivo Milton / Milliton (.mlt)" /f >nul
reg add "HKCU\Software\Classes\Milliton.MLTFile\DefaultIcon" /ve /d "\"%EXE%\",0" /f >nul
reg add "HKCU\Software\Classes\Milliton.MLTFile\shell\open\command" /ve /d "\"%EXE%\" \"%%1\"" /f >nul

echo.
echo Milliton quedo registrado para abrir archivos .mlt (para tu usuario, sin permisos de administrador).
echo Si Windows ya tenia Milton asignado antes, haz click derecho en un archivo .mlt -> Abrir con -> Elegir otra aplicacion -> Milliton -> Siempre.
echo.
pause

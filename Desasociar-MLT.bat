@echo off
reg delete "HKCU\Software\Classes\Milliton.MLTFile" /f >nul 2>nul
reg delete "HKCU\Software\Classes\.mlt" /f >nul 2>nul
echo Asociacion de Milliton para archivos .mlt eliminada.
pause

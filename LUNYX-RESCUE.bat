@echo off
setlocal
rem Restaura ajustes temporarios pendentes sem abrir a interface.
start "" /wait "%~dp0Lunyx.App\bin\Release\net10.0-windows\Lunyx.App.exe" --rescue

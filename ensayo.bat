@echo off
setlocal
if "%~4"=="" (
  echo Uso:
  echo   ensayo.bat "ruta del Consolidado 1" "hoja 1" "ruta del Consolidado 2" "hoja 2"
  echo.
  echo Ejemplo:
  echo   ensayo.bat "C:\ruta\BASE DE ASEGURADOS CONSOLIDADA TODAS LAS POLIZAS_2026.xlsx" AGOSTO "C:\ruta\FINAL PLANILLA.xlsx" "AGOSTO 2026"
  echo.
  echo Este ensayo NO escribe ningun archivo: solo lee y muestra que haria.
  echo Cuando se escribe, el escritor crea antes un respaldo verificado en la carpeta Respaldo, junto al original.
  exit /b 2
)
dotnet run --project "%~dp0tools\FonPrebel.Ensayo" --configuration Release -- "%~1" "%~2" "%~3" "%~4"

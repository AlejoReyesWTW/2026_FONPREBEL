---
title: Requisitos no funcionales
owner: TBD
sources:
  - src/FonPrebel/Infrastructure/Database/**
  - src/FonPrebel/Infrastructure/Logging/**
  - src/FonPrebel/Infrastructure/Outlook/**
  - src/FonPrebel/Infrastructure/FileStorage/**
  - src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs
  - src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs
  - src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs
  - src/FonPrebel/Application/Services/ConnectionMonitor.cs
  - src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs
  - src/FonPrebel/Presentation/ViewModels/Config/**
verified: 07804d0
status: current
---

# Requisitos no funcionales

Este documento sólo registra valores que el código, la configuración o la especificación fijan. Los objetivos que ningún archivo define quedan como `TBD (owner: TBD)` y se listan en **Open questions**; no se inventan números.

## Resumen

| Área | Objetivo | Medido por | Fuente | Estado actual |
|---|---|---|---|---|
| Disponibilidad (SLO) | `TBD (owner: TBD)` | — | Ningún archivo lo fija | Aplicación de escritorio local sin servicio ni servidor (`src/FonPrebel/FonPrebel.csproj:4-12`; `src/FonPrebel/App.xaml.cs:42-125`) |
| Latencia p95 | `TBD (owner: TBD)` | — | La especificación exige que la interfaz no se bloquee ni se congele (`Specs/especificacion-fon-prebel.md:855-861`) | Sin métrica ni umbral definidos |
| Rendimiento / escala | Correos uno por uno, un destinatario por envío; cantidad de jubilados variable (hoy 70) (`Specs/especificacion-fon-prebel.md:862-867`) | — | `Specs/especificacion-fon-prebel.md:862-867` | Paralelismo y número de trabajadores pendientes de definir (`Specs/especificacion-fon-prebel.md:864-865`) |
| Retención de datos | `TBD (owner: TBD)` | — | No se encontró purga automática en el código; el vaciado de bitácoras es manual (`src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:65-94`) | Sólo vaciado manual por pantalla |
| Respaldos (RPO / RTO) | `TBD (owner: TBD)` | — | Política de respaldo de SQLite sin definir (`Specs/especificacion-fon-prebel.md:2195`) | Único respaldo implementado: copia verificada de la PLANILLA antes de escribir (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:8-29`) |

## Base de datos local

- **Motor**: SQLite local con EF Core 8 y un contexto de vida corta por operación creado desde `IDbContextFactory<AppDbContext>`; nunca se comparte un contexto entre hilos (`src/FonPrebel/Infrastructure/Database/DatabaseServiceCollectionExtensions.cs:25-29`; `src/FonPrebel/Infrastructure/Database/AppDbContext.cs:7-10`; `Specs/especificacion-fon-prebel.md:277-279`).
- **WAL**: activado por omisión (`DefaultWalEnabled = true`); la clave `Database.WalEnabled` arranca en `true` y puede desactivarlo si se guarda `false` (`src/FonPrebel/Infrastructure/Database/DatabaseRuntimeSettings.cs:10-20`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:61-62,88-93`). Cada conexión recibe `PRAGMA journal_mode = WAL` cuando está activo (`src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:51-54`).
- **Tiempo de espera ante bloqueo**: la clave `Database.BusyTimeoutMs` no tiene valor confirmado. Si está nula o ausente, no se envía `PRAGMA busy_timeout` y SQLite conserva su valor por omisión; se registra una advertencia en la bitácora de ejecución (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:97-111`; `src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:56-59`). El valor concreto está pendiente (`Specs/especificacion-fon-prebel.md:2203-2204`).
- **Claves foráneas**: activadas en la cadena de conexión (`src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:33-42`).
- **Migraciones**: se aplican una vez al iniciar con `Database.Migrate()`; si fallan, la base existente no se borra ni se recrea (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:53-78`).
- **Cifrado en reposo de la credencial**: la contraseña de correo se protege con DPAPI en ámbito `CurrentUser` y se descifra bajo demanda en memoria (`src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:7-25,36-39`). Ver [autenticación y credenciales](../security/auth.md).

## Conexiones y correo

- **Rechequeo automático de conexiones**: corre una vez al iniciar y luego cada `Connections.AutoCheckMinutes`; el único valor confirmado es **2 minutos** y se vuelve a leer en cada ciclo (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:46-47,88-90`; `src/FonPrebel/Application/Services/ConnectionMonitor.cs:8-24,209-220`; `Specs/especificacion-fon-prebel.md:834-836`).
- **Espera al detener el monitor**: hasta 5 segundos; si el bucle no termina a tiempo, se deja de esperar (`src/FonPrebel/Application/Services/ConnectionMonitor.cs:32,157-164`).
- **Mini-log por destino**: máximo 30 entradas por sonda (`src/FonPrebel/Application/Services/ConnectionMonitor.cs:29-30,144-155`).
- **Tope de la comprobación de correo**: la validación de la sesión de Outlook se cancela a los 2 minutos (`src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:53-58,118-119`).
- **Ingreso a Outlook**: máximo 2 intentos de ingreso; si el segundo no deja sesión activa, se detiene el envío del lote (`src/FonPrebel/Application/Services/OutlookSessionService.cs:29-30,44-46`; `Specs/especificacion-fon-prebel.md:1806-1812`). La espera del doble factor no tiene tope de tiempo (`Specs/especificacion-fon-prebel.md:1798-1805`).
- **Automatización de Edge**: cada paso de la página espera como máximo 30 segundos y se sondea cada 500 ms (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:55-59`). El canal es el Edge instalado `msedge`; no se descarga un navegador (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:28-33,49-53`).
- **Tiempo máximo de espera por envío**: la clave `Mail.SendTimeoutSeconds` está registrada en `AppConfiguration` y sin valor inicial confirmado (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:55-56,76,88-93`). No se encontró consumidor de esa clave en el servicio de envío (`src/FonPrebel/Application/Services/EmailSendingService.cs` no la referencia) — valor y aplicación efectiva `TBD (owner: TBD)`.
- **Proxy**: las claves `Mail.ProxyEnabled` y `Mail.ProxyText` existen y se editan en Configuración; el texto es obligatorio sólo con el proxy activado (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:49-53`; `src/FonPrebel/Presentation/ViewModels/Config/ProxySettingsViewModel.cs:32-41,88-99`; `src/FonPrebel/Application/Validation/ProxySettingsValidation.cs:21-31`). No se encontró consumidor del proxy en el envío por Outlook (`EmailSendingService` y `PlaywrightOutlookBrowser` no referencian esas claves); formato y efecto real `TBD (owner: TBD)` (ver [configuración](../operations/config.md)).

## Bitácoras

- **Tres archivos por día** en `Logs\YYYY-MM-DD\`: `ejecucion.log` (todo el recorrido), `errores.log` (sólo `Error` y superiores) e `inconsistencias.log` (sólo incongruencias de datos marcadas) (`src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:39-79`; rutas en `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:36-54,97-108`). Los días anteriores conservan los nombres `execution.log` y `errors.log` y se leen sin renombrar (`src/FonPrebel/Infrastructure/FileStorage/LogFileCatalog.cs:12-44,62-69`; `Specs/especificacion-fon-prebel.md:941-978`).
- **Niveles**: mínimo global `Information`; `Microsoft` y `System` en `Warning`; `Microsoft.EntityFrameworkCore` en `Error`, para que el ruido de SQL y del host no tape los mensajes propios (`src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:67-78`).
- **Escritura compartida y sin búfer**: cada destino diario abre el archivo con `shared: true` y `buffered: false`, y rota de archivo cuando cambia el día del evento (`src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:41-46,96-111`).
- **Tolerancia a fallos de escritura**: un error de E/S al escribir una línea no detiene la aplicación; se anota en el autoreporte de Serilog (`src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:48-53`).
- **Retención**: no se encontró borrado ni purga automática de bitácoras; el vaciado es una acción manual desde la pantalla Logs (`src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:65-94`; `src/FonPrebel/Infrastructure/Logging/LogFileWriter.cs:20-31`) — política de retención `TBD (owner: TBD)`.
- **Vaciar bitácoras**: el vaciado entra al mismo candado del destino, cierra el archivo del día y lo trunca; la próxima línea lo vuelve a abrir (`src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:65-94`; `src/FonPrebel/Infrastructure/Logging/LogFileWriter.cs:1-31`).

## Archivos y cifrado

- **PDF por jubilado**: cifrado de 128 bits con la cédula sin puntos como contraseña de apertura y de propietario; impresión y accesibilidad permitidas, modificación y anotaciones no (`src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:23-30,254-262`).
- **Respaldo antes de escribir la PLANILLA**: copia byte a byte en `Respaldo` junto al original, verificada por tamaño y SHA-256; si el respaldo no coincide, no se escribe (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:8-29,42-47`).

## Open questions

- SLO de disponibilidad — `TBD (owner: TBD)`.
- Objetivo de latencia p95 y umbral de respuesta de la interfaz — `TBD (owner: TBD)`.
- Límites de escala y grado de paralelismo del envío de correos y de la generación de PDFs — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:864-867`).
- Valor de `Database.BusyTimeoutMs` y política de configuración del modo WAL — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2203-2204`).
- Valor y aplicación efectiva de `Mail.SendTimeoutSeconds` en el envío por Outlook web — `TBD (owner: TBD)`.
- Formato y efecto real del proxy (`Mail.ProxyText`) en el envío por Edge/Outlook — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2165-2177`).
- Retención de bitácoras y de historial en SQLite — `TBD (owner: TBD)`.
- Política de respaldo y recuperación de la base SQLite (RPO / RTO) — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2195`).
- Límite de tamaño del historial y del archivo SQLite — `TBD (owner: TBD)`.

---
title: Clasificación de datos
owner: TBD
sources:
  - src/FonPrebel/Domain/Entities/**
  - src/FonPrebel/Infrastructure/Database/Configurations/**
  - src/FonPrebel/Infrastructure/Security/**
  - src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs
  - src/FonPrebel/Infrastructure/Logging/**
  - src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs
  - src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs
  - src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs
  - src/FonPrebel/Application/Services/EmailSendingService*.cs
  - src/FonPrebel/Application/Services/ConnectionMonitor*.cs
  - src/FonPrebel/Application/Services/PdfReportFiles.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/InconsistencyLines.cs
  - src/FonPrebel/App.xaml.cs
  - Specs/especificacion-fon-prebel.md
verified: 07804d0
status: current
---

# Clasificación de datos

Qué datos sensibles trata la aplicación, dónde viven hoy y quién puede leerlos. Autenticación y roles:
[`./auth.md`](./auth.md). Amenazas por frontera de confianza: [`./threat-model.md`](./threat-model.md).

Clases usadas: `público` · `interno` · `personal (PII)` · `restringido` (financiero, credenciales, salud).

## 1. Inventario

| Dato | Clase | Dónde vive | Quién puede leerlo | Cifrado en reposo / en tránsito | Retención |
|---|---|---|---|---|---|
| Cédula del jubilado (`CEDULA ASOCIADO`) | personal (PII) | Libros de entrada en disco (`BatchRecipient.Cedula`, `BatchRecipient.cs:13`); bitácora de incongruencias (`InconsistencyLines.cs:44`); nombre del archivo PDF (`PdfReportFiles.cs:40-41`) | Cualquier proceso del perfil de Windows; las bitácoras se ven en la pantalla Logs (`LogsViewModel.cs:113`) | no / no | `TBD (owner: TBD)` |
| Nombre del jubilado (`NOMBRE ASOCIADO`) | personal (PII) | Libros de entrada; `BatchRecipient.FullName` (`BatchRecipient.cs:16`); el PDF que se envía | Perfil de Windows; `TBD (owner: TBD)` para el archivo de entrada | no / no | `TBD (owner: TBD)` |
| Correo electrónico del jubilado (`CORREO ELECTRÓNICO`) | personal (PII) | Libros de entrada; `BatchRecipient.Email` (`BatchRecipient.cs:19`); `ejecucion.log` (`EmailSendingService.cs:330`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| Número de póliza (`# PÓLIZA`), riesgo, compañía y concepto | personal (PII) | Libros de entrada; `ejecucion.log` por incongruencias (`InconsistencyLines.cs:44-46`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| Importes (`CUOTA MENSUAL`, `TOTAL MENSUAL POLIZA`) | restringido (financiero) | Libros de entrada; el PDF por jubilado; `ejecucion.log` cuando hay conflicto de importes (`InconsistencyLines.cs:57-59`) | Perfil de Windows | PDF cifrado con contraseña / no | `TBD (owner: TBD)` |
| Ruta de los libros de entrada (`Inputs.ConsolidadoPath`, `Inputs.PlanillaPath`) | interno | `AppConfiguration.Value` (`AppConfiguration.cs:17`); `ExecutionInputFingerprint.FilePath` (`ExecutionInputFingerprint.cs:19`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| Huella `SHA-256` de cada libro de entrada | interno | `ExecutionInputFingerprint.Sha256` (`ExecutionInputFingerprint.cs:28`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| Usuario de Windows que abrió el lote o cambió un parámetro | personal (PII) | `Batch.CreatedBy` (`Batch.cs:25`); `AppConfiguration.UpdatedBy` (`AppConfiguration.cs:23`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| Cuenta de correo institucional configurada | interno | `EmailConfiguration.Account` (`EmailConfiguration.cs:28`); `ejecucion.log` en cada chequeo de conexión (`ConnectionMonitor.Execution.cs:43-46`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| Contraseña de la cuenta de correo | restringido (credencial) | `EmailConfiguration.PasswordCipher` (`EmailConfiguration.cs:30-31`), BLOB cifrado con DPAPI; en claro sólo en memoria | Cualquier proceso del mismo perfil de Windows puede descifrarla (`DpapiCredentialProvider.cs:66`) | sí (DPAPI `CurrentUser` + entropía fija) / no | `TBD (owner: TBD)` |
| Texto del proxy (`Mail.ProxyText`) | interno | `AppConfiguration.Value`; sin usuario ni contraseña por diseño (`ProxySettingsValidation.cs:3-6`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| Sesión de Outlook en el perfil propio de Edge | restringido (credencial de sesión) | `%LOCALAPPDATA%\FonPrebel\Edge\Outlook` (`AppPaths.cs:92-94`) | Perfil de Windows | no / no | `TBD (owner: TBD)` |
| PDF de cuenta de cobro por jubilado | personal (PII) + restringido (financiero) | Carpeta de salida (`PdfReportFiles.cs:59-69`) y `BatchRecipient.PdfPath` (`BatchRecipient.cs:25`) | Perfil de Windows; el jubilado destinatario | PDF con contraseña = cédula sin puntos (`PdfReportBuilder.cs:252-256`) / no | `TBD (owner: TBD)` |
| Respaldo de la PLANILLA antes de escribirla | personal (PII) + restringido (financiero) | Carpeta `Respaldo` junto al libro original (`WorkbookBackup.cs:26-27`, `:43-44`) | Quien tenga acceso a esa ruta | no / no | `TBD (owner: TBD)` |
| Bitácoras `ejecucion.log`, `errores.log`, `inconsistencias.log` | interno + personal (PII) | `%LOCALAPPDATA%\FonPrebel\Logs\YYYY-MM-DD\` (`AppPaths.cs:83`, `:96-108`) | Perfil de Windows; se muestran en la pantalla Logs | no / no | `TBD (owner: TBD)` |

## 2. Dónde vive cada cosa en el disco

```mermaid
flowchart TB
    raiz["%LOCALAPPDATA%\\FonPrebel<br/>AppPaths.Root"]
    raiz --> db["Database\\FonPrebel.db<br/>SQLite sin cifrar"]
    raiz --> logs["Logs\\YYYY-MM-DD\\<br/>ejecucion.log, errores.log,<br/>inconsistencias.log"]
    raiz --> salida["Salida\\<br/>PDF por jubilado y descartados"]
    raiz --> edge["Edge\\Outlook\\<br/>perfil persistente de Edge"]
    rutas["Rutas configuradas<br/>Inputs.ConsolidadoPath,<br/>Inputs.PlanillaPath, Output.Folder"] --> libros["Libros .xlsx<br/>y carpeta Respaldo"]
```

La raíz por omisión es `%LOCALAPPDATA%\FonPrebel` del usuario que ejecuta la aplicación
(`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:56-62`); las carpetas se crean al consultarse y no hay
ninguna ruta absoluta escrita en el código (`AppPaths.cs:6-11`, `:64-74`). Los libros de entrada y la
carpeta de salida viven en las rutas que el analista configura (`AppConfigurationKeys.cs:21-30`, `:37`) y
pueden estar en una carpeta de red, fuera de `%LOCALAPPDATA%`.

## 3. Datos sensibles dentro de la base SQLite

```mermaid
erDiagram
    Batch ||--o{ BatchExecution : "ejecuciones"
    Batch ||--o{ BatchRecipient : "jubilados"
    BatchExecution ||--o{ ExecutionInputFingerprint : "huellas"
    Batch {
        TEXT Code "identificador del lote"
        TEXT CreatedBy "usuario de Windows"
        TEXT Notes "observación libre"
    }
    BatchRecipient {
        TEXT Cedula "PII"
        TEXT FullName "PII"
        TEXT Email "PII"
        TEXT PdfPath "ruta del PDF"
    }
    ExecutionInputFingerprint {
        TEXT FilePath "ruta del insumo"
        TEXT Sha256 "huella del contenido"
    }
    EmailConfiguration {
        TEXT Account "cuenta de correo"
        BLOB PasswordCipher "DPAPI CurrentUser"
        TEXT SessionState "ACTIVA o CADUCADA"
    }
    AppConfiguration {
        TEXT Key "clave del parámetro"
        TEXT Value "rutas, proxy"
        TEXT UpdatedBy "usuario de Windows"
    }
```

Las columnas y su tipo están en las configuraciones de EF Core
(`src/FonPrebel/Infrastructure/Database/Configurations/BatchRecipientEntityConfiguration.cs:18-29`,
`EmailConfigurationEntityConfiguration.cs:36-44`,
`ExecutionInputFingerprintEntityConfiguration.cs:19-25`). La base **no está cifrada**: la cadena de conexión
sólo fija el archivo y las claves foráneas (`src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:37-41`) y
la protección DPAPI cubre únicamente la contraseña de correo, no el archivo
(`Specs/especificacion-fon-prebel.md:648-650`; `EmailConfiguration.cs:30-31`). El motor abre en modo WAL
(`src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:53`).

> Inferred: con `journal_mode = WAL` SQLite escribe los mismos registros en archivos auxiliares junto a la
> base; por lo tanto, las copias de `Database\` para respaldo o soporte deben tratarse con la misma
> clasificación que `Fonprebel.db`.

No hay retención ni purga en el código: el historial no se borra encadenado porque todas las claves foráneas
son `ON DELETE RESTRICT` (`BatchExecutionEntityConfiguration.cs:28-32`,
`BatchRecipientEntityConfiguration.cs:35-38`).

## 4. Contraseña del correo (DPAPI)

| Hecho | Evidencia |
|---|---|
| Es el único dato cifrado de la base | `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:30-31` |
| Se cifra con DPAPI en el ámbito `CurrentUser` y una entropía adicional fija de la aplicación | `src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:8-9`, `:24-25` (entropía `FonPrebel.EmailCredential.v1`), `:39` (`Protect`) |
| Se descifra bajo demanda, sólo en memoria, y se borra el arreglo al terminar | `DpapiCredentialProvider.cs:55-66` (`Unprotect`), `:49-53` y `:82-85` (`ZeroMemory`) |
| Un descifrado fallido se devuelve como `NotRecoverable` sin exponer el secreto, su longitud ni fragmentos | `DpapiCredentialProvider.cs:13-15`, `:68-71`; `EmailCredentialService.cs:78-84` |
| El ámbito `CurrentUser` está propuesto en el diseño y **debe validarse con TI** (`§2.10`); la versión 0.31 lo registra ya confirmado en `CurrentUser` (`§5.2`); el comentario del código conserva la cautela | `DpapiCredentialProvider.cs:12`; `Specs/especificacion-fon-prebel.md:639-642` y `:2170` |
| Si cambia el usuario de Windows o el perfil, la credencial puede no ser recuperable y hay que reingresarla sin perder el historial | `Specs/especificacion-fon-prebel.md:643-646`; `EmailSettingsStore.cs:79-83` (aviso de reingreso) |
| La contraseña sólo se escribe en el campo del navegador y no se registra ni se devuelve | `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:80`, `:206-209` |
| Al eliminar o reemplazar el correo, la fila anterior queda sin secreto | `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:151-157` |
| La contraseña guardada se muestra enmascarada en Configuración con su botón de ojo | `Specs/especificacion-fon-prebel.md:617-624`; `src/FonPrebel/Presentation/ViewModels/Config/CredentialSettingsViewModel.cs:18-23` |
| La contraseña real no debe escribirse en documentos, código, repositorio, bitácoras ni configuración en texto plano; la captura compartida debe considerarse expuesta | `Specs/especificacion-fon-prebel.md:678-683` |

> Inferred: como la entropía adicional es fija y está en el código (`DpapiCredentialProvider.cs:24-25`), no
> protege frente a alguien que ya tenga el binario *y* el perfil de Windows del analista; lo que limita la
> lectura es el ámbito `CurrentUser` de DPAPI (`DpapiCredentialProvider.cs:39`, `:66`).

## 5. Bitácoras: qué se registra y qué se redacta

Se escriben tres bitácoras de texto plano por día en `%LOCALAPPDATA%\FonPrebel\Logs\YYYY-MM-DD\`
(`src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:45-47`; `AppPaths.cs:24-45`), y la pantalla Logs
las lee y las vacía a través del mismo escritor (`LogsViewModel.cs:113`, `:155-163`).

Redacción declarada y observada:

| Regla | Evidencia |
|---|---|
| La composición de bitácoras no recibe objetos de configuración ni secretos | `FonPrebelLogging.cs:17-19` |
| Los nombres de las bitácoras y su carpeta diaria están fijos en código | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:35-42` |
| Las excepciones no controladas se registran «nunca… credenciales ni datos sensibles» | `src/FonPrebel/App.xaml.cs:181-188` |
| Si la contraseña apareciera en el mensaje de una excepción, se sustituye por `***` antes de registrar | `src/FonPrebel/Application/Services/OutlookSessionService.cs:127-134`, `:359-366` |
| La contraseña del correo no se registra en ninguna operación del servicio de credenciales | `src/FonPrebel/Infrastructure/Security/EmailCredentialService.cs:86`; `EmailSettingsStore.cs:66-67` |
| El spec exige no registrar contraseñas, códigos de verificación ni el contenido del correo | `Specs/especificacion-fon-prebel.md:1768-1774`, `:1849-1853` |
| El spec pide no registrar contraseñas, secretos ni información personal innecesaria | `Specs/especificacion-fon-prebel.md:980-981` |

Lo que **sí** queda escrito en las bitácoras:

| Contenido | Evidencia |
|---|---|
| El correo del destinatario de cada envío | `src/FonPrebel/Application/Services/EmailSendingService.cs:330` |
| La cuenta de correo configurada, en cada chequeo de conexión | `src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:43-46` |
| Cédula, póliza e importes de una incongruencia entre la BASE y la PLANILLA | `src/FonPrebel/Presentation/ViewModels/Execution/InconsistencyLines.cs:44-46`, `:57-59`; `InconsistencyLog.cs:31` |
| La ruta completa de un archivo de entrada cuando no se pudo leer su huella | `src/FonPrebel/Application/Services/InputFingerprintService.cs:78-82` |

## 6. Archivos de trabajo con datos personales

| Archivo | Qué contiene | Evidencia |
|---|---|---|
| Consolidado 1 (la BASE) | cédula, nombre, riesgo, compañía, concepto, póliza y cuota mensual por fila | `Specs/especificacion-fon-prebel.md:2409-2418`; `PdfReportDocuments.cs:84-107` |
| Consolidado 2 (la PLANILLA) | las mismas columnas más `MES`, `TOTAL MENSUAL POLIZA`, `CELULAR`, `CORREO ELECTRÓNICO` y `OBSERVACIONES`; la aplicación sólo escribe las columnas de valores | `Specs/especificacion-fon-prebel.md:2475-2492` |
| Respaldo de la PLANILLA | copia byte a byte del libro completo, en la carpeta `Respaldo` junto al original, antes de escribir | `src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:7-13`, `:26-27`, `:43-44` |
| Temporal de escritura | `{nombre}.escribiendo-{guid}.xlsx` en la carpeta del original mientras dura el reemplazo | `src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs:25-31` |
| PDF de cuenta de cobro | datos del jubilado e importes; nombre de archivo `{cédula}.pdf`; cifrado con la cédula sin puntos | `src/FonPrebel/Application/Services/PdfReportFiles.cs:40-41`, `:59-69`; `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:252-256` |
| Perfil de Edge de Outlook | sesión iniciada de Outlook web, que se conserva entre corridas y reinicios | `AppPaths.cs:88-95`; `Specs/especificacion-fon-prebel.md:1787-1790` |

> Inferred: el perfil `Edge\Outlook` contiene las cookies y el estado de sesión del buzón institucional,
> porque ese es el mecanismo con el que la regla §2.30 r2 evita volver a ingresar en cada corrida
> (`AppPaths.cs:88-95`). Copiar esa carpeta equivale a copiar la sesión.

Los archivos Excel no se guardan en SQLite (`Specs/especificacion-fon-prebel.md:264-265`) y la aplicación no
almacena en la base la columna `CELULAR` ni `OBSERVACIONES`: el modelo `BatchRecipient` no las declara
(`src/FonPrebel/Domain/Entities/BatchRecipient.cs:13-25`) y su configuración no las agrega
(`BatchRecipientEntityConfiguration.cs:18-29`).

## 7. Quién puede leer

| Dato | Quién puede leerlo hoy | Evidencia |
|---|---|---|
| Todo lo que está en `%LOCALAPPDATA%\FonPrebel` (base, bitácoras, salida, perfil de Edge) | El usuario de Windows dueño del perfil; la aplicación no aplica ACL propias ni cifra esos archivos | `AppPaths.cs:56-62`; `DatabaseSetup.cs:37-41` |
| La contraseña de correo descifrada | Cualquier proceso que corra en el mismo perfil de Windows del analista, vía DPAPI `CurrentUser` | `DpapiCredentialProvider.cs:39`, `:66` |
| Los libros de entrada y sus respaldos | Quien tenga permisos sobre la ruta configurada; si es una carpeta compartida, los permisos de esa carpeta quedan fuera de la aplicación | `AppConfigurationKeys.cs:21-30`; `FileServerConnectionProbe.cs:8-10` |
| Las bitácoras | Cualquiera que use la estación: la pantalla Logs no pide nada y lee los tres archivos del día | `LogsViewModel.cs:113` |
| Los PDF de cada jubilado | El destinatario (con su cédula como contraseña) y quien tenga acceso a la carpeta de salida | `PdfReportBuilder.cs:252-256`; `PdfReportFiles.cs:59-69` |

## 8. Open questions

| Pregunta | Valor | Owner |
|---|---|---|
| Política de retención de la base local, de las bitácoras, de los PDF y de los respaldos de la PLANILLA | `TBD (owner: TBD)` | sin definición en el código ni en la especificación |
| Permisos efectivos de `%LOCALAPPDATA%\FonPrebel` y de la carpeta de salida (el spec pide validarlos con TI) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:299-306` |
| Validación del ámbito DPAPI `CurrentUser` con TI (el `§2.10` la pide; el `§5.2` de la 0.31 lo da por confirmado y el código lo comenta como pendiente) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:639-642`, `:2170`; `DpapiCredentialProvider.cs:12` |
| Formato exacto de la cédula como contraseña del PDF (con o sin puntos) y si el correo indica cuál es la contraseña | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:749-750` |
| Si el uso de la cédula como contraseña del PDF satisface las políticas de seguridad y protección de datos del banco | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:751-753` |
| Permisos de acceso al archivo de la base y protección de los datos personales (el spec los deja como evaluación aparte) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:648-650` |
| Si las bitácoras deben dejar de escribir el correo del destinatario, la cuenta y la cédula de las incongruencias (el spec pide registrarlas y a la vez no registrar información personal innecesaria) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:953-954`, `:980-981`, `:1849-1853` |
| Contenido exacto de la configuración de correo y de los parámetros que se guardan en SQLite | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2165-2177` |

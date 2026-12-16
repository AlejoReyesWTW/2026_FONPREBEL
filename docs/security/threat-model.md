---
title: Modelo de amenazas (STRIDE)
owner: TBD
sources:
  - src/FonPrebel/App.xaml.cs
  - src/FonPrebel/Infrastructure/Security/**
  - src/FonPrebel/Infrastructure/Database/**
  - src/FonPrebel/Infrastructure/Outlook/**
  - src/FonPrebel/Infrastructure/Excel/**
  - src/FonPrebel/Infrastructure/Pdf/**
  - src/FonPrebel/Infrastructure/Logging/**
  - src/FonPrebel/Infrastructure/FileStorage/**
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Application/Services/OutlookProfileLock.cs
  - src/FonPrebel/Application/Services/EmailSendingService*.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Domain/Entities/**
verified: 07804d0
status: current
---

# Modelo de amenazas (STRIDE)

Fronteras de confianza y, para cada una, las amenazas que el código permite sustentar. Contenedores y
despliegue: [`../architecture/c4-containers.md`](../architecture/c4-containers.md). Qué datos son sensibles y
dónde viven: [`./data-classification.md`](./data-classification.md). Autenticación y roles:
[`./auth.md`](./auth.md).

Solo se listan amenazas que se pueden mostrar con el código; lo que no está en el código se deja como
`TBD (owner: TBD)`. No hay controles inventados: cuando no existe mitigación, la fila lo dice.

## 1. Fronteras de confianza

```mermaid
flowchart LR
    subgraph B1["B1 · Estación de trabajo (perfil de Windows del analista)"]
        OP[Operador]
        APP[Aplicación FonPrebel]
        SQLITE[(SQLite<br/>Fonprebel.db)]
        DPAPI[Almacén DPAPI<br/>CurrentUser]
        LOGS[(Bitácoras .log)]
        TRABAJO[(Salida, Respaldo y<br/>temporales .xlsx)]
        EDGE[Perfil Edge<br/>Outlook]
    end
    subgraph B2["B2 · Rutas de archivo configuradas"]
        LIBROS[Consolidado 1 y 2<br/>.xlsx]
    end
    subgraph B3["B3 · Servicios externos"]
        OWA[Outlook web]
        BUZON[Buzón del jubilado]
    end

    OP --> APP
    APP -->|B2| LIBROS
    APP --> SQLITE
    SQLITE --> DPAPI
    APP --> LOGS
    APP --> TRABAJO
    APP --> EDGE
    APP -->|B3| OWA
    OWA --> BUZON
```

| Frontera | Qué la cruza | Evidencia |
|---|---|---|
| B1 · Estación de trabajo | La aplicación lee y escribe en el perfil de Windows: base, bitácoras, salida y perfil de Edge | `src/FonPrebel/App.xaml.cs:40` (`new AppPaths()`); `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:56-62` |
| B2 · Rutas de archivo | Los dos libros `.xlsx` en rutas configurables (pueden estar en una carpeta de red) | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:21-30`; `src/FonPrebel/Infrastructure/FileStorage/FileServerConnectionProbe.cs:48-53` |
| B3 · Servicios externos | Edge con Outlook web: ingreso con la cuenta guardada y envío de cada correo con su PDF | `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:50`; `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Send.cs:212-227` |

## 2. STRIDE por frontera

| Frontera | Amenaza (STRIDE) | Ejemplo | Mitigación vigente (código) | Brecha / acción |
|---|---|---|---|---|
| B1 · Operador → Aplicación | S | Cualquier persona con la sesión de Windows del analista abre la aplicación y opera todo | Ninguna: la sección «Inicio de sesión» está deshabilitada (`src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:21`) y el arranque no pide identidad (`src/FonPrebel/App.xaml.cs:128-166`) | `TBD (owner: TBD)`; el inicio de sesión queda para la etapa final (`Specs/especificacion-fon-prebel.md:2338-2341`) |
| B1 · Operador → Aplicación | E | Quien usa la estación edita correo, contraseña, rutas y parámetros sin ninguna restricción | Ninguna: todas las secciones se registran sin condición (`src/FonPrebel/App.xaml.cs:114-120`) | `TBD (owner: TBD)`; si habrá roles está sin definir (`Specs/especificacion-fon-prebel.md:2264`) |
| B1 · Operador → Aplicación | R | No queda registro de quién inició sesión ni cuándo | Solo el usuario de Windows en `Batch.CreatedBy` (`src/FonPrebel/Domain/Entities/Batch.cs:24-25`) y `AppConfiguration.UpdatedBy` (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:22-23`) | `TBD (owner: TBD)`; el registro de sesiones está pendiente (`Specs/especificacion-fon-prebel.md:1129`) |
| B2 · Libros de entrada | T | El libro se modifica después de iniciada la ejecución y antes de reanudar | Huella SHA-256 más tamaño y fecha de modificación; cualquier diferencia bloquea la reanudación (`src/FonPrebel/Application/Services/InputFingerprintService.cs:176-201`, `src/FonPrebel/Application/Services/FileFingerprintReader.cs:50`) | La primera captura toma el archivo tal como está (`InputFingerprintService.cs:71-101`); no hay firma de origen: `TBD (owner: TBD)` |
| B2 · Libros de entrada | T | La escritura de la PLANILLA daña el libro del analista | Respaldo byte a byte con verificación de tamaño y SHA-256 antes de escribir (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:7-13`); reemplazo atómico con temporal en la misma carpeta (`src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs:6-8`) | — |
| B2 · Libros de entrada | D | Otro programa tiene tomado el libro y el proceso no puede escribir | La escritura comprueba disponibilidad antes de respaldar y escribir (`src/FonPrebel/Infrastructure/Excel/WorkbookWriteAvailability.cs:5-13`, `:17-20`) | — |
| B2 · Libros de entrada | I | Copias de datos personales quedan junto al libro original | Ninguna: la carpeta `Respaldo` (`WorkbookBackup.cs:26-27`, `:43-44`) y los temporales `{nombre}.escribiendo-{guid}.xlsx` (`AtomicFileReplacement.cs:25-31`) no se cifran | `TBD (owner: TBD)` (permisos y retención de esas copias) |
| B1 · SQLite local | I | Copiar `%LOCALAPPDATA%\FonPrebel\Database\Fonprebel.db` entrega cédula, nombre y correo de los jubilados | Ninguna sobre el archivo: la conexión solo fija archivo y claves foráneas (`src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:37-41`); DPAPI cubre solo `PasswordCipher` (`src/FonPrebel/Domain/Entities/EmailConfiguration.cs:30-31`) | `TBD (owner: TBD)`; el spec pide evaluar los permisos del archivo por separado (`Specs/especificacion-fon-prebel.md:648-650`) |
| B1 · SQLite local | T | Se alteran filas de historial o de destinatarios en el archivo local | Ninguna comprobación de integridad; las claves foráneas `RESTRICT` impiden borrar el historial encadenado (`src/FonPrebel/Infrastructure/Database/Configurations/BatchExecutionEntityConfiguration.cs:28-32`) | `TBD (owner: TBD)` |
| B1 · SQLite local | D | La base no se puede migrar o está bloqueada | El arranque muestra el error y cierra la aplicación en vez de seguir sin persistencia (`src/FonPrebel/App.xaml.cs:138-146`; `src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:60-72`) | — |
| B1 · Almacén DPAPI | I | Un proceso del mismo perfil de Windows descifra la contraseña del correo | Ámbito `CurrentUser` con entropía fija de la aplicación (`src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:24-25`, `:39`, `:66`) | `TBD (owner: TBD)`; el ámbito está propuesto y debe validarse con TI (`DpapiCredentialProvider.cs:12`) |
| B1 · Almacén DPAPI | T | Se reemplaza o corrompe el BLOB cifrado en la base | El descifrado fallido devuelve `NotRecoverable` sin exponer el secreto y la aplicación pide reingresarlo (`DpapiCredentialProvider.cs:68-72`; `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:79-83`) | — |
| B1/B3 · Edge y Outlook web | I | La contraseña se escribe en un campo que coincide con los selectores de ingreso, sin comprobar el origen del documento | Navegación fija a `https://outlook.office.com/mail/` (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:50`) con el Edge instalado (`PlaywrightOutlookBrowser.cs:53`, `:282-283`) y ventana visible (`PlaywrightOutlookBrowser.cs:283`); el llenado de campos no valida origen ni certificado (`PlaywrightOutlookBrowser.cs:60-84`, `:183-215`) | `TBD (owner: TBD)` |
| B1/B3 · Edge y Outlook web | I | Copiar `%LOCALAPPDATA%\FonPrebel\Edge\Outlook` copia la sesión de Outlook | Ninguna: el perfil se conserva entre corridas y reinicios a propósito (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:88-95`) | `TBD (owner: TBD)` |
| B1/B3 · Edge y Outlook web | S | El doble factor se completa fuera de la aplicación | El código no pide ni lee el código de verificación (`PlaywrightOutlookBrowser.cs:41-45`; `Specs/especificacion-fon-prebel.md:1795-1801`) | — |
| B1/B3 · Edge y Outlook web | D | Dos usos simultáneos del mismo perfil de Edge | Un semáforo de un puesto serializa la tanda de envío y el chequeo de conexión (`src/FonPrebel/Application/Services/OutlookProfileLock.cs:5-9`); dos intentos de ingreso como máximo y luego se detiene el envío (`src/FonPrebel/Application/Services/OutlookSessionService.cs:29-30`, `:201`) | — |
| B3 · Envío saliente | I | Un jubilado recibe el PDF de otro | Cada destinatario se procesa con su propio `BatchRecipient.PdfPath` (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:42`), que se adjunta con el archivo de ese destinatario (`PlaywrightOutlookBrowser.Send.cs:212-227`); el PDF va cifrado con la cédula sin puntos (`src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:252-256`) | `TBD (owner: TBD)`; el uso de la cédula como contraseña debe validarse con el banco (`Specs/especificacion-fon-prebel.md:751-753`) |
| B3 · Envío saliente | R | El envío se marca como hecho sin acuse del destinatario | El estado `ENVIADO` se escribe cuando el navegador confirma el envío y queda su línea en la bitácora (`src/FonPrebel/Application/Services/EmailSendingService.cs:326-330`); no hay acuse del destinatario | `TBD (owner: TBD)` |
| B1 · Bitácoras en disco | I | Las bitácoras llevan el correo del destinatario, la cuenta y la cédula de las incongruencias | Redacción de la contraseña antes de registrar (`src/FonPrebel/Application/Services/OutlookSessionService.cs:127-134`, `:359-366`); la composición no recibe secretos (`src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:17-19`) | `TBD (owner: TBD)`; el detalle de lo que sí queda escrito está en [`./data-classification.md`](./data-classification.md) (§5) |
| B1 · Bitácoras en disco | T | Alguien edita o borra un `.log` por fuera de la aplicación | Ninguna protección de integridad; el vaciado desde la aplicación pasa por su propio escritor (`FonPrebelLogging.cs:36-40`) | `TBD (owner: TBD)` |

**Leyenda:** S Spoofing · T Tampering · R Repudiation · I Information disclosure · D Denial of service ·
E Elevation of privilege.

## 3. Open questions

| Pregunta | Valor | Owner |
|---|---|---|
| Controles que se esperan para el perfil de Edge de Outlook y para las copias de trabajo (`Respaldo`, temporales) | `TBD (owner: TBD)` | sin definición en el código ni en la especificación |
| Validación del ámbito DPAPI `CurrentUser` con TI | `TBD (owner: TBD)` | `DpapiCredentialProvider.cs:12` |
| Si la contraseña de los PDF (la cédula) satisface las políticas del banco | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:751-753` |
| Si se firma el contenido de los libros de entrada o basta la huella SHA-256 | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:3050-3056` (Anexo F.4) |
| Qué hacer con la información personal que hoy queda en las bitácoras | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:980-981` y `:1849-1853` |
| Comportamiento esperado si la base central de inicio de sesión no está disponible | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2273-2274` |

---
title: Correo — envío por Outlook web y seguimiento de la conexión
owner: TBD
sources:
  - src/FonPrebel/Application/Services/Email*.cs
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Application/Services/OutlookProfileLock.cs
  - src/FonPrebel/Application/Services/ConnectionMonitor*.cs
  - src/FonPrebel/Application/Services/ConnectionStatePolicy.cs
  - src/FonPrebel/Application/Interfaces/IEmail*.cs
  - src/FonPrebel/Application/Interfaces/IOutlook*.cs
  - src/FonPrebel/Application/Interfaces/IConnectionProbe.cs
  - src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs
  - src/FonPrebel/Infrastructure/Outlook/**
  - src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs
  - src/FonPrebel/Infrastructure/Security/EmailCredentialService*.cs
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Domain/Entities/EmailConfiguration.cs
  - src/FonPrebel/Domain/Enums/EmailSessionState.cs
  - src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.*Email*.cs
  - src/FonPrebel/App.xaml.cs
  - tests/FonPrebel.Tests/Outlook/**
  - tests/FonPrebel.Tests/Connections/**
  - Specs/especificacion-fon-prebel.md
verified: 07804d0
status: current
---

# Correo

Capacidad de **envío de correos por Microsoft Edge con Outlook web** (no hay SMTP: `Specs/especificacion-fon-prebel.md:1776-1781`) y de **seguimiento de la conexión del correo** en la pantalla Conexiones. La usan:

- El **analista**, en la tarjeta «Correo y credenciales» de Configuración (cuenta y contraseña, `EmailSettingsViewModel.CardTitle`, `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:22-28`), en la tarjeta «Correo» de Conexiones (`src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs:28`, `src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:33-43`) y en la fase 4 de Ejecución (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.EmailSend.cs:55-73`).
- La **fase 4 de Ejecución**, que delega la tanda en `EmailSendingService` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:63,124-131`).

Casos de uso (una línea cada uno):

1. Guardar la cuenta y la contraseña del correo activo, cifrada con DPAPI, y eliminarlo sin borrar la fila ([datos](data.md)).
2. Comprobar la conexión del correo —automáticamente cada `Connections.AutoCheckMinutes` (valor confirmado `2`, `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:47,88-90`) o a mano— abriendo Edge y validando la sesión real de Outlook ([flujos](flows.md)).
3. Ingresar a Outlook web con la cuenta y la contraseña guardadas, atender la verificación en dos pasos en la ventana de Edge, con dos intentos de ingreso como máximo (`OutlookSessionService.MaxSignInAttempts`, `src/FonPrebel/Application/Services/OutlookSessionService.cs:30,201`).
4. Enviar un correo por jubilado pendiente, con su PDF adjunto, y dejar en la base el estado de cada destinatario en el momento (`src/FonPrebel/Application/Services/EmailSendingService.cs:16-22`).

> Inferred: la capacidad existe porque el banco no habilitó SMTP ni relay para la aplicación y se acordó usar Edge con Outlook web como «trampilla» (`Specs/especificacion-fon-prebel.md:1776-1781`).

## Componentes (C4 nivel 3)

```mermaid
flowchart TB
    subgraph app["FonPrebel.exe"]
        subgraph pres["Presentación"]
            cfg["Tarjeta «Correo y credenciales»<br/>EmailSettingsViewModel"]
            conn["Conexiones<br/>ConnectionsViewModel"]
            exe["Ejecución · fase 4<br/>ExecutionViewModel"]
        end
        subgraph srv["Servicios de aplicación"]
            send["EmailSendingService"]
            sess["OutlookSessionService"]
            lock["OutlookProfileLock"]
            mon["ConnectionMonitor"]
        end
        subgraph infra["Infraestructura"]
            probe["EmailConnectionProbe"]
            check["OutlookSessionConnectionCheck"]
            cred["EmailCredentialService"]
            store["EmailSettingsStore"]
            pw["PlaywrightOutlookBrowserFactory"]
        end
    end
    cfg -->|"lee y guarda"| store
    conn -->|"CheckNowAsync"| mon
    exe -->|"SendBatchAsync"| send
    send -->|"EnsureSessionAsync"| sess
    send -->|"toma el perfil"| lock
    send -->|"envía un correo"| pw
    mon --> probe --> check
    check -->|"TryEnter"| lock
    check -->|"EnsureSessionAsync"| sess
    sess -->|"login DPAPI"| cred --> store
    sess -->|"abre ventana"| pw
    store --> db[("FonPrebel.db<br/>EmailConfiguration")]
    pw --> edge["Microsoft Edge (canal msedge)<br/>Outlook web (externo)"]
```

| Componente | Responsabilidad | Código |
|---|---|---|
| `EmailSendingService` | Fase 4: valida correo activo y sesión, arma la lista de pendientes, envía uno por uno, persiste cada estado y avisa a la pantalla | `src/FonPrebel/Application/Services/EmailSendingService.cs:31`; `src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:13-16` |
| `OutlookSessionService` | Motor de la sesión de Outlook: abre Edge con el perfil persistente, inspecciona, completa cuenta y contraseña, espera el doble factor y anota `ACTIVA`/`CADUCADA` | `src/FonPrebel/Application/Services/OutlookSessionService.cs:27` |
| `OutlookProfileLock` | Un solo uso del perfil de Edge a la vez (tanda de envío o comprobación de conexión) | `src/FonPrebel/Application/Services/OutlookProfileLock.cs:10-22` |
| `EmailConnectionProbe` | Sonda del destino «Correo» (`Key = "email"`): lee el correo activo y delega en la comprobación real, reestampando el resultado con la clave y el nombre del destino | `src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs:22-34,79-126` |
| `OutlookSessionConnectionCheck` | Comprobación real: valida la sesión por el motor de sesión con tope de 2 minutos; si la tanda tiene el perfil, lee el estado guardado sin abrir Edge | `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:33,58,89-176` |
| `EmailCredentialService` | Lee el login activo descifrando la contraseña en memoria; delega las escrituras en `EmailSettingsStore` | `src/FonPrebel/Infrastructure/Security/EmailCredentialService.cs:21,45-89`; `src/FonPrebel/Infrastructure/Security/EmailCredentialService.Registration.cs:13-27` |
| `EmailSettingsStore` | Único camino que lee y escribe la tabla `EmailConfiguration` (cifrado DPAPI y regla de un solo correo activo) | `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:19`; `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:27-159` |
| `PlaywrightOutlookBrowserFactory` / `PlaywrightOutlookBrowser` | Único código con Playwright: abre Edge (`msedge`), inspecciona la ventana, teclea credenciales y arma/envía cada correo | `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:13-25,47-53`; `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Send.cs:26,105-183` |
| `ConnectionMonitor` | Rechequeo en segundo plano de los dos destinos (archivos y correo), mini-log acotado a 30 entradas por destino y comprobación manual | `src/FonPrebel/Application/Services/ConnectionMonitor.cs:27-30,178-192`; `src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:13-90` |
| `ConnectionStatePolicy` | Único dueño de la decisión verde/rojo/gris de una comprobación (hoy paso directo, sin umbral de lentitud) | `src/FonPrebel/Application/Services/ConnectionStatePolicy.cs:15-28` |
| `ConnectionsViewModel` + `ConnectionsView` | Tarjeta «Correo»: punto de estado, último intento, botón «Comprobar conexión» y mini-log | `src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:94-113`; `src/FonPrebel/Presentation/Views/ConnectionsView.xaml:144-161` |
| `EmailSettingsViewModel` | Tarjeta «Correo y credenciales»: dos campos (Correo y Contraseña), leyenda «sin correo» y eliminación | `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:22-28,84-135` |
| `ExecutionViewModel` (fase 4) | Botón «Enviar correos», lista de progreso, aviso del doble factor y resultado de la fase | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.EmailSend.cs:55-73`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:63-170` |

Nota de ubicación: `OutlookSessionService.cs` y `OutlookProfileLock.cs` viven en `Application/Services/` (no en `Infrastructure/Outlook/`), y `EmailSettingsStore*.cs` en `Infrastructure/Database/` (`src/FonPrebel/App.xaml.cs:65-88`).

## Dependencias externas

- **Microsoft Edge instalado en la máquina** (canal `msedge`, ventana visible, sin descargar otro navegador): `PlaywrightOutlookBrowser.EdgeChannel`, `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:52-53,280-286`; `Specs/especificacion-fon-prebel.md:1785-1786`.
- **Outlook web** (`https://outlook.office.com/mail/`): `PlaywrightOutlookBrowser.OutlookMailUrl`, `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:49-50`; los selectores prueban candidatos en español e inglés (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:61-114`; `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Send.cs:8-24`).
- **Playwright** (`Microsoft.Playwright`): único archivo de la aplicación que lo usa (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:28-45`); versión declarada en `src/FonPrebel/FonPrebel.csproj:15-32`.
- **La tarjeta local de correo**: la forman la tabla `EmailConfiguration` (`src/FonPrebel/Domain/Entities/EmailConfiguration.cs:5-22`) y los campos Correo y Contraseña de Configuración (`src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:45-57`). Su modelo de datos está en [datos](data.md) y las reglas de la tarjeta en [configuración](../../operations/config.md).
- **Perfil de Edge de la aplicación** (`%LOCALAPPDATA%\FonPrebel\Edge\Outlook`): carpeta persistente que conserva la sesión entre corridas y reinicios (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:93-94`; `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:121-130`).
- **Base SQLite local** (`EmailConfiguration`) y **bitácoras** (`ejecucion.log`, `errores.log`): ver [contenedores](../../architecture/c4-containers.md) y [errores](../../operations/errors.md).

## Depende de / la usan

- **Usa**: `IBatchRecipientService` para leer y actualizar el estado de envío de los destinatarios del lote (`src/FonPrebel/Application/Services/EmailSendingService.cs:36,115,223,305`); `IEmailSettingsStore` y `IEmailCredentialService`; `AppConfiguration` para `Connections.AutoCheckMinutes` (`src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:121-141`); el catálogo de fases (`PhaseSubprocess`).
- **La usan**: la fase 4 de Ejecución (`ExecutionViewModel.RunEmail.cs:63,125`); la pantalla Conexiones y la oferta posterior al guardado en Configuración (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.ConnectionOffer.cs:39-74`; `src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:282-286`).
- **Datos que no le pertenecen**: el estado de envío de cada destinatario vive en `BatchRecipient` (`src/FonPrebel/Domain/Entities/BatchRecipient.cs:28`), entidad del feature [lotes](../lotes/data.md).

> Inferred: el envío de un correo por jubilado es la fase 4 del proceso de cobro; su contrato de entrada es la lista de destinatarios con PDF generado y correo (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:117-152`) y su salida es el estado persistido de cada uno ([flujos](flows.md)).

## Verificación

La suite cubre esta capacidad sin abrir Edge: el motor de sesión y el envío usan dobles de `IOutlookBrowser` (`tests/FonPrebel.Tests/Outlook/OutlookSessionServiceTests.cs:22-271`; `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:20-310`); la comprobación de conexión y el bloqueo del perfil, `tests/FonPrebel.Tests/Connections/OutlookConnectionCheckTests.cs:36-291` y `tests/FonPrebel.Tests/Outlook/EmailSendProfileLockTests.cs:20`; la tarjeta y el almacén, `tests/FonPrebel.Tests/Configuration/EmailCardSettingsTests.cs:27-315` y `tests/FonPrebel.Tests/Configuration/EmailSettingsStoreTests.cs:34-279`.

## Open questions

- Propietario y procedimiento para instalar y actualizar Microsoft Edge en el equipo del analista — `TBD (owner: TBD)` (ver [contenedores](../../architecture/c4-containers.md)).
- Según la especificación, con el proxy activado las pruebas de correo deben hacerse a través de él (`Specs/especificacion-fon-prebel.md:846-847`); no se encontró consumidor de `Mail.ProxyEnabled`/`Mail.ProxyText` en el código de correo ni en el lanzamiento de Edge (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:280-286`). ¿El proxy debe aplicarse a Edge o queda fuera de alcance? — `TBD (owner: TBD)`.
- El asunto y el cuerpo del correo son provisionales (`EmailSendText.ProvisionalSubject`, `src/FonPrebel/Application/Services/EmailSendText.cs:40-55`); el texto definitivo — `TBD (owner: TBD)`.
- Los selectores de envío de Outlook web están «pendientes de confirmar en la primera corrida real» (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Send.cs:11-16`); su confirmación — `TBD (owner: TBD)`.
- `IEmailCredentialService.SaveAsync`, `DeleteAsync` y `CountAsync` no tienen consumidor en producción (la pantalla usa `IEmailSettingsStore` directamente); ¿son API prevista o código muerto? — `TBD (owner: TBD)` (`src/FonPrebel/Infrastructure/Security/EmailCredentialService.Registration.cs:15-25`; `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:96-152`).

## Ver también

[Datos](data.md) · [Estados](states.md) · [Flujos](flows.md) · [Configuración](../../operations/config.md) · [Clasificación de datos](../../security/data-classification.md) · [Autenticación](../../security/auth.md) · [Errores](../../operations/errors.md) · [Contenedores](../../architecture/c4-containers.md) · [Lotes — datos](../lotes/data.md) · [Lotes — flujos](../lotes/flows.md)

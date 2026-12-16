---
title: 0005 — Configuración sin valores inventados y secreto único cifrado con DPAPI
owner: TBD
sources:
  - src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs
  - src/FonPrebel/Application/Validation/**
  - src/FonPrebel/Application/Services/ConfigurationReadinessGate.cs
  - src/FonPrebel/Infrastructure/Security/**
  - src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Domain/Entities/AppConfiguration.cs
  - src/FonPrebel/Domain/Entities/EmailConfiguration.cs
  - src/FonPrebel/Presentation/ViewModels/SettingsViewModel*.cs
  - src/FonPrebel/Presentation/ViewModels/Config/**
verified: 07804d0
status: current
---

# 0005. Configuración sin valores inventados y secreto único cifrado con DPAPI

- **Status:** accepted
- **Date:** `TBD (owner: TBD)`
- **Deciders:** `TBD (owner: TBD)`
- **Affects:** [lotes](../features/lotes/README.md), [planilla](../features/planilla/README.md), [correo](../features/correo/README.md)

## Context

La configuración se administra desde la pantalla Configuración y se guarda en SQLite; **no se usa un archivo
`.env`** (`Specs/especificacion-fon-prebel.md:447-465`). La lista de parámetros es una propuesta pendiente de
confirmación y **ningún parámetro tiene un valor por defecto inventado**: los valores reales los entregan TI y el
analista (`Specs/especificacion-fon-prebel.md:467-472`). La tabla del §2.9.1 fija además dónde vive cada
parámetro: el proxy y el tiempo máximo de espera por envío en `AppConfiguration`, la cuenta y la contraseña en
`EmailConfiguration` (`Specs/especificacion-fon-prebel.md:474-495`). La contraseña es el único secreto y se cifra
con DPAPI antes de guardarse (`Specs/especificacion-fon-prebel.md:110-112`,
`Specs/especificacion-fon-prebel.md:631-650`).

La decisión quedó registrada como **D5** en `docs/diseno/04-configuracion.md` (hoy puntero:
[../diseno/04-configuracion.md](../diseno/04-configuracion.md); texto original en el historial de git, `07804d0`).

## Decision

- **Un solo lugar editable:** todos los parámetros se editan en la pantalla Configuración y se persisten en la
  base local; el proyecto no incluye paquetes de configuración externos ni archivos `appsettings*.json`
  (`Specs/especificacion-fon-prebel.md:449-452`; ver [Configuración](../operations/config.md)).
- **Nada se inventa:** `AppConfiguration.Value` nulo significa «pendiente de configurar» y la pantalla lo muestra
  vacío; sólo se siembran los dos valores que el spec confirma —`Connections.AutoCheckMinutes` = `"2"` y
  `Database.WalEnabled` = `"true"`— (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:7-17`;
  `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:9-11,84-93`;
  `Specs/especificacion-fon-prebel.md:493`).
- **Qué parámetro vive dónde** sigue la tabla del §2.9.1: proxy y tiempo de espera por envío en `AppConfiguration`;
  cuenta, contraseña y estado de la sesión en `EmailConfiguration`
  (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:19-79`;
  `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:22-46`; `Specs/especificacion-fon-prebel.md:479-490`).
- **Reglas de obligatoriedad y validación por campo:** si falta un parámetro obligatorio o es inválido, la
  operación afectada **no arranca** y el mensaje nombra el parámetro; la aplicación no asume valores
  (`Specs/especificacion-fon-prebel.md:520-522`). El botón Guardar sólo se habilita con un cambio real y un
  guardado incompleto se persiste tras un modal de advertencia
  (`Specs/especificacion-fon-prebel.md:538-555`); el botón INICIAR depende de un gate único
  (`src/FonPrebel/Application/Services/ConfigurationReadinessGate.cs:3-32`). El catálogo de validadores y mensajes
  está en [Configuración](../operations/config.md) y [Errores](../operations/errors.md).
- **Proxy sin credenciales propias:** el interruptor apaga o enciende el campo de texto y, encendido, el texto es
  obligatorio; no lleva usuario ni contraseña (`Specs/especificacion-fon-prebel.md:525-537`).
- **Un solo secreto cifrado:** la contraseña del correo se guarda cifrada con DPAPI en ámbito `CurrentUser` y una
  entropía fija de la aplicación; se descifra bajo demanda y sólo en memoria, y ningún mensaje o bitácora incluye
  el secreto (`src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:7-25`;
  `Specs/especificacion-fon-prebel.md:633-647`). Los parámetros que no son secretos se guardan sin cifrar
  (`Specs/especificacion-fon-prebel.md:514-515`).
- **Lo que no es configuración editable:** las reglas de negocio y la estructura de las cinco fases, las columnas a
  copiar y la llave del cruce, y los datos de los jubilados (`Specs/especificacion-fon-prebel.md:497-503`).

**Historia retirada:** la tarjeta «Credenciales» con contraseña anterior, nueva y confirmación se retiró en la
versión 0.17 (`Specs/especificacion-fon-prebel.md:664-668`), y el servidor, puerto, seguridad y remitente se
retiraron en la 0.31 porque con Edge y Outlook web no hay SMTP (`Specs/especificacion-fon-prebel.md:654-656`,
`Specs/especificacion-fon-prebel.md:476-482`).

## Alternatives considered

| Option | Why not |
|---|---|
| Un archivo `.env` o de configuración junto al ejecutable | Un solo lugar para todo y editable sin recompilar; un `.env` incluido en el compilado no sería editable sin recompilar, y junto al ejecutable podría exigir permisos de administrador (`Specs/especificacion-fon-prebel.md:447-465`) |
| Cifrar toda la base SQLite con DPAPI | La protección DPAPI de la credencial no cifra toda la base: los permisos del archivo y la protección de los datos personales se evalúan por separado; la única contraseña que se cifra es la del correo (`Specs/especificacion-fon-prebel.md:648-650`, `Specs/especificacion-fon-prebel.md:654-656`) |
| Proxy con usuario y contraseña | El analista indicó que no se necesita; si en el futuro se exigiera, sería otro secreto cifrado con DPAPI agregado en una versión posterior (`Specs/especificacion-fon-prebel.md:534-537`) |
| Asumir valores por defecto para los parámetros que TI no ha confirmado | Ningún parámetro tiene un valor por defecto inventado: si falta un obligatorio o es inválido, la operación afectada no arranca (`Specs/especificacion-fon-prebel.md:469-472`, `Specs/especificacion-fon-prebel.md:520-522`) |
| Tarjeta «Credenciales» con contraseña anterior, nueva y confirmación | Retirada en la versión 0.17; hoy los datos de acceso se editan en la tarjeta «Correo y credenciales» (`Specs/especificacion-fon-prebel.md:664-668`; `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:8-25`) |
| Que el analista teclee la cuenta y la contraseña en cada corrida | La aplicación escribe la cuenta y la contraseña guardadas en la pantalla de ingreso: el analista no tiene que tipearlas de nuevo mientras la sesión siga activa (`Specs/especificacion-fon-prebel.md:1791-1794`) |

El resto de las decisiones de configuración (qué tabla guarda cada parámetro, qué campos son obligatorios) no tiene
una alternativa formal registrada: `TBD (owner: TBD)`.

## Consequences

- **Good:** la aplicación nunca opera con un valor inventado: un parámetro sin confirmar queda nulo y la operación
  que lo necesita no arranca, con un mensaje que nombra el parámetro
  (`Specs/especificacion-fon-prebel.md:520-522`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:84-93`).
- **Good:** la falta de correo o de carpeta de PDFs no bloquea el proceso: esas fases quedan inactivas y se dice
  con qué leyenda (`Specs/especificacion-fon-prebel.md:731-735`).
- **Bad:** mientras TI y el analista no entreguen los valores reales, las fases 4 y 5 no se pueden probar de verdad
  (ver [Configuración](../operations/config.md)).
- **Bad:** el ámbito DPAPI `CurrentUser` ata el secreto al perfil de Windows: si cambia el usuario o el perfil deja
  de estar disponible, la credencial puede no recuperarse y hay que volver a configurarla, sin perder el historial
  operativo (`Specs/especificacion-fon-prebel.md:639-646`).
- **Bad:** la base local no está cifrada; las cédulas y los correos de los jubilados quedan protegidos sólo por los
  permisos del archivo (ver [Clasificación de datos](../security/data-classification.md)).
- **Follow-ups:** definir el formato y el tipo de proxy con TI; confirmar la política de contraseñas de los PDFs
  (`Specs/especificacion-fon-prebel.md:2173-2176`).

## Open questions

- Valores reales de las rutas, hojas, carpeta de salida, carpeta de descartados y proxy — `TBD (owner: TBD)`.
- Tipo de proxy (HTTP, SOCKS u otro) y formato del campo de texto — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2175-2176`).
- Quién configura `Mail.SendTimeoutSeconds`, `Database.BusyTimeoutMs` y `Database.WalEnabled`, que tienen clave
  registrada y no tienen campo en pantalla — `TBD (owner: TBD)`
  (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:55-62`).
- El comentario de `DpapiCredentialProvider` dice que el ámbito `CurrentUser` «todavía debe validarse con TI»,
  mientras que el §5.2 lo da por confirmado en la versión 0.31: cuál de los dos textos queda vigente —
  `TBD (owner: TBD)` (`src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:12`;
  `Specs/especificacion-fon-prebel.md:2167-2170`).
- `AppConfiguration.UpdatedBy` existe en la entidad pero ningún camino lo escribe — `TBD (owner: TBD)`
  (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:22-23`; ver [Configuración](../operations/config.md)).

## Ver también

[Configuración](../operations/config.md) · [Autenticación y autorización](../security/auth.md) ·
[Clasificación de datos](../security/data-classification.md) · [Errores y bitácoras](../operations/errors.md) ·
[correo](../features/correo/README.md) · [0002 — Modelo de datos](0002-modelo-de-datos-sqlite-ef-core.md) ·
[Glosario](../glossary.md)

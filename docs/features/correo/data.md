---
title: Correo — modelo de datos
owner: TBD
sources:
  - src/FonPrebel/Domain/Entities/EmailConfiguration.cs
  - src/FonPrebel/Domain/Entities/BatchRecipient.cs
  - src/FonPrebel/Domain/Enums/EmailSessionState.cs
  - src/FonPrebel/Domain/Enums/SendStatus.cs
  - src/FonPrebel/Infrastructure/Database/AppDbContext.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/UtcDateTimeToTextConverter.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/EnumTextConversion.cs
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Infrastructure/Database/Migrations/20261214210324_EmailCardAndDeletedRow.cs
  - src/FonPrebel/Infrastructure/Database/Migrations/20261215120000_AddEmailCc.cs
  - src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs
  - src/FonPrebel/Application/Validation/EmailSettingsValidation.cs
  - src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs
  - tests/FonPrebel.Tests/Configuration/EmailSettingsStoreTests.cs
  - tests/FonPrebel.Tests/DatabaseSchemaTests.cs
verified: 07804d0
status: current
---

# Modelo de datos

La capacidad **correo** es dueña de una sola tabla: `EmailConfiguration` (`src/FonPrebel/Domain/Entities/EmailConfiguration.cs:5-22`; `DbSet<EmailConfiguration>`, `src/FonPrebel/Infrastructure/Database/AppDbContext.cs:26`). Guarda una fila por cada correo que se haya puesto en la aplicación —trazabilidad— y una sola fila activa a la vez (`src/FonPrebel/Domain/Entities/EmailConfiguration.cs:9-17`).

Los **estados de envío de cada jubilado no pertenecen a esta capacidad**: `BatchRecipient.SendStatus` y sus columnas acompañantes viven en `BatchRecipient`, entidad del feature [lotes](../lotes/data.md) (`src/FonPrebel/Domain/Entities/BatchRecipient.cs:19-43`). Aquí sólo se documenta el enum `SendStatus` que esta capacidad escribe, en [estados](states.md). La clasificación de la contraseña, DPAPI y demás datos sensibles está en [clasificación de datos](../../security/data-classification.md); no se repite aquí.

## Diagrama

```mermaid
erDiagram
    EmailConfiguration {
        int Id PK "autoincremento; una fila por cada correo puesto"
        string Account "cuenta de Outlook web; nula si la fila quedó sin cuenta"
        blob PasswordCipher "contraseña cifrada con DPAPI; nula si no hay secreto"
        string Cc "copia visible (CC); una o varias direcciones separadas por ; o ,; nula sin copia"
        datetime PasswordUpdatedAtUtc "UTC ISO-8601; nula sin secreto"
        bool IsActive "1 sólo en el correo activo; índice único filtrado"
        string SessionState "ACTIVA o CADUCADA; nula sin comprobar"
        datetime SessionCheckedAtUtc "UTC ISO-8601; última comprobación de sesión"
        datetime UpdatedAtUtc "UTC ISO-8601; última actualización de la fila"
    }
```

`EmailConfiguration` no tiene claves foráneas ni relaciones con otras tablas: el modelo (`src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:189-224`) no declara ninguna relación para esta entidad.

El índice único filtrado `IX_EmailConfiguration_IsActive` (`WHERE "IsActive" = 1`) es lo que garantiza en la base que no haya dos correos activos (`src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs:21-24,46-49`); se creó en la migración `20261214210324_EmailCardAndDeletedRow`, que además retiró `Host`, `Port`, `Security` y `SenderAddress` y la restricción `CK_EmailConfiguration_SingleRow` (`src/FonPrebel/Infrastructure/Database/Migrations/20261214210324_EmailCardAndDeletedRow.cs:24-39,49-74`). Las fechas se guardan como `TEXT` ISO-8601 en UTC (`src/FonPrebel/Infrastructure/Database/Configurations/UtcDateTimeToTextConverter.cs:11-19`; `ModelConventions`, mismo directorio) y las enumeraciones como `TEXT` con el nombre del valor (`src/FonPrebel/Infrastructure/Database/Configurations/EnumTextConversion.cs:7-14`).

## Diccionario de datos

| Entity.field | Type | Meaning | Valid values | Units / precision | Written by |
|---|---|---|---|---|---|
| `emailconfiguration.Id` | `INTEGER` PK, autoincremento | Identificador y orden de alta de cada fila de correo configurado | entero ≥ 1 | — | SQLite al insertar la fila nueva (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:91-114`; `EmailConfigurationEntityConfiguration.cs:34`) |
| `emailconfiguration.Account` | `TEXT`, nulo | Cuenta de correo con la que se ingresa a Outlook web | Vacío/nulo (sin correo activo) o dirección de correo válida; se guarda recortada | — | `EmailSettingsStore.WriteAsync` (`EmailSettingsStore.Saving.cs:34,102`), invocado desde `EmailSettingsViewModel.SaveAsync` (`EmailSettingsViewModel.cs:96-135`); validación en `EmailSettingsValidation.ValidateAccount` (`src/FonPrebel/Application/Validation/EmailSettingsValidation.cs:25-35`) |
| `emailconfiguration.PasswordCipher` | `BLOB`, nulo | Contraseña de la cuenta cifrada con DPAPI `CurrentUser` | Bytes cifrados de DPAPI, o `NULL` si la fila no tiene secreto | bytes | `EmailSettingsStore.WriteAsync` vía `ICredentialProvider.Protect` (`EmailSettingsStore.Saving.cs:54-66`); se pone en `NULL` en `MarkInactive` (`EmailSettingsStore.Saving.cs:151-157`). Detalle de DPAPI en [clasificación de datos](../../security/data-classification.md) |
| `emailconfiguration.Cc` | `TEXT`, nulo | Direcciones de copia visible (CC) del correo activo (spec 0.34, §2.9.3 r7) | Una o varias direcciones separadas por `;` o `,`, o `NULL` sin copia | Texto | `EmailSettingsViewModel` vía `EmailSettingsStore.WriteAsync` (`EmailSettingsStore.Saving.cs`); la migración `20261215120000_AddEmailCc` agrega la columna (nula en filas previas); `MarkInactive` la limpia |
| `emailconfiguration.PasswordUpdatedAtUtc` | `TEXT` (UTC ISO-8601), nulo | Momento del último cambio del secreto | fecha UTC o `NULL` | ISO-8601 «O» | `EmailSettingsStore.WriteAsync` al escribir contraseña nueva (`EmailSettingsStore.Saving.cs:74-76`); se limpia en `MarkInactive` (`:151-157`) |
| `emailconfiguration.IsActive` | `INTEGER` (bool), NOT NULL | Marca la fila del correo activo; el índice único filtrado admite una sola | `0` o `1`; como máximo una fila con `1` | — | Alta: `EmailSettingsStore.WriteAsync` (`EmailSettingsStore.Saving.cs:103`). Baja: `MarkInactive` (`:151-157`), invocado por `DeleteAsync` (`EmailSettingsStore.cs:103-136`), `DeactivateAsync` (`Saving.cs:128-145`) y el cambio de cuenta (`Saving.cs:95-98`) |
| `emailconfiguration.SessionState` | `TEXT`, nulo | Veredicto de la última comprobación de la sesión de Outlook | `ACTIVA`, `CADUCADA` o `NULL` (sin comprobar) | — | `EmailSettingsStore.UpdateSessionStateAsync` (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:185`), invocado por `OutlookSessionService.MarkSessionAsync` (`src/FonPrebel/Application/Services/OutlookSessionService.cs:315-322`). Se limpia al guardar contraseña nueva de la misma cuenta (`EmailSettingsStore.Saving.cs:78-81`) |
| `emailconfiguration.SessionCheckedAtUtc` | `TEXT` (UTC ISO-8601), nulo | Momento en que se comprobó la sesión | fecha UTC o `NULL` | ISO-8601 «O» | `EmailSettingsStore.UpdateSessionStateAsync` (`EmailSettingsStore.cs:186`), invocado desde `OutlookSessionService.cs:322`; se limpia con la contraseña nueva (`EmailSettingsStore.Saving.cs:80`) |
| `emailconfiguration.UpdatedAtUtc` | `TEXT` (UTC ISO-8601), NOT NULL | Momento de la última actualización de la fila | fecha UTC | ISO-8601 «O» | `WriteAsync` (`EmailSettingsStore.Saving.cs:106`), `MarkInactive` (`:155`) y `UpdateSessionStateAsync` (`EmailSettingsStore.cs:187`) |

## Adjunto del correo

El PDF que se adjunta a cada correo es el que `BatchRecipient.PdfPath` guarda en el feature
[lotes](../lotes/data.md#rutas-de-los-pdfs): `Salida\<AAAA>\<MM>\<código del lote>\<nombre del jubilado>.pdf`
(S111 y S112, spec 0.41). El nombre del archivo sale del `NOMBRE ASOCIADO` de la PLANILLA —saneado para Windows,
recortado a 100 caracteres con la extensión y con ` (2)`, ` (3)`… si ya existe— y el servicio de envío lo adjunta con
ese mismo nombre (`Path.GetFileName` de la ruta). La contraseña del PDF sigue siendo la cédula, no el nombre.

## Correo del destinatario e intentos de envío

- **Validación del correo (S115, §2.30 r25).** Al registrar los destinatarios, la dirección de la columna de
  correo se recorta y se valida con el mismo criterio de la tarjeta de correo (`System.Net.Mail.MailAddress` y
  coincidencia exacta de la dirección). Si está vacía queda nula y se muestra como «Omitido: sin correo»; si tiene
  formato inválido se conserva el valor escrito recortado con el motivo «correo no válido» en
  `LastErrorMessage`, y el motivo sobrevive a la actualización del PDF. Ninguno de los dos entra en las tandas ni
  en el reintento, no se intenta enviar y no cuenta como fallo (`LastErrorCode` no se escribe).
- **Contador de intentos (S116).** `BatchRecipient.SendAttemptCount` se incrementa en el almacén cada vez que el
  destinatario pasa a `ENVIANDO` (`BatchRecipientStore.UpdateSendAsync`), es decir, al empezar un intento real de
  envío; completarlo en `ENVIADO` o `FALLIDO` no lo vuelve a sumar. Un destinatario con dos o más intentos y sin
  enviar es el que activa la leyenda del segundo intento bajo el play. `LastAttemptAtUtc` sigue registrando la
  hora del último cambio de estado distinto de `PENDIENTE`.
- **Reintento de inciertos (S114).** El reintento del play toma `FALLIDO` e `INCIERTO`, nunca `ENVIADO` ni los
  omitidos. Un `INCIERTO` reintentado que vuelve a quedar sin confirmación conserva `INCIERTO` (con su motivo) y
  nunca se escribe como `ENVIADO`.

## Reglas de escritura

- **Un solo correo activo.** Cuenta nueva o distinta de la activa: la fila activa anterior queda inactiva y sin secreto, y se inserta una fila nueva; la baja y el alta van en una transacción para que el índice filtrado nunca vea dos filas activas (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:17-25,91-114`).
- **Misma cuenta.** Se actualiza esa fila; una contraseña vacía conserva la guardada; una contraseña nueva reemplaza el cifrado y borra el veredicto de sesión (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:68-89`).
- **Cuenta vacía o eliminación.** La fila no se borra: queda inactiva, conserva `Account` y pierde el secreto y su fecha (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:48-51,128-157`; `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:103-136`).
- **La contraseña nunca se lee fuera del almacén.** `EmailCredentialService.FindActiveAsync` es el único lugar que lee `PasswordCipher` para el motor de envío (`src/FonPrebel/Infrastructure/Security/EmailCredentialService.cs:45-99`); `EmailSettingsStore.ReadAsync` lo descifra en memoria sólo para mostrarlo enmascarado en Configuración (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:39-101`).

## Retención

Las filas de `EmailConfiguration` no se borran nunca por código: las eliminaciones las dejan inactivas con su cuenta (`EmailSettingsStore.Saving.cs:151-157`). Cuánto tiempo se conservan y si alguna vez se purgan — `TBD (owner: TBD)`.

## Open questions

- Retención y purga de filas inactivas de `EmailConfiguration` — `TBD (owner: TBD)`.
- `MarkInactive` limpia `PasswordCipher` y `PasswordUpdatedAtUtc`, pero deja `SessionState` y `SessionCheckedAtUtc` en la fila inactiva (`EmailSettingsStore.Saving.cs:151-157`); ¿esos valores históricos deben conservarse o limpiarse? — `TBD (owner: TBD)`.
- `EmailSettingsStore.CountAsync` cuenta cuántos correos se han puesto (`EmailSettingsStore.cs:138-160`), pero no se encontró consumidor en producción; ¿se usará para trazabilidad en pantalla? — `TBD (owner: TBD)`.
- No existe vínculo (clave foránea) entre `EmailConfiguration` y los lotes/destinatarios que se enviaron con ese correo (`AppDbContextModelSnapshot.cs:189-224`); ¿se necesita trazabilidad de con qué correo salió cada lote? — `TBD (owner: TBD)`.

## Ver también

[README](README.md) · [Estados](states.md) · [Flujos](flows.md) · [Configuración](../../operations/config.md) · [Clasificación de datos](../../security/data-classification.md) · [Lotes — datos](../lotes/data.md)

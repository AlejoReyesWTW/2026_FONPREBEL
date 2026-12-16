---
title: Autenticación y autorización
owner: TBD
sources:
  - src/FonPrebel/Presentation/ViewModels/LoginViewModel.cs
  - src/FonPrebel/Presentation/Views/LoginView.xaml
  - src/FonPrebel/Presentation/Navigation/SectionCatalog.cs
  - src/FonPrebel/App.xaml.cs
  - src/FonPrebel/Infrastructure/Security/**
  - Specs/especificacion-fon-prebel.md
verified: 07804d0
status: current
---

# Autenticación y autorización

Estado vigente en `07804d0`: **la aplicación no autentica a nadie**. No hay usuarios del aplicativo, no hay
roles y no hay pantalla de acceso. Lo que existe es una sección reservada, deshabilitada, y el requisito
futuro escrito en la especificación. Este documento registra ese estado tal como está en el código; no
describe un diseño aspiracional.

Contenedores y despliegue: [`../architecture/c4-containers.md`](../architecture/c4-containers.md). Datos
sensibles, secretos y dónde viven: [`./data-classification.md`](./data-classification.md). Amenazas por
frontera de confianza: [`./threat-model.md`](./threat-model.md).

## 1. Flujo de autenticación actual

```mermaid
flowchart LR
    operador[Persona frente al equipo] --> sesion[Sesión de Windows<br/>del perfil del analista]
    sesion --> app[Aplicación FonPrebel]
    app --> sqlite[(SQLite local)]
    app -.-> outlook[Edge con Outlook web<br/>ingreso con la cuenta de correo]
    app -.-> login[Sección Inicio de sesión<br/>deshabilitada]
```

La única barrera de entrada es la sesión de Windows: la aplicación no pregunta nada al abrirse y no hay
comprobación de identidad en ninguna sección.

| Hecho | Evidencia |
|---|---|
| La sección «Inicio de sesión» existe en la navegación con `IsEnabled: false` y va al pie de la barra lateral | `src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:21` y `:25` |
| El modelo de la sección se declara «reservada para la etapa final, no funcional a propósito» y «contra la base central de SQL Server» | `src/FonPrebel/Presentation/ViewModels/LoginViewModel.cs:3` y `:8` |
| La vista es un marcador deliberado: «no hay formulario de acceso y el aplicativo funciona sin él» | `src/FonPrebel/Presentation/Views/LoginView.xaml:14-17` y `:29-31` |
| El modelo se registra en el contenedor de dependencias como cualquier otra sección, sin condición | `src/FonPrebel/App.xaml.cs:120` |
| Al arrancar no hay paso de autenticación: se prepara la base, se siembran claves de configuración, se carga Configuración y se muestra la ventana | `src/FonPrebel/App.xaml.cs:128-166` |

> Inferred: mientras la sección siga deshabilitada, cualquier persona que use ese perfil de Windows puede
> abrir la aplicación y operar todas las secciones habilitadas. Es la consecuencia directa de que la sección
> esté deshabilitada (`SectionCatalog.cs:21`) y de que no exista otra comprobación de acceso en el arranque
> (`App.xaml.cs:128-166`).

## 2. Lo que la especificación fija para el futuro

| Requisito | Origen |
|---|---|
| El inicio de sesión queda **fuera del alcance de la 1.0.0** y postergado | `Specs/especificacion-fon-prebel.md:70` (apartado 1.2) |
| «Esta funcionalidad se desarrolla al final»; todo lo no definido queda pendiente y no debe inventarse | `Specs/especificacion-fon-prebel.md:1092-1094` |
| «Para usar la aplicación, la persona debe iniciar sesión con un usuario. La aplicación debe dejar registro de cada sesión» | `Specs/especificacion-fon-prebel.md:1096-1098` |
| La base central es **SQL Server**, de la empresa, pensada para varios aplicativos; «en planeación. Todavía no existe ni se tiene acceso» | `Specs/especificacion-fon-prebel.md:1102-1105` |
| Uso en este aplicativo: **solo el inicio de sesión**. No se crean tablas de este aplicativo en ella | `Specs/especificacion-fon-prebel.md:1108-1110` |
| La SQLite local no contiene usuarios del aplicativo | `Specs/especificacion-fon-prebel.md:1123` |
| La autenticación se define como un contrato en la capa `Application` (p. ej. `IAuthenticationService`) con su implementación en `Infrastructure` | `Specs/especificacion-fon-prebel.md:1134-1137` |
| La cadena de conexión y las credenciales de servicio no se guardan en texto plano | `Specs/especificacion-fon-prebel.md:1140-1142` |
| Contraseñas de usuario: derivación lenta (Argon2id o PBKDF2-HMAC-SHA256 con ≥ 600.000 iteraciones), sal por usuario, prohibido hash rápido y cifrado reversible, comparación en tiempo constante | `Specs/especificacion-fon-prebel.md:1158-1180` |
| Regla de desarrollo vigente: «No implementar el inicio de sesión hasta que se indique y exista la información de la base central… No inventar tablas, columnas ni roles» | `Specs/especificacion-fon-prebel.md:2338-2341` |

En el código no existe todavía ninguno de esos elementos: `src/FonPrebel/Application/Interfaces/` no declara
ningún contrato de autenticación, `src/FonPrebel/Infrastructure/` no tiene proveedor de SQL Server ni
contexto de la base central, y no hay tabla de usuarios ni de sesiones en la base local (las siete entidades
del modelo son `Batch`, `BatchExecution`, `PhaseExecution`, `BatchRecipient`, `EmailConfiguration`,
`AppConfiguration` y `ExecutionInputFingerprint`; ver `src/FonPrebel/Infrastructure/Database/AppDbContext.cs:18-30`).

## 3. Roles × permisos

**Hoy no hay roles ni permisos.** No existe en el código ninguna comprobación de rol, permiso, perfil o
claim, ni una lista de roles declarada en la especificación (si habrá roles o solo acceso sí o no está
listado como pendiente: `Specs/especificacion-fon-prebel.md:2264`).

| Permiso | Cualquier persona con la sesión de Windows del analista | Evidencia |
|---|---|---|
| Abrir la aplicación y usar todas las secciones habilitadas | sí | No hay comprobación de acceso en el arranque (`src/FonPrebel/App.xaml.cs:128-166`) ni en las secciones (`src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:15-21`) |
| Iniciar sesión en el aplicativo | no aplica: no existe el inicio de sesión | `src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:21` |
| Configurar correo, contraseña, rutas y parámetros | sí | Las secciones se registran sin condición de rol ni de identidad: `src/FonPrebel/App.xaml.cs:114-120` |
| Ejecutar el proceso, cancelar, descartar y enviar correos | sí | Los modelos de ejecución, historial, bitácoras y métricas se registran sin filtro: `src/FonPrebel/App.xaml.cs:114-120` |

Evidencia de la ausencia: la única propiedad llamada `Role` en el repositorio identifica el **papel de un
archivo de entrada** (`Consolidated`, `AnalystFile`), no a una persona
(`src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs:15-16`,
`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:7`).

### 3.1 Registro de sesiones

No existe. La especificación lo exige (`Specs/especificacion-fon-prebel.md:1096-1098`) y deja pendiente
dónde se guarda (`Specs/especificacion-fon-prebel.md:1129`). Lo que sí registra la aplicación es el **usuario
de Windows** en dos columnas (`Batch.CreatedBy`, `src/FonPrebel/Domain/Entities/Batch.cs:24-25`;
`AppConfiguration.UpdatedBy`, `src/FonPrebel/Domain/Entities/AppConfiguration.cs:22-23`), sin relación con
un inicio de sesión del aplicativo.

## 4. Secretos

Hoy no hay ningún secreto de autenticación del aplicativo. El único secreto que la aplicación persiste es la
contraseña de la cuenta de correo, cifrada con DPAPI; su clasificación, ubicación y alcance están en
[`./data-classification.md`](./data-classification.md) (§ Contraseña del correo) y no se repiten aquí.

La especificación deja registrado que una captura compartida contiene una credencial que debe considerarse
expuesta y que conviene cambiar (`Specs/especificacion-fon-prebel.md:680-682`); la contraseña real no debe
escribirse en el spec, documentos, código, repositorio, bitácoras ni archivos de configuración en texto plano
(`Specs/especificacion-fon-prebel.md:678-683`).

Cuando exista la base central, su cadena de conexión y su credencial de servicio se regirán por el apartado
2.10 (`Specs/especificacion-fon-prebel.md:1182-1184`) y no se guardarán en texto plano
(`Specs/especificacion-fon-prebel.md:1140-1142`).

## 5. Open questions

| Pregunta | Valor | Owner |
|---|---|---|
| Fecha en que estará disponible la base central de SQL Server | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2256` |
| Cómo se conecta la aplicación a la base desde el equipo del analista (red, cadena de conexión, credenciales de servicio) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2257-2258` |
| Si habrá roles o solo acceso sí o no | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2264` |
| Esquema de la base central y cómo se relaciona cada usuario con el aplicativo o cliente | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2265-2266` |
| Quién administra la base central y quién puede restablecer contraseñas | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2267-2268` |
| Mecanismo de almacenamiento de contraseñas que imponga la base o el directorio (tiene prioridad sobre el criterio del §2.23.5) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2269-2272` |
| Dónde se guarda el registro de sesiones y qué se guarda de cada una | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:1129` y `:2261-2263` |
| Qué ocurre si la base central no está disponible (se recomienda bloquear el acceso) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2273-2274` |
| Si habrá cierre de sesión por inactividad | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:2275` |
| Permisos efectivos del archivo de la base local y de las bitácoras (los del perfil de Windows; el spec pide validarlos con TI) | `TBD (owner: TBD)` | `Specs/especificacion-fon-prebel.md:301-306` |

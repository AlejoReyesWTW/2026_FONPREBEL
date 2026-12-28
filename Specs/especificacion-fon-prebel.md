# Fon Prebel - Manejo de Pólizas de Jubilados

**Versión 0.74 -- El nombre visible del buzón decide la cuenta de la sesión: no se acepta un «Sí» a ciegas y un buzón de otra cuenta no se usa para enviar**\
**Estado:** Borrador en construcción.\
**Documento base:** Versión 0.73.\
**Fecha de actualización:** 28 de diciembre de 2026.

> Este documento conserva los requisitos funcionales de la versión 0.2 e
> incorpora las decisiones acordadas durante la revisión. Los puntos no
> definidos se mantienen explícitamente como pendientes. No deben ser
> completados mediante suposiciones por el equipo de desarrollo ni por
> agentes de codificación.

------------------------------------------------------------------------

## 1. Resumen

Aplicativo de escritorio para Fon Prebel que automatiza el procesamiento
mensual de pólizas de jubilados: lee el consolidado de la operación y la
planilla que prepara el analista, completa en esa planilla las columnas
de valores de las pólizas, genera un PDF por jubilado, lo envía por
correo electrónico y entrega un informe en Excel de quiénes fueron
notificados y quiénes no.

La aplicación **no arma el consolidado**: no sale a buscar los archivos de
pólizas ni cruza sus columnas. Esa automatización queda postergada y el
alcance de la versión 1.0.0 está en el apartado 1.1.

No es un bot desatendido: un analista opera la aplicación y confirma los
pasos entre fases.

La aplicación se ejecutará en una sola máquina: el equipo del analista.
Los archivos de trabajo (Excel y PDF) viven en rutas locales del equipo
del analista (apartado 2.12): la aplicación los lee y los escribe ahí.
SharePoint queda fuera de la versión 1.0.0 (retirado en la versión 0.32).
La base de datos SQLite será local al equipo y se utilizará
para configuración, historial y seguimiento de lotes y ejecuciones. Los
logs permanecerán en archivos `.log`, no en SQLite. El acceso a datos
se hace con un ORM, sin SQL en texto dentro del código. En una etapa
final se agregará un inicio de sesión validado contra una base de datos
central de la empresa (apartado 2.23).

### 1.1 Alcance de la versión 1.0.0

La versión 1.0.0 lee **dos insumos** y produce hasta cuatro resultados:

1.  **Consolidado 1** (Anexo A): el archivo que arma la operación, con una
    hoja por mes. La aplicación lo lee y no lo modifica.
2.  **Consolidado 2** (Anexo B): la planilla del analista. La aplicación
    completa en ella las columnas CUOTA MENSUAL y TOTAL MENSUAL POLIZA de
    las filas de póliza, y no toca ninguna otra celda ni ninguna otra
    fila.
3.  **PDFs**: una cuenta de cobro por jubilado, si hay una carpeta de
    salida configurada (Fase 3).
4.  **Correo**: el envío de esos PDFs, si el correo está configurado
    (Fase 4), y el informe en Excel de quiénes fueron notificados
    (Fase 5).

Las dos últimas etapas son **opcionales**: el proceso no se bloquea por
falta de correo ni por falta de carpeta de salida. Se ejecuta hasta donde
pueda y dice exactamente dónde se detuvo (apartados 2.24 y Anexo D).

### 1.2 Fuera de alcance, postergado

-   **Armar el consolidado a partir de los archivos de pólizas.** No entra
    en la 1.0.0. El motivo registrado por la operación es que las columnas
    de nombres no coinciden entre esos archivos, de modo que el cruce
    automático todavía no es confiable. Queda para una etapa posterior; el
    detalle de lo que implicaría está en el apartado 5.1 como postergado.
-   **El inicio de sesión contra la base central** (apartado 2.23).

Nada de lo postergado se elimina de esta especificación: queda con su
nombre y su motivo, para que no se implemente por error ni se pierda.

**Retirado en la versión 0.32 — SharePoint.** El acceso a SharePoint (el
antiguo apartado 2.10.3, el 5.9 y el Anexo G) queda fuera del producto:
TI no entregó el Tenant ID ni el Client ID del registro de aplicación, así
que la versión 1.0.0 trabaja con rutas locales en el equipo del analista y
no hay una capa de acceso a la nube prevista.

## 2. Especificación técnica

### 2.1 Tecnología

-   Lenguaje y plataforma: C# .NET.
-   Interfaz: WPF UI original de Lepoco ([repositorio
    oficial](https://github.com/lepoco/wpfui), paquete NuGet
    [WPF-UI](https://www.nuget.org/packages/WPF-UI/)), para que la
    aplicación tenga el aspecto Fluent de una aplicación moderna de
    Windows. No se usan forks ni paquetes de terceros con nombre
    parecido.
-   Patrón de presentación: MVVM (Model-View-ViewModel), aprovechando el
    binding, los comandos y la separación entre interfaz y lógica.
-   Arquitectura: capas sencillas inspiradas en Clean Architecture, sin
    implementar complejidad innecesaria.
-   Paradigma: programación orientada a objetos.
-   Diseño: aplicar SOLID de manera pragmática. No crear interfaces,
    capas, proyectos o patrones si no aportan una responsabilidad o
    desacoplamiento real.
-   Persistencia local: SQLite, integrada mediante una
    biblioteca/paquete NuGet. No requiere instalar ni administrar un
    servidor SQL ni SQL Server Management Studio.
-   ORM: Entity Framework Core, con el proveedor SQLite para la base
    local. Las consultas se escriben en LINQ; no se escribe SQL en
    texto dentro del código (apartado 2.7). La versión de EF Core se
    alinea con la versión de .NET elegida.
-   Base central del inicio de sesión (etapa final): SQL Server,
    accedida también con EF Core mediante un contexto y un proveedor
    independientes de los de la base local (apartado 2.23).
-   Protección de credenciales: DPAPI de Windows para cifrar los
    secretos antes de almacenarlos en SQLite. No almacenar contraseñas
    en texto plano.
-   Lectura y escritura de Excel: **OpenXml SDK**, la librería de Microsoft,
    sin costo, aislada detrás de una interfaz propia para que el resto del
    código no dependa de ella. Se eligió por la prueba de fidelidad del
    Anexo H.2: **ClosedXML se descartó** porque al guardar perdía 227 de 410
    reglas de formato condicional, los resultados en caché de las 5.480
    fórmulas y recortaba la precisión a quince dígitos; OpenXml dejó 100 de
    las 102 partes internas idénticas bit a bit y ninguna diferencia de
    contenido.
-   Logs: archivos `.log` diarios, separados de SQLite.
-   Configuración: se administra desde la pantalla de Configuración y
    se guarda en SQLite (apartado 2.9). No se usa archivo `.env`.
-   Ejecución: una sola máquina, la del analista.
-   Despliegue: se evaluará una publicación autocontenida para Windows y
    un instalador autorizado por TI. La modalidad final depende de las
    políticas del banco.

### 2.2 Arquitectura y responsabilidades

La solución se organizará en capas con responsabilidades claras:

-   **Presentation:** interfaz WPF, Views, ViewModels, comandos y
    recursos visuales. No debe contener lógica de negocio ni acceder
    directamente a Excel, PDF, correo o SQLite.
-   **Application:** casos de uso y coordinación del flujo de las cinco
    fases, lotes y ejecuciones. Orquesta las operaciones mediante
    contratos.
-   **Domain:** entidades, objetos de valor, enumeraciones y reglas de
    negocio propias del proceso.
-   **Infrastructure:** implementaciones técnicas para Excel, PDF,
    correo, archivos, persistencia con EF Core (SQLite y, más adelante,
    SQL Server), seguridad y logging.

Estructura orientativa:

``` text
FonPrebel/
├── Presentation/
│   ├── Views/
│   ├── ViewModels/
│   ├── Commands/
│   └── Resources/
│
├── Application/
│   ├── UseCases/
│   ├── Services/
│   ├── Interfaces/
│   └── DTOs/
│
├── Domain/
│   ├── Entities/
│   ├── Enums/
│   ├── ValueObjects/
│   └── Interfaces/
│
├── Infrastructure/
│   ├── Excel/
│   ├── Pdf/
│   ├── Email/
│   ├── Database/
│   ├── Security/
│   ├── FileStorage/
│   └── Logging/
│
├── Assets/
│   └── (logo de la empresa; ver apartado 2.20)
│
└── FonPrebel.csproj
```

La estructura es una guía inicial; puede ajustarse si existe una razón
técnica concreta, manteniendo las responsabilidades separadas y evitando
sobreingeniería.

### 2.3 POO, interfaces y contratos

-   Aplicar encapsulamiento, abstracción y polimorfismo cuando sean
    útiles.
-   Las interfaces representan contratos de comportamiento entre
    componentes. No son sinónimo de POO ni todos los contratos requieren
    una interfaz.
-   Crear interfaces cuando aporten desacoplamiento real, especialmente
    en integraciones externas y servicios reemplazables.
-   No crear una interfaz por cada clase de manera automática.
-   Las implementaciones deben respetar el comportamiento definido por
    sus contratos.
-   La lógica de negocio y los casos de uso no deben depender
    directamente de bibliotecas concretas de infraestructura.

Interfaces candidatas, sujetas a la necesidad real durante el diseño:

-   `IEmailService`
-   `IExcelReader`
-   `IExcelWriter`
-   `IPdfGenerator`
-   `ICredentialProvider`
-   `IExecutionRepository` o contratos de persistencia equivalentes.

### 2.4 Principios SOLID y simplicidad

Aplicar los cinco principios SOLID sin convertirlos en una obligación de
crear abstracciones innecesarias:

-   **S --- Single Responsibility:** cada clase debe tener una
    responsabilidad clara.
-   **O --- Open/Closed:** permitir incorporar implementaciones sin
    modificar innecesariamente la lógica estable.
-   **L --- Liskov Substitution:** las implementaciones deben respetar
    el contrato de sus abstracciones.
-   **I --- Interface Segregation:** interfaces pequeñas y enfocadas.
-   **D --- Dependency Inversion:** la lógica de alto nivel debe
    depender de abstracciones y no de detalles concretos.

No introducir Mediator, buses, CQRS, repositorios genéricos, fábricas u
otros patrones por moda. Utilizarlos únicamente si un problema concreto
los justifica.

### 2.5 Límite obligatorio de líneas por archivo

**Ningún archivo de código fuente podrá superar las 400 líneas de
código.**

Aplica a clases C#, interfaces, ViewModels, servicios, entidades,
archivos de código asociado a WPF y demás archivos de código fuente.

-   Si un archivo se aproxima al límite, revisar sus responsabilidades y
    dividirlo en componentes coherentes.
-   No dividir clases artificialmente solo para cumplir el número.
-   El límite no obliga a crear clases o archivos innecesarios.
-   Los archivos de documentación, scripts SQL, configuración y recursos
    no son archivos de código fuente sujetos a este límite, salvo que
    posteriormente se defina lo contrario.
-   El código autogenerado por herramientas (migraciones de EF Core,
    `ModelSnapshot` y archivos `.Designer.cs`) queda exceptuado del
    límite y no se edita a mano.

### 2.6 Base de datos SQLite

SQLite será una base de datos local del equipo del analista. Se
utilizará para información operativa que necesita persistencia y
consulta:

-   Configuración de la aplicación.
-   Configuración del correo (cuenta y contraseña cifrada).
-   Las rutas de carpetas y demás parámetros editables.
-   Identificación y estado de los lotes.
-   Historial de ejecuciones.
-   Estado de las fases.
-   Seguimiento de los jubilados incluidos en cada lote.
-   Estado de los envíos de correo y resultados necesarios para reanudar
    o consultar el proceso.

SQLite **no** se utilizará para almacenar los archivos Excel ni los PDF.
Tampoco se utilizará como destino de los logs.

La base de datos no será compartida por varios equipos: será local al
equipo del analista, igual que los archivos Excel y PDF (apartado 2.12).

Esta base local es independiente de la base central de SQL Server
prevista para el inicio de sesión (apartado 2.23). No contiene los
usuarios ni las contraseñas de acceso al aplicativo.

El acceso a SQLite se hace con Entity Framework Core (apartado 2.7).
Como los trabajadores que generan PDFs y envían correos escriben
estado en paralelo (apartado 2.16), se aplican estas reglas:

-   Cada operación usa un contexto de vida corta, creado con
    `IDbContextFactory`. Un contexto no se comparte entre hilos.
-   Se activa el modo WAL y un tiempo de espera ante bloqueo para las
    escrituras simultáneas. Los valores quedan pendientes (apartado
    5.4).

Ubicación propuesta para los datos locales:

``` text
%LOCALAPPDATA%/
└── FonPrebel/
    ├── Database/
    │   └── FonPrebel.db
    └── Salida/
        ├── PDFs/
        │   ├── AAAA/
        │   │   └── MES EN LETRAS/
        │   │       └── DÍA/
        │   │           └── LOT-NNN/
        │   └── Descartados/
        │       └── AAAA/
        │           └── MES EN LETRAS/
        │               └── DÍA/
        │                   └── LOT-NNN/
        ├── Respaldo/
        │   └── AAAA/
        │       └── MES EN LETRAS/
        │           └── DÍA/
        │               └── <nombre original> LOT-NNN.xlsx
        ├── Reportes/
        │   └── AAAA/
        │       └── MES EN LETRAS/
        │           └── DÍA/
        │               └── LOT-NNN/
        │                   └── Informe de notificaciones LOT-NNN.xlsx
        ├── Logs/
        │   ├── AAAA/
        │   │   └── MES EN LETRAS/
        │   │       └── DÍA/
        │   │           ├── ejecucion.log
        │   │           ├── errores.log
        │   │           └── inconsistencias.log
        │   └── Descartados/
        │       └── AAAA/
        │           └── MES EN LETRAS/
        │               └── DÍA/
```

La carpeta `Salida/` es la **raíz de salida** que se usa cuando el analista
no configura una carpeta de salida: allí la aplicación crea las mismas
cuatro subcarpetas (`PDFs` con sus `Descartados` dentro, `Respaldo`,
`Reportes` y `Logs` oculta, con sus `Descartados` dentro), con la estructura
año/mes en letras/día. El informe de la
fase 5, si el analista no configura una **ruta de reportes** aparte, va en
`Reportes/` dentro de la raíz (apartado 2.12.2); si la configura, dentro de
esa ruta se crea igual la subcarpeta `Reportes/` (versión 0.60, apartado
2.12.2). Se propone ubicarla en la
carpeta de datos del usuario y no junto al ejecutable, porque una carpeta
de instalación puede no permitir escritura. La ubicación definitiva y los
permisos deberán validarse con TI.
No guardar la base de datos dentro de la carpeta de instalación si esta
requiere permisos de administrador o no permite escritura al usuario.

### 2.7 Esquema, migraciones y acceso a datos

El acceso a datos se implementa con **Entity Framework Core**. No se
escribe SQL en texto dentro del código: las consultas se expresan en
LINQ y el esquema se define con entidades y configuraciones en C#.

Requisitos:

-   No hay consultas SQL quemadas en el código ni en archivos `.sql` que
    la aplicación consulte. Si aparece un caso que EF Core no pueda
    resolver, se consulta antes de recurrir a SQL.
-   El esquema se define con entidades y configuraciones (Fluent API) en
    `Infrastructure/Database`. Los índices y las vistas, si se
    requieren, se definen allí y se versionan con las migraciones.
-   Las consultas se organizan por funcionalidad en los repositorios o
    servicios de datos, y deben ser fáciles de localizar.
-   El acceso a datos se expone mediante contratos específicos, por
    ejemplo `IExecutionRepository`, sin repositorios genéricos
    (apartado 2.4).
-   Los cambios del esquema se gestionan con migraciones de EF Core,
    versionadas y guardadas en el repositorio.
-   La aplicación debe poder identificar la versión del esquema y
    aplicar las migraciones pendientes al iniciar, de manera controlada.
-   Las migraciones no deben borrar el historial existente ni recrear la
    base de datos en cada actualización.
-   La creación inicial de la base local debe ser reproducible desde las
    migraciones. La aplicación podrá inicializar el archivo local y
    aplicar el esquema automáticamente.
-   Documentar las tablas, columnas, tipos, propósito y relaciones en
    `DatabaseDictionary.md`.
-   Si TI necesita revisar el SQL, se exporta un script desde las
    migraciones. Ese script es solo documentación: no es la fuente de
    verdad ni lo ejecuta la aplicación.
-   Los nombres y columnas definitivos de las tablas se definirán al
    diseñar el modelo de datos; no se deben inventar campos de negocio
    que aún no estén definidos.

Estructura orientativa:

``` text
Infrastructure/Database/
├── AppDbContext.cs
├── Configurations/
├── Migrations/          (autogenerado por EF Core)
└── Repositories/

database/
├── exported-scripts/    (opcional, solo documentación)
└── DatabaseDictionary.md
```

Tablas candidatas identificadas hasta el momento:

  -----------------------------------------------------------------------
  Tabla propuesta                     Propósito
  ----------------------------------- -----------------------------------
  `Batch`                             Identificar cada lote de
                                      procesamiento.

  `BatchExecution`                    Registrar las ejecuciones o
                                      reanudaciones de un lote.

  `BatchRecipient`                    Registrar cada jubilado incluido en
                                      un lote y su seguimiento.

  `PhaseExecution`                    Registrar estado y resultado de
                                      cada fase.

  `EmailConfiguration`                Guardar servidor, puerto,
                                      seguridad, cuenta y remitente del
                                      correo, y el secreto cifrado con
                                      DPAPI.

  `AppConfiguration`                  Guardar configuraciones generales
                                      de la aplicación, incluidas las
                                      rutas de carpetas y demás parámetros
                                      editables.
  -----------------------------------------------------------------------

Esta lista es preliminar. Las relaciones, columnas, claves,
restricciones e índices deben diseñarse y documentarse antes de
implementar el esquema definitivo.

### 2.8 Gestión de lotes, ejecuciones e historial

El procesamiento debe organizarse por **lotes**. Un lote representa un
conjunto de trabajo identificado, asociado a un periodo y a los
archivos/datos utilizados para procesar a los jubilados.

Se debe distinguir entre:

-   **Lote (`Batch`):** unidad de trabajo identificable. Agrupa los
    jubilados y el proceso mensual correspondiente.
-   **Ejecución (`BatchExecution`):** cada intento de ejecutar o
    continuar el procesamiento de un lote. Un mismo lote puede tener más
    de una ejecución cuando se reanuda o se realizan reintentos
    controlados.
-   **Fase (`PhaseExecution`):** seguimiento de cada una de las cinco
    fases dentro del lote/ejecución.
-   **Destinatario (`BatchRecipient`):** seguimiento individual de cada
    jubilado dentro del lote, especialmente para conocer el resultado
    del PDF y del envío.

Reglas acordadas:

1.  Cada lote debe tener un identificador único y legible.
2.  El identificador debe permitir reconocer el lote y relacionarlo con
    su fecha/periodo: esa relación viaja en la **carpeta** donde se
    guardan sus archivos (con la fecha de la ejecución), en la ficha del
    lote (columna «Periodo») y en el **periodo** que muestran el informe y
    el PDF, no en el código.
3.  El identificador del lote es su **código**: el prefijo `LOT-` con su
    número consecutivo único de tres dígitos (`LOT-048`), sin año ni mes
    (apartado 2.12.2). El ejemplo `2026-11-002`, con año y mes, que se
    mencionó al principio, no se usa.
4.  Si la aplicación se cierra, el equipo se apaga o el proceso se
    interrumpe, al volver a abrirla debe consultar el estado persistido
    y ofrecer continuar el mismo lote cuando sea seguro hacerlo.
5.  Reanudar un lote no debe crear automáticamente un lote nuevo.
6.  Los correos que ya estén confirmados como enviados no deben volver a
    enviarse durante una reanudación normal.
7.  Los destinatarios pendientes o con error deben poder identificarse y
    gestionarse mediante reintentos controlados.
8.  Si el analista decide iniciar un procesamiento nuevo con archivos o
    información corregidos, debe crearse un lote nuevo, conservando el
    anterior para trazabilidad.
9.  No se deben sobrescribir ni eliminar los registros históricos de
    lotes anteriores.
10. Debe existir una sección de historial para consultar lotes
    anteriores, sus ejecuciones, resultados y estados de notificación.
11. El diseño debe contemplar estados de envío como pendiente, enviado y
    fallido. Se deberá definir cómo representar un resultado incierto
    cuando se pierde la conexión durante el envío y no se sabe si el
    servidor recibió el correo.
12. La aplicación no debe afirmar que un correo fue enviado si no
    recibió la confirmación correspondiente del mecanismo de envío.

La persistencia del estado por destinatario permitirá conocer cuáles
correos fueron confirmados, cuáles fallaron y cuáles siguen pendientes.
No se debe asumir que una interrupción de red permite garantizar por sí
sola una entrega exactamente una vez; los estados inciertos deben
tratarse de forma explícita para evitar duplicados.

### 2.9 Configuración de la aplicación

La configuración que puede cambiar con el tiempo (cuenta de correo,
rutas de los insumos y de salida y similares) se administra desde
la sección **Configuración** de la interfaz y se guarda en SQLite.
**No se utiliza un archivo `.env`.**

Razones de la decisión:

-   Un solo lugar para todo: el analista cambia la configuración en la
    misma pantalla, sin editar archivos de texto.
-   La aplicación valida los valores y puede probar la conexión al
    guardar, lo que evita que un error de tipeo en un archivo detenga el
    envío.
-   Hay un solo analista y una sola máquina; no existe un entorno de
    despliegue que justifique archivos de configuración externos.
-   Un `.env` incluido en el compilado no sería editable sin recompilar,
    y ubicado junto al ejecutable podría requerir permisos de
    administrador para modificarlo.

#### 2.9.1 Parámetros editables

La lista es una propuesta pendiente de confirmación. **Ningún parámetro
tiene un valor por defecto inventado**: los valores reales los entregan
TI y el analista. Los nombres definitivos de tablas y columnas se
definen al diseñar el modelo de datos.

| Grupo | Parámetro | Dónde se guarda | Estado |
|---|---|---|---|
| Correo | Servidor | — | **Retirado en la versión 0.31:** con Edge y Outlook web no hay SMTP (§2.30) |
| Correo | Puerto | — | **Retirado en la versión 0.31:** con Edge y Outlook web no hay SMTP (§2.30) |
| Correo | Seguridad de la conexión | — | **Retirado en la versión 0.31:** con Edge y Outlook web no hay SMTP (§2.30) |
| Correo | Proxy activado (interruptor) | `AppConfiguration` | Según el entorno: con o sin proxy |
| Correo | Proxy (campo de texto) | `AppConfiguration` | Obligatorio solo si el proxy está activado; formato por confirmar con TI |
| Correo | Cuenta (usuario) | `EmailConfiguration` | Tarjeta «Correo y credenciales» (§2.9.3); vacío permitido: sin correo no hay envío |
| Correo | Remitente | — | **Retirado en la versión 0.31:** el remitente es la cuenta misma (§2.9.3 r5) |
| Correo | Contraseña | `EmailConfiguration`, cifrada con DPAPI | Tarjeta «Correo y credenciales» (§2.9.3); vacío permitido; se muestra enmascarada con su botón de ojo, que la revela (§2.9.3 r6) |
| Correo | Copia (CC) | `EmailConfiguration` | Tarjeta «Correo y credenciales» (§2.9.3 r7); vacío permitido; una o varias direcciones separadas por `;` o `,` |
| Correo | Tiempo máximo de espera por envío | `AppConfiguration` | Valor pendiente |
| Insumos | Ruta del Consolidado 1 | `AppConfiguration` | Obligatoria; archivo completo con nombre y extensión. En la 1.0.0 la ruta es local |
| Insumos | Hoja del Consolidado 1 | `AppConfiguration` | Obligatoria; se elige de un desplegable después de validar la ruta |
| Insumos | Ruta del Consolidado 2 | `AppConfiguration` | Obligatoria; archivo completo con nombre y extensión. En la 1.0.0 la ruta es local |
| Insumos | Hoja del Consolidado 2 | `AppConfiguration` | Obligatoria; se elige de un desplegable después de validar la ruta |
| Salida | Carpeta de salida (raíz) (sección «Carpetas de PDFs y Reportes de salida») | `AppConfiguration` | Opcional; sin ella el proceso termina en la fase 2 (apartado 2.24); la app crea dentro `PDFs` (con `Descartados` dentro, para los PDF descartados), `Respaldo`, `Reportes` y `Logs` (oculta, con `Descartados` dentro, para las copias de los logs vaciados); si falta, la raíz es `%LOCALAPPDATA%\FonPrebel\Salida\`; si la ruta configurada termina en `PDFs`, la app avisa de que la raíz debe ser la carpeta que la contiene (aviso, no bloqueo) (§2.12.2) |
| Salida | Carpeta donde se guardan los reportes (sección «Carpetas de PDFs y Reportes de salida») | `AppConfiguration` | **Opcional** y sin bloqueo: dentro de la carpeta indicada la app **crea siempre** la subcarpeta `Reportes\` (si la ruta ya termina en `Reportes`, no se duplica); vacía, se usa la raíz de salida y los informes se generan en `<raíz de salida>\Reportes\…`; se valida como las demás rutas (la carpeta debe existir y ser escribible) (§2.12.2) |
| Salida | Carpeta de PDFs descartados (§2.28 r12) | — | **Fija**: subcarpeta `Descartados` **dentro de `PDFs`** de la raíz de salida, con la estructura año/mes en letras/día/lote; ya no se configura aparte (§2.12.2) |
| Bitácora | Ruta de la bitácora | — | Dato de **solo lectura**: la app la crea y la mantiene; se muestra en Configuración para poder copiarla, no se escribe ni se cambia; es `<raíz de salida>\Logs\…` (o `…\Salida\Logs\…` si no hay carpeta de salida) (§2.29) |
| Servidor de archivos | — | — | **Descartado en la versión 0.15** |
| SharePoint | — | — | **Retirado en la versión 0.32:** TI no entregó Tenant ID ni Client ID y la 1.0.0 trabaja con rutas locales (apartado 2.12) |
| Conexiones | Intervalo de verificación automática | `AppConfiguration` | 2 minutos (requisito actual) |
| Conexiones | Verificar la conexión automáticamente (interruptor) | `AppConfiguration` | **Encendido** por omisión (valor confirmado, S172); apagado, la comprobación automática no ocurre y quedan la manual y la del envío |
| Conexiones | Umbral de conexión lenta (ms) | — | **Retirado en la versión 0.17:** la pantalla ya no lo muestra y la conexión sólo informa verde, rojo o gris (S44) |
| Concurrencia | Trabajadores para PDFs y para correos | — | **Retirado en la versión 0.17:** los campos ya no existen en Configuración (S35) |

Lo que **no** es configuración editable:

-   Las reglas de negocio y la estructura de las cinco fases.
-   Las columnas a copiar de cada tipo de póliza y la llave del cruce.
    Son reglas de negocio; dónde se almacenan se define cuando se
    confirmen (apartado 5.7).
-   Los datos de los jubilados (cédulas, correos, valores).

#### 2.9.2 Comportamiento

1.  En la primera ejecución no hay configuración. La aplicación muestra
    una alerta con acceso a la sección Configuración y no ejecuta las
    operaciones que dependan de lo que falte (apartado 2.10.2).
2.  Al guardar, la aplicación valida los campos obligatorios y su
    formato (por ejemplo, que el puerto sea numérico) con los mismos
    indicadores visuales del apartado 2.10.1, y ofrece probar la
    conexión (apartado 2.14).
3.  Los parámetros que no son secretos se guardan en SQLite sin cifrar.
    Los secretos se guardan siempre cifrados con DPAPI.
4.  Ante un cambio de servidor de correo, el analista actualiza
    servidor, puerto y seguridad en Configuración, prueba la conexión
    y, si cambió la cuenta, actualiza la contraseña según el apartado
    2.10.1.
5.  Si falta un parámetro obligatorio o es inválido, la operación
    afectada no arranca y se muestra un mensaje claro con el nombre del
    parámetro. La aplicación no asume valores.
6.  Los logs no registran contraseñas ni secretos al guardar o validar
    la configuración.
7.  Proxy: la pantalla de Configuración incluye un interruptor. Apagado,
    el campo de texto del proxy queda deshabilitado y vacío, y la
    aplicación se conecta directamente. Encendido, el campo se
    habilita y es obligatorio; al guardar, la aplicación envía los
    correos y prueba la conexión a través de ese proxy (apartado
    2.14). La aplicación debe adaptarse a que el entorno tenga o no
    proxy sin cambiar código.
8.  El puerto del servidor de correo es obligatorio siempre, con o sin
    proxy.
9.  No se requiere usuario ni contraseña para el proxy: el analista
    indicó que no se necesita. Si en el futuro se exigiera, sería
    otro secreto cifrado con DPAPI y se agregaría en una versión
    posterior.
10. El botón Guardar arranca **inactivo** en cada inicio de la
    aplicación. Se activa sólo cuando al menos un campo cambió respecto
    del valor almacenado; si el analista deshace el cambio, vuelve a
    quedar inactivo.
11. Si al pulsar Guardar los valores son idénticos a los almacenados, la
    aplicación **no escribe nada** y no muestra ningún diálogo: no se
    reescribe la misma fila.
12. Un guardado cuyos campos modificados son válidos pero que deja la
    configuración **incompleta para operar** (falta algún obligatorio) sí
    se persiste, porque el analista puede querer avanzar de a poco, pero
    antes de escribir la aplicación muestra un diálogo **modal** que
    advierte que la información se guardará y que, si faltan datos
    obligatorios de los insumos, el proceso no va a poder arrancar y el
    guardado quedará como configuración incompleta. El analista confirma
    o cancela: si cancela, no se escribe nada y los cambios quedan en
    pantalla. Cuando la
    configuración queda completa, ese diálogo no aparece y se confirma el
    guardado como hasta ahora.
13. Cada guardado **sobrescribe** el valor anterior de la clave: no hay
    historial de configuraciones ni versiones. Es el mecanismo previsto
    para las rutas de los insumos y las carpetas, que pueden cambiar.
14. Los campos de los formularios se muestran en **sólo lectura**. Cada
    campo tiene un ícono de **lápiz** que habilita su edición; mientras no
    se habilite, el campo no se puede editar y no cuenta como cambio para
    el punto 10. Un campo en edición que se cancela vuelve al valor
    almacenado. Los interruptores (como el del proxy) conservan su
    comportamiento propio; la tarjeta Credenciales se retiró en la versión
    0.17 (S35).
15. Al editar un campo de **ruta**, la aplicación comprueba en el acto que
    exista y que se pueda leer o escribir según corresponda, y muestra un
    **indicador de progreso (spinner) dentro del mismo campo** mientras la
    comprueba. La comprobación se hace contra la ruta local (apartado 2.12).
    Si la comprobación falla, el campo queda marcado como inválido con su
    motivo y el guardado no se completa: nunca se inicia un proceso con una
    ruta inexistente, sin acceso o sin permiso de escritura.

16. Un campo **vacío** y un campo **inválido** no son lo mismo. Vacío es un
    obligatorio que todavía no se completó: **no impide guardar**, cuenta como
    configuración incompleta y dispara el aviso del punto 12. Inválido es un
    valor escrito que no pasa su comprobación (formato incorrecto, ruta que no
    existe o sin permiso): **sí impide guardar** y el dato nunca se persiste.
17. Cuando un guardado se rechaza, la pantalla dice **qué campos** lo impiden,
    con su nombre, y no un mensaje genérico. Si el rechazo viene de una ruta, se
    informa el motivo de la comprobación. El analista nunca tiene que adivinar
    por qué no se guardó.
18. El indicador de progreso de un campo se mantiene visible un tiempo mínimo
    perceptible aunque la comprobación termine antes: una comprobación que no se
    llega a ver no comunica nada.
19. La edición de un campo no puede atrapar el foco: se puede salir con el mouse
    o con Tab y el formulario sigue siendo utilizable sin pasos ocultos.

#### 2.9.3 Correo y credenciales

La tarjeta **Correo y credenciales**, en la sección Correo de Configuración, tiene
tres campos editables: **Correo**, **Contraseña** y **Copia (CC)**.

1.  **Se permite el vacío.** Los campos se pueden dejar vacíos y guardar; un
    vacío no es un valor inválido (comportamiento general del apartado 2.9.2).
    La contraseña se muestra enmascarada con su botón de ojo y se edita con el
    lápiz, como el resto de los campos (apartado 2.9.2 r14).
2.  **Sin correo no hay envío.** Con el correo vacío o inactivo, la fase de envío
    de correos queda inactiva y la pantalla lo dice con la leyenda: «Para enviar
    correos, debe configurar un correo». La fase no arranca y queda en cero (§2.30
    r13).
3.  **Eliminar correo.** Junto a la tarjeta hay un botón **Eliminar correo**, que
    **pregunta antes en un modal** y solo si el analista confirma procede. Eliminar
    no borra: **marca el correo como inactivo en la base** —así queda la
    trazabilidad de cuántos correos se han puesto en la aplicación—, **vacía los
    campos de correo y de contraseña** y deja la tarjeta lista para ingresar otro
    correo. Cerrar el modal sin confirmar no cambia nada.
4.  **Un solo correo activo.** La aplicación no permite tener dos correos activos a
    la vez. Al guardar un correo nuevo con uno activo, el nuevo reemplaza al
    anterior, que queda inactivo; la base conserva una fila por cada correo que se
    haya puesto, con la marca de activo.
5.  **Qué se guarda del correo.** La cuenta (el correo), la contraseña cifrada con
    DPAPI, las fechas de actualización, si está activo y el estado de la sesión
    (apartado 2.30 r5). **El servidor, el puerto, la seguridad de la conexión y el
    remitente visible se retiran** de la pantalla y de la base en la versión 0.31:
    con Edge y Outlook web no hay SMTP que configurar.
6.  **La contraseña guardada se ve enmascarada, con su ojo.** Al abrir Configuración,
    o al volver a la sección después de cambiar de apartado, el campo Contraseña
    trae la contraseña guardada enmascarada (los puntos del campo de contraseña) y
    su botón de ojo la revela mientras se mantiene pulsado; se edita con el lápiz,
    como los demás campos, o escribiendo una nueva. Guardar sin tocarla conserva la
    misma contraseña guardada. Historia: hasta la versión 0.32 el campo se abría
    vacío y sólo avisaba que había una contraseña guardada. Nunca se escribe en la
    bitácora ni en un mensaje de error.
7.  **Copia (CC).** El campo **Copia (CC)** guarda una o varias direcciones de correo
    separadas por `;` o `,` que se agregan como copia visible en todos los correos
    que envíe la aplicación mientras el campo tenga valor. Vacío permitido: sin
    valor no se agrega copia. Cada dirección se valida con formato de correo; una
    dirección inválida no deja guardar la tarjeta y muestra su aviso (apartado
    2.9.2). La copia no altera la cuenta ni la contraseña guardadas.

### 2.10 Credenciales y seguridad

Las credenciales no pueden estar quemadas en el código fuente ni
almacenarse en texto plano en archivos de configuración o en SQLite.

Decisión acordada:

-   Utilizar DPAPI de Windows para cifrar las contraseñas antes de
    persistirlas en SQLite.
-   La base de datos guardará el valor cifrado, no la contraseña
    legible.
-   La aplicación descifrará la credencial únicamente cuando la necesite
    y la mantendrá en memoria el menor tiempo razonable.
-   Se propone utilizar el ámbito `CurrentUser` de DPAPI para vincular
    la protección al usuario de Windows que configura/ejecuta la
    aplicación. Esta decisión debe validarse con TI y documentarse en la
    implementación.
-   Si cambia el usuario de Windows o el perfil deja de estar
    disponible, la credencial protegida podría no ser recuperable; la
    aplicación debe permitir volver a configurarla sin perder el
    historial operativo.
-   No incluir secretos, contraseñas ni contenido sensible en los logs.
-   La protección DPAPI de credenciales no significa que toda la base
    SQLite esté cifrada. Los permisos de acceso al archivo y la
    protección de los datos personales deben evaluarse por separado.
-   **Mecanismo decidido en la versión 0.31** (§2.30): el banco no habilitó
    SMTP ni relay, así que el envío usa Outlook web en Microsoft Edge. El
    ingreso lo hace Playwright con las credenciales guardadas.
-   **Retirados en la versión 0.31** (§2.9.3 r5): con Edge y Outlook web no hay
    servidor, puerto, seguridad ni remitente que configurar. La única contraseña
    que se cifra con DPAPI es la del correo.
-   Las credenciales de este apartado son internas del funcionamiento
    del aplicativo (por ejemplo, la cuenta de correo). El usuario y la
    contraseña para entrar a usar el aplicativo son un caso distinto y
    viven en la base central de SQL Server (apartado 2.23).

#### 2.10.1 Interfaz de configuración de credenciales

**La tarjeta volvió en la versión 0.31 como «Correo y credenciales»** y se rige
por el apartado 2.9.3: correo y contraseña editables, vacío permitido,
contraseña cifrada con DPAPI y nunca visible en claro. La tarjeta **Credenciales**
se había retirado en la versión 0.17 (S35); lo que sigue se conserva como historia
y como referencia de las reglas de seguridad.

Debe existir una sección de configuración donde el analista pueda
registrar y actualizar las credenciales necesarias.

Cuenta de correo identificada en la información suministrada por el
analista: `seguros.fonprebel@prebel.com.co`. Esta dirección se incluye
como referencia de configuración y deberá validarse con TI antes de
utilizarla en producción.

**La contraseña real no debe escribirse en esta especificación, ni en
ningún documento de proyecto, código fuente, repositorio, log o archivo
de configuración en texto plano.** La captura compartida contiene una
credencial que debe considerarse expuesta; se recomienda cambiarla
inmediatamente y registrar la nueva únicamente mediante la pantalla de
configuración, para almacenarla protegida con DPAPI en SQLite.

Comportamiento visual y funcional acordado:

-   Los campos de contraseña deben ocultar el contenido mediante
    caracteres de máscara.
-   Debe existir un control de mostrar/ocultar contraseña (icono de
    ojo).
-   Los campos obligatorios vacíos deben identificarse visualmente, por
    ejemplo, con borde rojo y un mensaje claro.
-   Al completar un campo válido, puede mostrarse un estado visual de
    validación satisfactorio, por ejemplo, borde verde.
-   Al guardar correctamente, se debe mostrar confirmación y limpiar los
    indicadores temporales de validación.
-   La contraseña se cifra con DPAPI antes de almacenarse en SQLite.
-   La aplicación no debe mostrar la contraseña guardada al volver a
    abrir la configuración; debe indicar que existe una credencial
    configurada y permitir reemplazarla.
-   Junto al campo de contraseña debe existir un botón con icono de
    lápiz para entrar en modo edición. En modo normal, el campo no
    revela ni precarga la contraseña almacenada.
-   Al editar, la aplicación debe solicitar la contraseña anterior
    (la que actualmente tiene almacenada) y la contraseña nueva. Debe
    incluir un tercer campo para confirmar la contraseña nueva.
-   La contraseña anterior ingresada debe compararse localmente con
    la credencial actualmente protegida en SQLite, después de
    descifrarla temporalmente mediante DPAPI. Si no coincide, no se
    permite reemplazarla.
-   La contraseña nueva debe validarse contra el mecanismo real de
    autenticación del servidor de correo antes de reemplazar la
    credencial almacenada. Si la validación falla, se conserva la
    credencial anterior y se informa el motivo sin revelar secretos.
-   Si la contraseña se cambió directamente en el correo antes de
    actualizarla en la aplicación, el analista deberá introducir como
    contraseña anterior el valor que la aplicación tiene guardado y
    como nueva la contraseña vigente del servidor. Si el mecanismo de
    correo no permite validar la nueva credencial en ese momento, no
    se debe afirmar que quedó validada.
-   Solo después de validar los campos y la nueva credencial, la
    aplicación reemplaza el secreto cifrado en SQLite. La operación
    debe ser atómica: ante un fallo, conservar la credencial anterior.
-   No se debe registrar el contenido de los campos de contraseña en
    logs ni mensajes de error.

#### 2.10.2 Validación antes de iniciar

-   La aplicación debe validar que estén configuradas las credenciales
    obligatorias para las operaciones que se van a ejecutar.
-   **Falta de correo no bloquea el proceso.** Sin credenciales de correo,
    el proceso se ejecuta igual: la fase 4 queda inactiva con la leyenda
    «Para enviar correos, debe configurar un correo» y el lote queda pendiente
    por envío (§2.9.3, §2.30 r13); el aviso permanente está descrito en el
    apartado 2.24. La misma regla aplica a la falta de carpeta de salida.
-   Se mostrará una alerta clara y visible, con acceso a la sección de
    configuración. Ejemplo: "Por favor, configure las credenciales
    necesarias para el envío de correos".
-   Lo que sí impide arrancar es no poder completar el Consolidado 2: sin
    el Consolidado 1, sin la planilla o sin permiso de escritura sobre la
    planilla, el proceso no tiene entregable principal y no arranca.
-   La lista definitiva de credenciales obligatorias depende de
    confirmar el protocolo y la infraestructura del banco.

### 2.11 Seguridad de los PDFs

-   Cada PDF se protege con contraseña apenas termina de generarse.
-   La contraseña es la cédula del jubilado asociado a las pólizas.
-   El **nombre del archivo** del PDF es el nombre del jubilado (apartado 2.12.2).
    Eso es sólo una convención de lectura para el analista y **no cambia la
    contraseña**: el documento sigue abriéndose con la cédula.
-   Pendiente: formato exacto de la cédula como contraseña (con o sin
    puntos) y si el correo indica cuál es la contraseña.
-   La regla de usar la cédula como contraseña debe validarse con las
    políticas de seguridad y protección de datos del banco. No asumir
    que esta medida, por sí sola, constituye protección suficiente.

### 2.12 Ubicación de los archivos: rutas locales

**Decisión (versión 0.32):** en la versión 1.0.0 los dos insumos y las
salidas viven en **rutas locales del equipo del analista**, configuradas en
la pantalla de Configuración (apartado 2.9). El acceso a SharePoint queda
**retirado**: TI no entregó el Tenant ID ni el Client ID del registro de
aplicación, así que no hay capa de acceso a la nube. La base SQLite también
es local (apartado 2.6).

-   **Consolidado 1:** el Excel consolidado anual, con una hoja por mes. Se
    llama `BASE DE ASEGURADOS CONSOLIDADA TODAS LAS PÓLIZAS_2026` (lleva el
    año al final). Sus columnas están en el Anexo A. Se configura su ruta
    local completa, con nombre y extensión.
-   **Consolidado 2:** el Excel que el analista llena manualmente y donde la
    aplicación completa los valores en la fase 2. Se llama
    `FINAL PLANILLA REPORTE MENSUAL NÓMINA JUBILADOS FONPREBEL`. Sus
    columnas están en el Anexo B. Se configura su ruta local completa.
-   **Salida:** la **raíz de salida** que configura el analista (por ejemplo
    `…\Pruebas\`); la aplicación crea dentro las subcarpetas `PDFs` (los PDF
    de la fase 3, y **dentro** de ella `Descartados` para los PDF descartados),
    `Respaldo` (las copias del Excel de insumos), `Reportes`
    (el Excel de la Fase 5) y `Logs` (la bitácora, **oculta**, y **dentro** de
    ella `Descartados` para las copias de los logs vaciados), apartado 2.28. Si
    no hay carpeta configurada, la
    raíz es `%LOCALAPPDATA%\FonPrebel\Salida\` con la misma estructura. Si la
    ruta configurada termina en `PDFs`, la aplicación avisa de que la raíz debe
    ser **la carpeta que la contiene** (aviso, no bloqueo).
-   **Carpetas de PDFs y Reportes de salida:** es la sección de la pantalla
    Configuración que reúne las **rutas de salida de la aplicación** —la
    **carpeta de salida (raíz)**, la **ruta de reportes** (opcional: el campo es
    la «Carpeta donde se guardan los reportes» —vacía, se usa la raíz de salida—
    y **dentro se crea siempre** la subcarpeta `Reportes`, apartado 2.12.2) y la **ruta de la bitácora** como dato
    de solo lectura—, de modo que el analista ve de un vistazo la raíz (de la
    que cuelgan `PDFs`, `Respaldo`, `Reportes` y `Logs`) y la
    ruta de los reportes.

La carpeta de los archivos de pólizas **ya no existe en el alcance**: la
aplicación no los lee (apartados 1.1 y 1.2).

#### 2.12.1 Cómo se leen y escriben los archivos

-   La aplicación trabaja directamente sobre los archivos locales: lee el
    insumo, calcula en memoria y escribe el resultado en la ruta configurada
    (Anexo H).
-   La escritura de la PLANILLA reemplaza el archivo en un solo paso, previa
    verificación del paquete escrito y con respaldo verificado (Anexo H.5.6
    y apartado 2.28 r9).
-   Los PDFs de una ejecución se guardan en la subcarpeta `PDFs` de la
    raíz de salida, y la copia de respaldo del libro en la subcarpeta
    `Respaldo`, cada una con la estructura año/mes en letras/día
    (apartado 2.12.2); la copia de respaldo se llama
    como el archivo original, con el código del lote al final
    (`<nombre original> <CÓDIGO DEL LOTE>.xlsx`, apartado 2.12.2), y conserva el
    formato Excel del libro.
-   La aplicación **no borra archivos**: al cancelar mueve los PDFs a la
    subcarpeta `Descartados` dentro de `PDFs` y restaura la PLANILLA
    (apartado 2.28).
-   El informe en Excel de la fase 5 **no** se escribe en la carpeta del lote
    de los PDF: se escribe en la **carpeta donde se guardan los reportes** —con
    la subcarpeta `Reportes` que la aplicación crea siempre dentro— si el
    analista la configuró, o en la subcarpeta `Reportes` de la raíz de salida si
    no (apartado 2.12.2).

#### 2.12.2 Nombre y carpetas de los PDFs

Los PDFs se nombran y se guardan para que el analista los reconozca de un
vistazo y para que se sepa a qué lote pertenecen.

**Nombre del archivo**

-   Cada PDF se llama con el **nombre completo del jubilado** tal como viene en
    la planilla (`NOMBRE ASOCIADO`), seguido de `.pdf`. Ya no se llama con la
    cédula.
-   El nombre se limpia para que Windows lo acepte: se reemplazan los
    caracteres no válidos (`\ / : * ? " < > |`) y el control, se quitan los
    espacios del final y el punto final, y se recorta a un máximo de 100
    caracteres (contando la extensión) para que la ruta no se corte.
-   Si dentro de la misma carpeta ya existe un PDF con ese mismo nombre —dos
    personas con el mismo nombre—, al nuevo se le añade un contador: ` (2)`,
    ` (3)`… El PDF sigue conteniendo la cédula, que es su contraseña.
-   La **contraseña** del PDF no cambia: sigue siendo la cédula sin puntos
    (apartado 2.11).

**Carpetas**

-   **Una raíz y cuatro subcarpetas.** La **carpeta de salida configurada es la RAÍZ**
    (por ejemplo `…\Pruebas\`) y dentro la aplicación crea estas carpetas, con la
    estructura `<AAAA>\<MES EN LETRAS>\<DÍA>\` en cada una: **`PDFs\`** (los PDF, en
    `<raíz>\PDFs\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\`, y los PDF
    descartados en `<raíz>\PDFs\Descartados\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\`),
    **`Respaldo\`**
    (las copias del Excel de insumos, llamadas como el archivo original con el
    código del lote al final: `<nombre original> <CÓDIGO DEL LOTE>.xlsx`, una por lote
    y cada lote restaura la suya), **`Reportes\`** (el Excel de la Fase 5,
    `Informe de notificaciones <CÓDIGO>.xlsx`; **no lleva `Descartados\`**: un informe
    sólo existe si el proceso terminó) y **`Logs\`** (la bitácora, **oculta**, con las
    copias de los logs vaciados en `Logs\Descartados\<AAAA>\<MES EN LETRAS>\<DÍA>\`).
    **Nunca** hay una carpeta `PDFs` dentro de otra `PDFs`: si la ruta configurada
    termina en `PDFs`, la aplicación avisa de que la raíz debe ser **la carpeta que la
    contiene** (el aviso es una recomendación, no un bloqueo; y no se crea una
    carpeta `Descartados` suelta al lado de `PDFs`: cada carpeta general guarda sus
    descartados dentro). Sin carpeta de salida
    configurada, la raíz es `%LOCALAPPDATA%\FonPrebel\Salida\`, con las mismas
    carpetas dentro. El año, el mes y el día de todas esas carpetas son los
    de la **fecha en que empezó la ejecución**, de modo que todos los archivos
    de una ejecución quedan bajo las carpetas de su día aunque la corrida
    cruce la medianoche. El **mes** se escribe con su **nombre en español y en
    mayúsculas** (ENERO, FEBRERO, … NOVIEMBRE, DICIEMBRE) y el **día** es su
    **número sin ceros** (7, 22).
-   **PDFs.** Los PDF se guardan en
    `<raíz de salida>\PDFs\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\`.
    La **carpeta del lote** se nombra con el **código del lote**, que es el
    **número consecutivo único del lote con el prefijo `LOT-`**: `LOT-048` (tres
    dígitos con ceros), **sin año ni mes**, por ejemplo `LOT-048` dentro de
    `2026\NOVIEMBRE\22\`. El **contador consecutivo no cambia** (mismo alcance,
    mismo reinicio y mismos tres dígitos): sólo se le quita el prefijo de fecha
    y se le añade `LOT-`. El código identifica el lote con un **número único y
    consecutivo**, sin fechas, para que la etiqueta del lote no se confunda con
    el periodo ni con la fecha de ejecución, que aparecen en su propio campo.
    Como el código no lleva el periodo procesado, el **periodo** sigue visible
    en la fila del **Historial** («Periodo»), en el **informe** y en el **PDF**.
-   **Respaldo.** La **copia de respaldo** del Excel de insumos (la que se hace
    antes de editarlo) se guarda en
    `<raíz de salida>\Respaldo\<AAAA>\<MES EN LETRAS>\<DÍA>\<nombre original> <CÓDIGO DEL LOTE>.xlsx`,
    **ya no** en la carpeta del lote de los PDF, y conserva el formato Excel del
    libro. El **nombre del respaldo es el del archivo de insumos original** elegido
    en Configuración, con el **código del lote añadido al final, antes de la
    extensión** (por ejemplo `BD JUBILADOS-correo-mio LOT-048.xlsx`); si el original
    ya trae su marca de tiempo en el nombre, se conserva tal cual y sólo se le añade
    el código (`BD JUBILADOS - 2026-12-17 01-12-01 LOT-048.xlsx`). El nombre del
    respaldo **no lleva una hora propia** (el código del lote ya distingue los
    respaldos de un mismo día) y **deja de existir** el nombre `Respaldos <CÓDIGO>.xlsx`
    de la versión 0.59. Si dos lotes del mismo día usan el **mismo** archivo de
    insumos, el segundo respaldo no pisa al primero: se añade el contador ` (2)`,
    ` (3)`… **después del código del lote y antes de la extensión**. Cada lote tiene
    **su** respaldo, de modo que «Cancelar y deshacer» restaura el archivo original de
    **esa** ejecución y no el de otra del mismo día.
-   **Logs.** Los archivos de la **bitácora** (ejecución, errores e
    inconsistencias) se guardan en
    `<raíz de salida>\Logs\<AAAA>\<MES EN LETRAS>\<DÍA>\`, por día y **sin**
    carpeta del lote, dentro de la subcarpeta `Logs\` **oculta** que la aplicación
    crea y mantiene; las copias de los logs vaciados van en
    `<raíz de salida>\Logs\Descartados\<AAAA>\<MES EN LETRAS>\<DÍA>\` con la hora en el
    nombre, y el log deja constancia de la hora en que se pidió el borrado
    (apartado 2.29): cuando se borran **los tres** logs, ahí se ven **las tres** copias. Los archivos del día **siempre están** en la carpeta de su
    día; los que se ven en pantalla son **exactamente** los de esa carpeta.
-   **Descartados.** Cada carpeta general guarda sus descartados **dentro** de
    sí misma: los **PDF descartados** van en la subcarpeta `Descartados`
    **dentro de `PDFs`**, con la misma estructura:
    `<raíz de salida>\PDFs\Descartados\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\`.
    **`Reportes\` no lleva `Descartados\`**: un informe sólo existe si el proceso
    terminó; si se descartó el proceso, no hay informe que descartar.
-   **Reportes.** El **informe de notificaciones** (el Excel de la Fase 5) **no** va
    en la carpeta del lote de los PDF: se guarda en la **carpeta donde se guardan
    los reportes** que el analista indica en Configuración. **La aplicación crea
    siempre la subcarpeta `Reportes`** dentro de esa carpeta: campo **vacío** ⇒ la
    carpeta de los reportes es la **raíz de salida** (o la salida local si no hay
    carpeta de salida) y los informes quedan en
    `<raíz de salida>\Reportes\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\Informe de notificaciones <CÓDIGO>.xlsx`;
    campo con un **valor X** ⇒ los informes quedan en
    `X\Reportes\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\Informe de notificaciones <CÓDIGO>.xlsx`
    (con la carpeta de salida puesta, quedan en `<raíz de salida>\Reportes\…`, que es
    donde el analista los quiere); y si X **ya termina** en `Reportes`, **no se añade
    otra** (nada de `…\Reportes\Reportes\`). La **carpeta de los reportes es opcional**
    y **no bloquea el informe**, y **se valida** como las demás rutas (la carpeta
    debe existir y ser escribible). Se configura en
    Configuración, en la **misma sección que la carpeta de salida (raíz)** —la
    sección **«Carpetas de PDFs y Reportes de salida»**, que reúne las rutas de
    salida de la aplicación—, para que el analista vea de un vistazo la raíz y la
    carpeta de los reportes; su etiqueta es **«Carpeta donde se guardan los
    reportes»** y su ayuda dice: «Dentro se crea la subcarpeta "Reportes" con el
    año, el mes y el día. Si la dejas vacía, se usa la carpeta raíz de salida.»
-   El botón **«descargar reporte»** del Historial está **inactivo mientras el informe no esté listo** y **sólo se habilita cuando el informe existe y está terminado**; **no genera** el informe bajo demanda. Para saber dónde está, el botón usa la **misma regla** con la que la Fase 5 lo escribe: la subcarpeta `Reportes` **se crea siempre** dentro de la carpeta indicada, y la búsqueda y la escritura no pueden quedar mitad y mitad (versión 0.60).
-   Los archivos **que ya están en disco no se mueven ni se renombran**: la estructura nueva aplica a partir de su entrada en vigor.
-   La base de datos guarda la ruta completa de cada PDF, así que el cambio de
    nombre y de carpeta no altera el historial de los lotes ya cerrados.

#### 2.12.2 Qué pasa si un archivo no está disponible

La aplicación no sustituye una lectura fallida por datos viejos. Si un
archivo no existe, no se puede abrir, está bloqueado por otro programa o
una carpeta dejó de existir, la fase no arranca y se muestra el motivo
nombrando el archivo. Si el corte ocurre durante la ejecución, aplica el
Anexo F: se detiene de forma controlada y se conserva el último punto de
control confirmado.

### 2.13 Validaciones previas

Antes de iniciar el proceso, la aplicación valida los dos insumos:

1.  Que la ruta configurada exista y el archivo se pueda abrir.
2.  Que la hoja elegida exista en el libro, con ese nombre exacto.
3.  Que esa hoja tenga las columnas requeridas, **ubicadas por nombre de
    cabecera y no por posición** (Anexo H.3).
4.  Que la hoja tenga datos y que la columna de póliza contenga al menos
    un valor numérico.

Si algo falta, el proceso no arranca y se muestra el motivo, nombrando el
archivo, la hoja y la columna que falló. El analista nunca tiene que
adivinar qué está mal.

Las validaciones de la fase 3 y de la fase 4 **no bloquean el proceso**:
si falta la carpeta de salida o el correo, esas fases se omiten y se informa
en el indicador de fases y en el informe final (apartado 2.24). Lo que sí
bloquea es no poder completar el Consolidado 2, porque es el entregable
principal.

Estas mismas validaciones se repiten en cada ejecución. Una validación
guardada meses atrás no prueba nada sobre el archivo de hoy.

### 2.14 Conexiones

-   Sección con un botón "Comprobar conexión" para los archivos y otro
    para el correo. La prueba de archivos abre los dos insumos
    configurados, verifica que la hoja elegida exista y que el Consolidado
    2 se pueda escribir. Los dos insumos son rutas locales.
-   Debajo del botón, un log pequeño muestra la ejecución de la
    validación mientras corre.
-   Al final aparece un punto de estado: verde si la conexión está bien,
    amarillo si está lenta y rojo si falló.
-   Cada 2 minutos la aplicación repite esta validación sola para ambos
    destinos, mostrando los mensajes y el punto de estado.
-   Estas pruebas corren en segundo plano y no bloquean la interfaz.
-   Pendiente: definir a partir de cuántos milisegundos una conexión se
    considera lenta.
-   La prueba de correo debe validar el mecanismo real autorizado por el
    banco; un ping por sí solo no demuestra que la autenticación ni el
    envío funcionen.
-   Las pruebas usan la configuración guardada en SQLite (apartado
    2.9) y se pueden lanzar desde la propia pantalla de Configuración.
-   Si el proxy está activado en Configuración (apartado 2.9.2), las
    pruebas de correo se hacen a través de él.
-   El log pequeño de Conexiones queda siempre mostrando el último registro:
    cada vez que se agrega o se reemplaza un registro, el desplazamiento baja
    hasta el final (versión 0.33).
-   Las líneas del chequeo del correo dicen qué cuenta de correo se está
    probando, tanto en el log de Conexiones como en la bitácora; nunca la
    contraseña (versión 0.33).
-   El botón «Comprobar conexión» del correo **nombra la cuenta con la que
    corresponde la sesión** y su resultado no puede engañar: la aplicación registra con qué cuenta inició
    sesión en su perfil propio y, si el correo configurado es otro, descarta la sesión y vuelve a entrar con
    la configurada (apartado 2.30 r27 y r29, versión 0.61).
-   Si el correo configurado cambia y la sesión registrada del perfil corresponde a otra cuenta, la tarjeta del
    correo muestra un **aviso en ámbar** con la regla de uso y el botón **«Iniciar sesión de nuevo con la cuenta
    configurada»**; el aviso **no bloquea nada** (versión 0.61).
-   Antes de cada apertura de Edge —la comprobación, el reingreso y la tanda de envío— la aplicación cierra las
    ventanas huérfanas de una corrida anterior que usen **el perfil propio**; **jamás** el Edge personal del
    analista ni una ruta parecida (apartado 2.30 r32, versión 0.62). Con el navegador propio de la aplicación
    vivo, el limpiador no cierra nada y lo registra: jamás cierra la ventana viva de la propia app (apartado
    2.30 r42, versión 0.66).
-   La apertura de Edge cierra primero el contexto anterior con su cierre normal: reabrir Edge —reingreso,
    descarte, reintento— no deja el Edge anterior vivo ni deja procesos huérfanos (apartado 2.30 r42, versión 0.66).
-   La comprobación del correo —la automática de cada intervalo y la manual del botón «Comprobar conexión»— **nunca inicia sesión ni abre el navegador** (apartado 2.30 r45 y r47, versión 0.67): sólo consulta el estado de la sesión que la base local guarda (apartado 2.30 r5) y lo informa —activa ⇒ «la sesión de Outlook está activa para la cuenta … (comprobada …)»; caducada o desconocida ⇒ «hay que ingresar de nuevo al enviar correos»—. El envío y el reingreso explícito (el botón) sí inician sesión por Edge; la verificación tampoco toma el perfil de Edge de la aplicación (versión 0.67).
-   La verificación automática y el interruptor «Verificar la conexión automáticamente» viven en
    Configuración, en la tarjeta de intervalos, encendido por omisión (apartado 2.30 r46, versión 0.66); con el interruptor apagado la comprobación automática no ocurre y quedan la manual y la del envío.
-   Cuando Edge no se pudo abrir, el mini-log de la tarjeta muestra el **motivo real del fallo** —corto y
    accionable, sin rutas del usuario, sin correos ni detalle técnico largo— y el motivo de siempre queda como
    respaldo (apartado 2.30 r33, versión 0.62).
-   La comprobación **siempre termina** —éxito, fallo o cancelación—: la tarjeta no queda en «Comprobando…» y el
    botón de reingreso vuelve a habilitarse; el reingreso deja su resultado —y, cuando la pantalla quedó sin
    reconocer, qué se vio— en el mini-log (apartados 2.30 r34, r35 y r49, versiones 0.62 y 0.67).
-   Si el perfil de Edge de la aplicación está ocupado —por una comprobación o por un envío en curso— el
    reingreso **espera a que se libere** y avisa en la bitácora mientras espera, sin rendirse ni quedarse pegado
    en silencio (apartado 2.30 r47, versión 0.67).
-   Tras el descarte, si la ventana quedó en la **pantalla de bienvenida de Edge**, se la reconoce por su DOM
    real, se la cierra sola y se vuelve a navegar a Outlook, para que el ingreso aparezca de verdad (apartado
    2.30 r48, versión 0.67).
-   Tras el descarte, la aplicación **espera a que la página termine de redirigir** antes de decidir si hay
    sesión o pantalla de ingreso: el atajo del host de Outlook sólo cuenta con la página cargada y la URL
    estable (con una ventana de asentamiento más larga después del descarte, porque la redirección al ingreso
    puede tardar); y si aun así sigue apareciendo sesión activa, el mini-log **dice qué se vio** con el mismo
    formato del diagnóstico (apartado 2.30 r50, versión 0.68).
-   Descartar la sesión de Outlook **borra el perfil propio de la aplicación**: las cookies no bastan porque
    el perfil de Edge está firmado con una cuenta Microsoft y esa sesión del navegador vuelve a autenticar
    Outlook por SSO; sólo se borra la carpeta exacta del perfil propio, y si no se puede borrar se informa el
    motivo y no se finge el descarte (apartado 2.30 r51, versión 0.69).
-   Después del descarte, si el buzón vuelve a abrirse solo —la cuenta de Windows del equipo firma a
    Microsoft a callada (SSO)—, la aplicación **cierra la sesión de Microsoft** desde el navegador (una sola
    vez por operación) y vuelve a navegar a Outlook: si sale la «Selección de la cuenta», pulsa «Usar otra
    cuenta» e ingresa con el correo configurado; si sale el ingreso, sigue; si aun así la sesión vuelve a
    aparecer, **se detiene** y lo dice con claridad —la sesión la abre la cuenta de Windows de este equipo—
    con el diagnóstico «Se vio: …» (apartado 2.30 r52, versión 0.70).
-   Ese cierre de sesión **completa la página de confirmación de Microsoft**: si hay un botón visible de
    cierre («Cerrar sesión», «Sign out» o el primario de esa página), se pulsa y se espera a que la página
    termine; las navegaciones abortadas por la propia redirección del cierre se reintentan una vez; y si el
    cierre no se pudo hacer, la causa real queda en la bitácora de errores y el motivo conserva el
    diagnóstico «Se vio: …» (apartado 2.30 r53, versión 0.71).
-   Con la sesión activa y **sin cuenta registrada que la avale** —sin registro o con una registrada
    distinta—, la aplicación **lee la cuenta de la página de Outlook** (los marcadores del control de cuenta
    y un barrido del contenido: título, HTML del documento y textos visibles, mejor esfuerzo) y **acepta la
    sesión abierta, registrando la cuenta, cuando la página muestra la cuenta configurada** —sin descartar
    el perfil ni pedir credenciales—; si la página muestra una sola cuenta distinta sigue el descarte, si no
    se pudo leer nada, el camino prudente de siempre, y la bitácora enmascara cualquier correo como
    «usuario@dominio» (apartado 2.30 r54, versión 0.72).
-   El **reingreso abre la ventana de Edge visible desde la primera apertura** —y la reapertura tras el
    descarte también es visible—, para que el analista vea el proceso y complete la verificación en dos
    pasos; el envío y la validación siguen abriendo en segundo plano (apartado 2.30 r55, versión 0.72).
-   La vía del cierre de sesión de Microsoft es el **menú de la cuenta de Outlook** —el control «mectrl» con
    el DOM real capturado en el equipo del analista—: se abre con su disparador y se pulsa la opción «Sign
    in with a different account» o el botón de cierre «Sign out»; la URL de cierre queda como **respaldo**
    cuando el menú no aparece (apartado 2.30 r56, versión 0.72).
-   Mientras la sesión no se haya entrado con el correo configurado, **la aplicación no puede garantizar que el
    envío salga desde ese correo**; por eso existen el aviso y el botón de reingreso. **No se usa una ventana
    de incógnito**: en incógnito la sesión no se conserva, habría que autenticarse (clave y verificación en dos
    pasos) en cada corrida y la aplicación perdería la garantía de mantener la sesión entre corridas (versión 0.61).
-   La cuenta de la sesión se comprueba por el **menú de la cuenta**, si no por las **cookies de la sesión** y,
    si tampoco se puede leer, por el **nombre visible del buzón** (la parte central del título de la página,
    «Email - Jhonatan Pedraza - Outlook»): ese nombre tiene que corresponder al usuario del correo configurado
    (comparado por palabras, sin puntos, acentos ni mayúsculas). Un buzón con **otro nombre** es otra cuenta:
    se avisa y **no se usa esa sesión**, tampoco para enviar (apartado 2.30 r62, versión 0.74).
-   La leyenda de la tarjeta del correo en Conexiones pide completar el ingreso **hasta ver el buzón de esa
    cuenta**: si Microsoft ofrece crear una llave de acceso o un paso extra, se omite o se cancela, y no se
    cierra la ventana antes de llegar al buzón; la aplicación detecta el ingreso cuando la página ya es el
    buzón (apartado 2.30 r63, versión 0.74).

### 2.15 Concurrencia y rendimiento

-   La aplicación no puede bloquearse, congelarse ni dejar la máquina
    inutilizable, especialmente durante la generación de PDFs y el envío
    de correos.
-   Al arrancar un proceso, la aplicación queda trabajando en segundo
    plano mientras el analista sigue con sus otras tareas.
-   Se evaluará el uso de colas de proceso y tareas asíncronas. La
    interfaz debe mantenerse siempre responsiva.
-   Los correos se envían uno por uno, cada jubilado con su propio
    correo y nunca en bloque.
-   El nivel de paralelismo queda pendiente de definir según los límites
    del servidor de correo.
-   La cantidad de jubilados es variable (hoy 70; puede subir o bajar,
    por ejemplo a 80 o 50). El diseño no debe depender de un número
    fijo.
-   Las operaciones largas deben contemplar cancelación controlada
    cuando sea seguro, sin dejar estados inconsistentes.
-   Utilizar `CancellationToken` en operaciones asíncronas que lo
    permitan.
-   Cada trabajador accede a SQLite con su propio contexto de vida corta
    (apartado 2.6). No se comparte un contexto entre hilos.

### 2.16 Procesamiento progresivo por jubilado

Se acuerda implementar el modelo **A: procesamiento progresivo e
independiente por jubilado** para las fases 2, 3 y 4. El objetivo es evitar
que una fase espere a que la fase anterior termine de procesar a todos los
jubilados cuando ya existen insumos completos para avanzar con algunos.

Comportamiento:

1. La fase 2 realiza el cruce y completado de la información.
2. Cuando los datos de un jubilado estén completos y hayan superado las
   validaciones necesarias, ese jubilado queda disponible para la fase 3.
3. La fase 3 puede generar el PDF de ese jubilado sin esperar a que la fase
   2 termine con los demás.
4. Cuando el PDF esté generado correctamente y exista un correo válido,
   el jubilado queda disponible para la fase 4.
5. La fase 4 puede enviar ese correo individual sin esperar a que terminen
   los demás PDFs o cruces.
6. La fase 5 genera el informe final cuando todos los trabajos del lote
   hayan alcanzado un estado terminal y los resultados puedan consolidarse.

Reglas obligatorias:

-   El procesamiento progresivo se realiza por jubilado, no enviando
    información parcial o incompleta.
-   Cada etapa debe comprobar que dispone de todos sus insumos y que estos
    son válidos antes de iniciar.
-   Un error de un jubilado no debe detener automáticamente el trabajo de
    los demás jubilados.
-   Cada trabajo debe tener un estado persistido en SQLite para permitir
    reanudación y evitar repetir tareas ya completadas.
-   No regenerar un PDF que ya esté confirmado como válido, salvo que exista
    una acción explícita de regeneración definida por el analista.
-   No reenviar correos confirmados como enviados.
-   Los correos continúan enviándose individualmente, uno por uno, respetando
    los límites y políticas del servidor corporativo.
-   Los estados fallidos, pendientes e inciertos deben permanecer
    diferenciados.
-   Las fases 1 y 2 conservan sus validaciones y confirmaciones del analista.
    El procesamiento progresivo no elimina las dependencias globales de
    archivos ni autoriza a comenzar una fase sin los insumos requeridos.
-   La aplicación debe coordinar las tareas mediante colas de trabajo o un
    mecanismo equivalente sencillo. No se requiere introducir un bus de
    mensajes ni infraestructura distribuida.
-   La concurrencia y el número de trabajadores por tipo de tarea deben
    definirse considerando el equipo del analista, los límites de
    solicitudes de Microsoft Graph (*throttling*), la biblioteca PDF y los
    límites del servidor de correo.
-   La interfaz debe reflejar que las fases 2, 3 y 4 pueden estar activas
    simultáneamente. No debe mostrar una fase como finalizada mientras
    existan trabajos pendientes o en ejecución de esa fase.

La barra de progreso general mide los subprocesos cerrados de la
corrida completa, sin mirar qué fase los cerró: es la misma regla de
tres del apartado 2.25.3, aplicada sobre las 25 partes de las cinco
fases. Con 6 subprocesos cerrados la barra marca 24 % (6 de 25). La
barra no se reinicia al cambiar de fase, no le importa que varias fases
corran a la vez, nunca retrocede y sólo llega al 100 % cuando el último
subproceso de la última fase está cerrado; al terminar la corrida **se queda
en 100 %** («100 % de la corrida») hasta que el analista empieza otra corrida o
cancela y deshace (regla de la versión 0.58, apartado 2.24).

-   Una fase omitida cuenta como cerrada: sus partes se cierran y la
    barra general avanza.
-   Una fase fallida deja sus partes sin cerrar: la barra general no
    llega al 100 % y el estado final lo dice.

### 2.17 Logs

Se mantienen los logs en archivos. **No se almacenarán logs en SQLite.**

-   Tres destinos de log separados, con este alcance cada uno:

    -   `execution.log`: todo lo que ocurre, en orden; es el registro completo del
        flujo y el que se mira cuando hay que reconstruir qué pasó.
    -   `errors.log`: sólo fallas de la aplicación —no se pudo abrir un archivo, sin
        permisos, una excepción—. Que esté vacío significa que la aplicación funcionó
        bien.
    -   `inconsistencias.log`: sólo incongruencias de datos entre la BASE y la
        PLANILLA, cada una con el archivo, la hoja, la fila, la persona y el motivo.
        Es el que se revisa para decidir qué corregir; el mismo texto se repite en
        `execution.log` para no perder el orden del flujo.

-   Los tres visibles en la interfaz.
-   Se guardan en archivos `.log`, dentro de la subcarpeta oculta `Logs` de la
    raíz de salida, en la estructura de carpetas de la bitácora (apartado 2.29):
    `<raíz>\Logs\<AAAA>\<MES EN LETRAS>\<DÍA>\`, con las copias de lo que se
    borre en `<raíz>\Logs\Descartados\…` (si no hay carpeta de
    salida configurada, `%LOCALAPPDATA%\FonPrebel\Salida\Logs\…`).
-   Los registros que no pudieron procesarse o enviarse (por ejemplo,
    jubilados sin correo) deben quedar registrados.
-   Los logs deben incluir información útil para diagnosticar el
    proceso: fecha/hora, nivel, lote, ejecución, fase y resultado, según
    corresponda.
-   Los logs se escriben en español. El nivel se nombra con una palabra
    del idioma (`INFO`, `AVISO`, `ERROR`) y los mensajes describen el
    proceso del aplicativo, no los de las librerías que lo componen.
-   No se registra el ruido técnico de la infraestructura: sentencias
    SQL, apertura y cierre de conexiones de base de datos y ciclo de
    vida del host. Tapa los mensajes propios y no ayuda a diagnosticar
    el proceso.
-   Cada proceso deja su entrada con su resultado: arranque con la
    versión del aplicativo, lectura y guardado de la configuración,
    comprobación de cada ruta, comprobación de cada conexión y, cuando
    existan las fases, el inicio y el fin de cada fase y de cada proceso
    dentro de la fase.
-   Un rechazo se registra con su motivo y con los campos que lo causan,
    para que el soporte no dependa de lo que el analista recuerde haber
    visto en pantalla.
-   No registrar contraseñas, secretos ni información personal
    innecesaria.
-   El historial consultable de lotes y estados operativos se guarda en
    SQLite; los logs técnicos y de ejecución permanecen en archivos
    separados.

#### La pantalla de Logs deja elegir el día

-   La pantalla de **Logs** permite **elegir el día**: con un **selector de fecha** se cargan los logs **de ese día**; si ese día **no tiene** logs, la pantalla dice **que no hay logs para cargar**; si los tiene, se cargan y se ven. Arriba, un **botón azul «Volver a los logs de hoy»** devuelve la pantalla a los logs del día de hoy. Así el analista puede consultar **cualquier día**, no sólo el de la ejecución en curso.

### 2.18 Interfaz y experiencia de usuario

-   La aplicación debe ser muy gráfica e intuitiva.
-   Indicador de fases visible en todo momento: un anillo segmentado por
    fase (Fase 1 a Fase 5), con el avance de esa fase escrito en el centro y
    el nombre de la fase debajo, junto al ícono de ojo que abre el detalle de
    sus pasos. La forma, la división, el color y el detalle están en el
    apartado 2.25.
-   Una barra de progreso general de la corrida, al estilo de los
    instaladores de Windows o Visual Studio. No hay barra por fase: el
    avance de cada fase lo marca su anillo segmentado (apartado 2.25).
-   Un solo botón principal para la corrida, con sus cuatro estados de
    color e ícono: apartado 2.26.
-   Alertas y mensajes claros cuando una fase termina o cuando se
    necesita confirmación.
-   La interfaz debe incluir las secciones descritas en el apartado
    2.19.
-   La pantalla de ejecución debe mostrar el lote activo y su
    identificador.
-   Cuando exista un lote interrumpido que pueda reanudarse, la interfaz
    debe informar al analista y ofrecer la opción de continuar el mismo
    lote.
-   La interfaz no debe presentar como enviado un correo cuyo envío no
    esté confirmado.

### 2.19 Estructura de la interfaz

La interfaz se divide en secciones separadas para que se vea limpia y
ordenada, sin todo amontonado. Se propone una navegación lateral con
estas secciones:

-   **Ejecución:** indicador de fases, lote activo, botones de inicio,
    opción de reanudación, barras de progreso y alertas.
-   **Historial:** consulta de lotes anteriores, ejecuciones,
    resultados, estados de fases y correos enviados/fallidos/pendientes, con la tabla de
    lotes, la búsqueda y el detalle expandible del apartado 2.31.
-   **Logs:** log de ejecución, log de errores y log de inconsistencias,
    cada uno en su propio panel (apartado 2.17).
-   **Configuración:** correo y credenciales, rutas de los insumos y las
    rutas de salida (sección **Carpetas de PDFs y Reportes de salida**: la
    carpeta de salida —raíz que contiene `PDFs` (con `Descartados` dentro),
    `Respaldo`, `Reportes` y `Logs` (oculta, con `Descartados` dentro)—, la
    ruta de reportes (opcional: la app crea siempre dentro la subcarpeta
    `Reportes`) y la ruta de la
    bitácora como dato de solo lectura), intervalos y demás parámetros
    editables (apartado 2.9).
-   **Métricas:** sección aparte, porque su contenido es distinto al de
    la operación diaria (ver apartado 2.22).
-   **Conexiones:** pruebas de los archivos y del correo (ver apartado
    2.14).
-   **Inicio de sesión:** pantalla de acceso a la aplicación. Se
    desarrolla al final (ver apartado 2.23).
-   En esta versión la aplicación **no pide inicio de sesión**: la
    entrada «Inicio de sesión» **no aparece** en el menú lateral. En el
    **pie del menú lateral, abajo a la izquierda, donde estaba esa frase**,
    se muestra la **versión de la aplicación** como «Versión 0.1.0», que se
    lee del ensamblado y no se escribe a mano, de modo que cambia sola
    cuando cambia la versión del proyecto. La pantalla de inicio de
    sesión **se conserva en el código** por si en otra versión se decide
    activarla.

Se implementan como secciones de la misma aplicación; si más adelante
crecen, pueden separarse en módulos.

### 2.20 Estilo visual

-   Aspecto profesional, intuitivo y agradable.
-   Fondo blanco, con el logo de la empresa como marca de agua grande,
    visible en cualquier sección.
-   Los componentes son ligeramente transparentes para que el logo se
    vea detrás de ellos.
-   Deseable: tema claro y oscuro, manteniendo estables el fondo, la
    marca de agua y los componentes en ambos.
-   El logo lo entrega el analista dejando el archivo en la raíz del
    proyecto. El equipo de desarrollo debe moverlo a la carpeta
    `Assets/` y registrarlo como recurso de la aplicación, para que
    viaje dentro del ejecutable.
-   No se debe inventar ni sustituir el logo. Si el archivo no está
    disponible, se solicita.
-   Pendiente: nombre y formato del archivo del logo.

### 2.21 Notificaciones

-   Al terminar cada fase, la aplicación muestra una notificación
    flotante en la esquina inferior derecha de la pantalla, al estilo de
    Windows, si es técnicamente posible.
-   La aplicación sigue trabajando en segundo plano mientras el analista
    hace otras cosas, y la notificación le avisa cuándo volver.

### 2.22 Métricas

Debe existir una sección independiente llamada **Métricas**, destinada
a consultar contadores y estadísticas del funcionamiento del aplicativo.
No debe confundirse con el modal de seguimiento de una ejecución activa:
el modal muestra el avance en tiempo real del trabajo actual, mientras
que Métricas presenta información acumulada e histórica.

Indicadores iniciales propuestos para el tablero:

-   Total de lotes creados.
-   Total de ejecuciones realizadas, incluyendo reanudaciones.
-   Cantidad de lotes completados, en curso, interrumpidos y con errores.
-   Total de jubilados procesados.
-   Total de PDFs generados correctamente y con error.
-   Total de correos confirmados como enviados, fallidos, pendientes o
    con resultado incierto.
-   Porcentaje de éxito de los procesos y de los envíos, mostrando
    siempre el numerador y denominador utilizados.

Los indicadores deben poder consultarse de forma global y, cuando
corresponda, filtrarse por periodo o lote. Los valores deben calcularse
a partir de los registros persistidos en SQLite; no se deben mantener
contadores independientes que puedan desincronizarse del historial.

La lista anterior es una propuesta inicial. Los indicadores definitivos,
filtros, gráficos y periodos de comparación quedan pendientes de
confirmación.

#### Los indicadores, ya definidos

-   **Cada lote se clasifica por cómo terminó.** El indicador «Éxito de los
    procesos» cuenta los lotes en cuatro grupos y muestra el porcentaje con su
    numerador y su denominador:
    -   **Éxito total**: se generaron todos los PDFs posibles y se enviaron
        todos los correos que corresponded.
    -   **Éxito parcial**: el lote terminó, pero faltó algo: un PDF que no se
        pudo generar o un correo que no salió. **Un lote completado nunca es
        un fracaso**, aunque alguna de sus fases haya quedado registrada como
        fallida: si el ciclo terminó, el lote se cuenta como éxito total o
        parcial según lo que haya quedado pendiente.
    -   **Fracaso**: la corrida falló o el lote no llegó a procesarse.
    -   **Detenido o descartado por el analista**: el proceso terminó por
        decisión del analista («Detener aquí» o «Cancelar y deshacer»); no es
        un éxito ni un fracaso.
-   **Los fallos se agrupan por causa.** El indicador «Fallos por causa» cuenta
    los fallos de envío y de fase agrupados por su motivo: falta de correo,
    falta de PDF, adjunto del PDF, confirmación del destinatario, escritura
    del asunto, pulsación de «Enviar», sesión de correo caída y otros motivos.
    Los que no entren en esas categorías se cuentan como «otros», nunca se
    pierden.
-   **El tiempo medio por fase se calcula de lo registrado.** El indicador
    «Tiempo medio por fase» muestra, para cada fase, el tiempo promedio que
    tardó en las corridas en que se ejecutó, y cuántas corridas.lo hicieron.
-   **Los indicadores se pueden filtrar por periodo.** Además del filtro por
    lote, hay un filtro por periodo (año y mes) que acota los indicadores a
    ese mes; sin filtros, los indicadores son acumulados de todo el histórico.
-   **El detalle de cada tarjeta se lee solo, y no hay botones sueltos.** El
    detalle se despliega **dentro de la tarjeta** con una **flecha** (abajo al
    cerrado, arriba al abierto) y, al abrirse, **la tarjeta crece**; cerrada,
    todas las tarjetas miden lo mismo. No hay botones «Ver detalle» debajo de
    las tarjetas. Cada línea está redactada en palabras, de modo que se entienda
    qué cuenta sin depender de la tarjeta de arriba.
-   **Los títulos y las cifras se entienden solos.** Se ven de un vistazo, con
    su rótulo: los **éxitos totales**, los **éxitos parciales**, los **fracasos**,
    los **cancelados** y los **detenidos o descartados por el analista**; el
    **total de correos enviados** y los demás estados del correo; y los **PDFs
    generados** con sus estados. Ninguna cifra aparece sin rótulo.
-   **La tarjeta «Comparación entre periodos» no existe.** Salió de la lista
    de indicadores «pendientes de confirmación» (§5.6) y no aporta nada: se
    elimina del tablero.
-   Pendientes de confirmación: los **gráficos**.

#### Las tarjetas se ven iguales y las cuentas cuadran

-   **Todas las tarjetas tienen el mismo ancho y el mismo alto.** Hoy cada
    tarjeta se ajusta a su texto y las que tienen más líneas quedan más altas:
    un tablero con tarjetas de tamaños distintos se ve descuidado y no
    permite comparar de un vistazo. Las tarjetas de Métricas se dibujan con
    la **misma medida** y, si una tiene más detalle del que cabe, ese detalle
    va **debajo, desplegable** (se abre y se cierra), nunca ensanchando ni
    alargando la tarjeta.
-   **Cada cuenta cuenta lo que dice su rótulo.** Los desgloses de una tarjeta
    **suman lo mismo que el número grande**, y los subtotales de los lotes
    suman el total de lotes:
    -   Los lotes se cuentan por su estado real: los **cancelados** son los
        cancelados, y los **terminados por el analista** van en su propia línea
        (no dentro de «cancelados»). Los lotes **listos para reanudar** van en
        su propia línea. Con eso, las líneas del desglose suman el total de
        lotes guardados.
    -   La tarjeta de envíos separa **quién se puede notificar** de **quién no
        tiene correo**: los «correos pendientes de enviar» son los que tienen
        correo y todavía no salieron; los que **no tienen correo** van en su
        propia línea, porque nunca van a enviarse y no son pendientes de envío.
        El **número grande** de la tarjeta es el **total de destinatarios
        considerados en el envío** y el desglose lo **particiona** (enviados,
        fallidos, inciertos, en envío, pendientes de enviar y sin correo): las
        líneas suman el número grande, sin repetir ni perder a nadie.
    -   La tarjeta de PDFs separa los **pendientes** de los **descartados**:
        un PDF descartado no está pendiente de nada.
    -   Cuando un indicador depende de una cifra que la aplicación todavía no
        calcula (por ejemplo el éxito de los procesos o el tiempo medio por
        fase), la tarjeta sigue marcada como **pendiente de definir**; no se
        inventa un número.
-   **Los contadores no se cuentan lote por lote.** Al refrescar Métricas no se
    hace una consulta por lote: se leen los destinatarios de los lotes del
    filtro en una sola consulta.

### 2.23 Inicio de sesión y control de acceso

**Esta funcionalidad se desarrolla al final**, cuando el resto de la
aplicación esté terminado y se tenga la información de la base central.
Todo lo no definido queda marcado como pendiente y no debe inventarse.

Requisito de seguridad: para usar la aplicación, la persona debe
iniciar sesión con un usuario. La aplicación debe dejar registro de
cada sesión.

#### 2.23.1 Base de datos central

-   Motor: SQL Server. Es la base de datos que se maneja en la empresa.
-   Alcance: está pensada para varios aplicativos de la empresa. No es
    una base local de este aplicativo.
-   Estado actual: en planeación. Todavía no existe ni se tiene acceso.
-   Contenido previsto: tabla de usuarios, contraseña de cada usuario y
    a qué aplicativo o cliente pertenece.
-   Uso en este aplicativo: solo el inicio de sesión. La aplicación le
    consulta si el usuario tiene acceso. No se crean tablas de este
    aplicativo en ella.
-   Acceso: desde el equipo del analista hacia la base central.
-   Se propone que la aplicación no descargue contraseñas y que la
    verificación la haga la base, con las contraseñas almacenadas con
    hash. Debe confirmarse con quien administre la base.

#### 2.23.2 Dos tipos de credenciales

| Credencial | Para qué sirve | Dónde vive |
|---|---|---|
| Usuario y contraseña de inicio de sesión | Entrar a usar el aplicativo. | Base central de SQL Server. |
| Contraseña de la cuenta de correo | Funcionamiento interno: enviar los correos. | SQLite local, cifrada con DPAPI (apartado 2.10). |

La SQLite local no contiene usuarios del aplicativo.

#### 2.23.3 Registro de sesiones

-   Cada inicio de sesión debe registrarse, incluyendo cuánto duró la
    sesión y cuándo se desconectó.
-   Dónde se guarda este registro (base central o local) está pendiente.
    Los logs técnicos siguen en archivos (apartado 2.17), no en SQLite.

#### 2.23.4 Diseño

-   La autenticación se define como un contrato en la capa Application,
    por ejemplo `IAuthenticationService`, con su implementación en
    Infrastructure. Así puede incorporarse al final sin modificar los
    casos de uso de las fases.
-   Se propone acceder a la base central con EF Core, con un contexto y un
    proveedor (SQL Server) independientes de los de la base local.
-   La cadena de conexión y cualquier credencial de servicio no se
    guardan en texto plano (apartado 2.10). Cómo se configuran queda
    pendiente.
-   Se propone incluir la base central entre las conexiones verificadas
    (apartado 2.14) cuando exista.
-   Si la base central no está disponible, se recomienda bloquear el
    acceso por tratarse de un tema de seguridad. La decisión está
    pendiente.
-   Los pendientes de esta sección están en el apartado 5.8.

------------------------------------------------------------------------

#### 2.23.5 Almacenamiento de contraseñas

Esta regla aplica a las contraseñas de los usuarios del aplicativo, que
viven en la base central (apartado 2.23.1). No aplica a las credenciales
de servicio del apartado 2.10.

Ninguna contraseña se guarda de forma reversible, ni siquiera cifrada. Se
guarda solo un derivado del que no se pueda volver a la contraseña.

-   **Función de derivación lenta.** Se usa **Argon2id** con un mínimo de
   19 MiB de memoria, 2 iteraciones y 1 hilo (m=19456 KiB, t=2, p=1), o
   **PBKDF2-HMAC-SHA256 con al menos 600.000 iteraciones**. Cualquiera de
   las dos es aceptable; el parámetro elegido se documenta en la
   implementación.
-   **Sal por usuario.** Sal aleatoria distinta para cada contraseña, de
   al menos 16 bytes, guardada junto al derivado.
-   **Prohibido el hash rápido.** No se usa MD5, SHA-1, SHA-256 ni
   SHA-512 "pelados" para contraseñas. Son funciones pensadas para
   calcularse rápido, y esa velocidad es justamente la que le permite a
   quien se lleva la base probar miles de millones de candidatas por
   segundo.
-   **Prohibido el cifrado reversible.** Guardar la contraseña cifrada
   permite recuperarla; el requisito es que no se pueda.
-   **Comparación en tiempo constante** al verificar, para no filtrar
   información por el tiempo de respuesta.
-   **Sin contraseñas en logs, mensajes de error, configuración ni
   pantalla.** Aplica la misma regla del apartado 2.17.
-   La contraseña nunca se muestra, ni al administrador. Cuando hay que
   restablecerla se reemplaza por una nueva; la anterior no se recupera.

**Nota de alcance:** la contraseña que la aplicación usa para conectarse a
la base central es una credencial de servicio, no una contraseña de
usuario: se rige por el apartado 2.10.

### 2.24 Ejecución visible: alertas, fases omitidas y cronómetro

#### 2.24.1 Barra de alerta permanente

En la parte superior de la ventana hay una barra de estado de la
configuración. No es un modal y no bloquea nada.

-   Si el correo no está configurado, muestra en tono de advertencia: "El
    correo no está configurado. No se procesará el envío de correos, en
    caso de existir documentos por enviar."
-   Si no hay carpeta de salida configurada, agrega: "No hay carpeta de
    salida configurada. No se generarán PDFs."
-   Si no hay ruta de reportes configurada, no hay advertencia: el informe se
    genera en `Reportes\` de la raíz de salida, o en la subcarpeta `Reportes` de
    la carpeta donde se guardan los reportes si está configurada (apartado 2.12.2).
-   Cuando todo está configurado, la barra **desaparece**. Una advertencia
    que nunca se apaga deja de leerse.
-   La barra no impide iniciar el proceso: informa qué va a dejar de
    hacerse.

Además de la barra, el indicador de fases marca cada fase omitida con su
motivo, por ejemplo "Fase 4 — omitida: sin correo". Lo que no se va a
ejecutar tiene que verse donde el analista mira, no solo en un cartel.

#### 2.24.2 Pausa cuando el archivo destino está bloqueado

El proceso no se aborta por un archivo abierto:

1.  Antes de escribir, la aplicación intenta abrir el Consolidado 2 en
    exclusiva.
2.  Si está bloqueado, reintenta un mínimo de tres veces en dos segundos
    —un cliente de sincronización puede bloquear el archivo por un
    instante— y recién entonces pasa a pausa.
3.  En pausa, el lote queda con su estado persistido y un panel visible con
    el nombre del archivo y la instrucción de cerrarlo. Hay un botón de
    play para continuar.
4.  Al reanudar, se reintenta el acceso y se revalidan las huellas de los
    dos insumos antes de escribir.
5.  Si la aplicación se cierra estando en pausa, al abrirla encuentra el
    lote igual y ofrece reanudar.

La pausa ocurre **antes** de comenzar a escribir, nunca en el medio. La
escritura es de una sola vez, desde lo calculado en memoria.

#### 2.24.3 Escritura en memoria y reemplazo

-   Todo el cálculo se hace en memoria. El archivo del analista no se toca
    hasta el final.
-   Al final se escribe el resultado y se reemplaza el archivo en un solo
    paso. Si algo falla antes del reemplazo, el original queda intacto.
-   No se generan copias, réplicas ni archivos con sufijos: al terminar hay
    un solo archivo, el mismo, actualizado.
-   Antes de implementar esto sobre archivos reales se exige la prueba de
    fidelidad del Anexo H.2.

#### 2.24.4 Fases omitidas y envíos pendientes

La ausencia de un dato opcional no bloquea el proceso; cambia hasta dónde
llega.

| Situación | Qué hace la aplicación | Estado final |
|---|---|---|
| Sin carpeta de salida | Completa el Consolidado 2 y termina | "Terminado sin PDFs" |
| Con carpeta de salida, sin correo | Genera los PDFs y termina | "Terminado sin correos" |
| Con todo | Corre las cinco fases | "Terminado" |

**No hay cola de correos.** Si el correo se configura después, se vuelve a
ejecutar la fase 4 sobre el mismo lote: la aplicación no repite los envíos
ya confirmados como enviados y envía los pendientes. Nada se pierde y nada
se duplica.

El estado final nunca dice solamente "terminado". Nombra las fases que se
ejecutaron y las que se omitieron, con su motivo.

#### 2.24.5 Cronómetro por fase

-   La pantalla de ejecución muestra un cronómetro por cada fase: corriendo
    en la activa, detenido en las terminadas, y el tiempo total acumulado.
-   Las marcas de inicio y fin de cada fase se persisten; los campos ya
    existen en el modelo de datos.
-   Al terminar, la duración de cada fase queda en el historial del lote.
-   Las duraciones alimentan la sección de métricas (apartado 2.22), para
    comparar un mes con otro sin que nadie cronometre a mano.
-   El cronómetro usa un temporizador de interfaz y el trabajo corre en
    segundo plano: la ventana nunca se congela y el reloj no miente.
-   La interfaz no bloquea al analista: puede seguir navegando por la
    aplicación o usar otras aplicaciones del sistema mientras el proceso
    corre.

#### El avance se queda lleno al terminar la corrida y vuelve a cero al empezar otra

Mientras la corrida está en marcha, los anillos, porcentajes y contadores muestran su
avance.

-   Al **terminar** una corrida (completada, fallida, cancelada o detenida), los **cinco anillos se quedan llenos** —con el color que corresponda a cada fase— y el **progreso general** marca **«100 % de la corrida»**: la pantalla sigue mostrando **el resultado de esa ejecución** (qué fases se completaron y cuáles no). El tablero **no se reinicia solo**: los anillos y el progreso vuelven a cero **únicamente cuando el analista empieza una nueva corrida** («Nueva ejecución» o «Iniciar proceso») o cuando cancela y deshace. Mientras el analista no inicie otra corrida, **debe ver los anillos llenos** y el 100 %; la cabecera sigue mostrando el lote y su estado (por ejemplo «LOT-005 · Completado»).

Lo que se conserva en disco y en la base (PLANILLA, PDFs, correos ya enviados, informe)
depende de la salida elegida; lo que cambia con la versión 0.58 es lo que se ve en el
tablero: **el resultado de la corrida terminada se queda a la vista y no se borra solo**.
Una corrida nueva parte de cero por sí sola. Al **abrir o reintentar un lote cargado**,
las fases ya `COMPLETADA` muestran su anillo y contadores **llenos** (no en 0) y las
fases pendientes quedan en 0; una fase en ejecución o esperando confirmación conserva el
aviso de detalle no guardado. Al abrir la aplicación **sin ninguna corrida en marcha**,
los cinco anillos quedan en cero de forma uniforme: nunca unos llenos y otros en cero.
(Esta regla **sustituye** a la regla S131 de las versiones 0.45/0.46 —«los anillos se
reinician al terminar cualquier corrida»— y a la de la 0.44, que conservaba el avance al
terminar la corrida; ninguna otra regla vigente de este documento puede decir que los
anillos o el progreso general vuelven a 0 al terminar una corrida.)

**El anillo de la Fase 5 se ve llenarse.** Al generar el informe de
notificaciones, el anillo de la Fase 5 llega al 100 % (sus tres partes: armar
las tablas, escribir el Excel y cerrar el lote) y **se queda lleno** al terminar la
corrida: el tablero no se reinicia solo (regla de la versión 0.58).

**Los pasos de la Fase 5 se ven en vivo y dicen la verdad.** La fase arranca sola al
terminar el envío de correos (Fase 5, regla 9) y cada paso se marca cuando de verdad
ocurrió: la marca de «armar las tablas del informe» no se pone verde antes de armar las
tablas, se cede el turno de pintado después de cada marca para que se vean las
transiciones (rojo, ámbar y verde), y **el paso en curso se muestra junto al indicador de
la fase** (por ejemplo, «Escribe el Excel del informe»). El anillo de la Fase 5 llega al
100 % y se queda lleno al terminar la corrida, porque el tablero no se reinicia solo:
los anillos y el progreso general vuelven a cero únicamente cuando el analista empieza
otra corrida o cancela y deshace (regla de la versión 0.58). Al terminar la corrida y
**volver a Ejecución**, la fase 5 y el informe siguen siendo coherentes: el estado del
lote recién terminado no desaparece al navegar.

**El lote mostrado no es el lote actual.** Cuando la pantalla muestra un lote
cargado, ese lote es sólo el que se está operando: el botón de juego **arranca
un lote nuevo** con la PLANILLA del momento cuando corresponde y nunca reinicia
por su cuenta las fases de un lote ya avanzado, ni le reenvía correos.

**Una fase cuya fase siguiente ya corrió se muestra llena.** Las fases corren en orden, así
que si la fase siguiente llegó a ejecutarse, la anterior hizo su trabajo: al reabrir un
lote, una fase que quedó persistida como `FALLIDA` **pero cuya fase siguiente ya corrió**
se muestra **llena** (100 %), no en cero. Un anillo en cero junto a una fase posterior
completa no puede ser cierto. Sólo se muestra en cero —o como fallida— cuando ninguna fase
posterior llegó a ejecutarse.

**El anillo muestra el porcentaje con su símbolo.** En el centro de cada anillo, junto al
número, aparece el símbolo `«%»» (por ejemplo `100 %`), para que se lea como un
porcentaje y no como una cantidad.

#### Si un archivo está abierto, el play no se habilita

Antes de habilitar el botón, la aplicación comprueba que **la BASE y la PLANILLA se
puedan escribir**. Si alguna está abierta —por ejemplo, abierta en Excel—, el play
queda **inactivo** y la alerta **nombra cuál de las dos hay que cerrar** y por qué: el
sistema no puede escribir sobre un archivo que otro programa tiene tomado.

#### La PLANILLA tiene que llegar vacía en las dos columnas que se llenan

Si la PLANILLA trae **valores monetarios ya escritos en las celdas de las pólizas**
—la cuota mensual y el total mensual de la póliza—, la aplicación avisa **antes de
empezar** que esas celdas tienen que estar vacías: **el sistema no reemplaza los
valores que ya están establecidos** y, con las celdas llenas, no puede calcular los
totales.

#### Las rutas de los insumos no pueden estar cruzadas

-   **Las rutas de los insumos no pueden estar cruzadas.** Antes de dejar jugar, la aplicación comprueba que el **Consolidado 1** (de donde saca las cuotas) y el **Consolidado 2** (la planilla que rellena el analista) **no apunten al mismo archivo y a la misma hoja**: si lo hacen, el botón de juego **queda deshabilitado** y aparece una **leyenda amarilla** que lo dice con claridad y señala **Configuración → Insumos** para corregirlo. Comprueba también que la hoja del Consolidado 1 **traiga algún importe en `CUOTA MENSUAL`**: si no trae ninguno, la Fase 2 no podría completar ningún grupo, así que el botón de juego **queda deshabilitado** y la leyenda **nombra el archivo, la hoja y la columna** que falta. Con las rutas correctas, el botón se habilita y **no hay leyenda**. El aviso de «el archivo está abierto» sigue siendo un aviso, no un bloqueo nuevo.
-   El **cruce de rutas se avisa siempre**, incluso con el archivo abierto en Excel: comparar archivo y hoja no necesita leer el archivo. Sólo la comprobación de si la BASE trae importes necesita leerla, y si el archivo está abierto se avisa de que no se pudo comprobar. La leyenda dice qué corregir y dónde (Configuración → Insumos), y el botón de juego queda deshabilitado mientras el cruce siga igual.

Los chequeos previos —archivo abierto, celdas llenas y rutas cruzadas— se **vuelven a evaluar solos**: si
el analista limpia las celdas o cierra el archivo, la aplicación lo detecta sin reiniciar,
la leyenda desaparece y el play se habilita; si el archivo vuelve a quedar lleno o
abierto, la leyenda aparece y el play se inactiva. El chequeo de las rutas de los insumos
se re-evalúa al cambiar las rutas o las hojas en Configuración.

#### El estado de la corrida se relee al terminar y la corrida interrumpida no crea lotes nuevos

-   Al **terminar una corrida** (completada, fallida, cancelada o detenida) la pantalla de Ejecución **vuelve a leer el estado**: la cabecera del lote, su estado y la hora de actualización quedan al día, y los anillos vuelven a reflejar el estado de la corrida. **Al terminar, los cinco anillos se quedan llenos y el progreso general marca «100 % de la corrida»**; sólo vuelven a cero cuando el analista empieza otra corrida o cancela y deshace (regla de la versión 0.58, apartado anterior: reemplaza el reinicio automático, regla S131 de las versiones 0.45/0.46).
-   Una **corrida interrumpida** (una ejecución que quedó «en ejecución» sin proceso vivo) **no deja empezar otra**: la pantalla muestra el aviso de corrida interrumpida con sus dos salidas («Reanudar validando huellas» y «Cancelar») y el botón de juego queda **deshabilitado**, en vez de crear un lote nuevo por cada pulsación.
-   Los **lotes huérfanos** que quedaron «en ejecución» por una corrida fallida **se pueden cancelar desde el Historial** y, al volver a Ejecución, la pantalla queda sin lote activo y el botón ofrece «Iniciar proceso»; el lote cancelado no deja anillos a medias: si en la sesión hubo una corrida terminada, el tablero sigue mostrando su resultado, y si no la hubo, los cinco anillos quedan en cero de forma uniforme (regla de la versión 0.58).

### 2.25 Indicador de fase: anillo segmentado

El indicador de fases deja de ser una bolita y pasa a ser un anillo
partido en tantas partes como subprocesos tenga cada fase, con el avance
de esa fase escrito en el centro. La forma, la división y el color son
requisitos, no una sugerencia de estilo.

#### 2.25.1 Subprocesos por fase: la fuente de verdad de la división

Un **subproceso principal** es un paso que el analista reconoce como
paso: algo que la aplicación hace a la vista y que termina o falla por
su cuenta. Abrir una hoja, leer una fila o escribir una celda no son
subprocesos: son partes de un subproceso.

La tabla siguiente es el insumo del anillo y de la barra general. Si un
subproceso se agrega, se quita o cambia de orden, cambia la cantidad de
partes del anillo y la tabla se actualiza en la misma versión de este
documento: no se deja para después.

| Fase | Subprocesos | Partes del anillo | Valor de cada parte |
| --- | --- | --- | --- |
| 1. Lectura y validación de los dos insumos | 5 | 5 | 20 % |
| 2. Cruce y llenado del Consolidado 2 | 8 | 8 | 12,5 % |
| 3. Generación de PDFs | 5 | 5 | 20 % |
| 4. Envío por correo | 4 | 4 | 25 % |
| 5. Informe de notificaciones | 3 | 3 | 33,3 % |
| **Corrida completa** | **25** | — | 4 % cada uno |

La lista de cada fase, en orden de ejecución. Un subproceso marcado
como **falta** es parte de la fase según esta especificación, pero la
aplicación todavía no lo ejecuta: su parte del anillo queda vacía y la
fase no puede llegar al 100 % hasta que exista.

**Fase 1 -- Lectura y validación de los dos insumos (5 partes)**

1.  Revisa la BASE: la abre, comprueba que la hoja elegida exista y que
tenga las columnas que necesita.
2.  Revisa la PLANILLA: lo mismo con el Consolidado 2.
3.  Cuenta las filas de cada hoja y deja dicho cuántas trae cada archivo
para la fase 2.
4.  Comprueba que la PLANILLA esté cerrada: abre el archivo destino para
escribir y, si otro programa lo tiene tomado, deja la fase en pausa con el
nombre del archivo y espera a que el analista lo cierre.
5.  Deja registrado en el lote lo que se leyó y las horas de la fase.

**Fase 2 -- Cruce y llenado del Consolidado 2 (8 partes)**

1.  Cruza los dos archivos y arma el llenado en memoria: índice por
cédula y póliza, grupos, cuota mensual y total del grupo.
2.  Aparta los grupos con incongruencia, los deja intactos y los anota
con archivo, hoja, fila, cédula, póliza y motivo.
3.  Pide confirmación antes de escribir: ruta, grupos, cuotas, totales
y combinaciones.
4.  Guarda un respaldo del libro, verificado por tamaño y hash, en la
    subcarpeta `Respaldo` de la raíz de salida, con la estructura año/mes en
    letras/día de esa ejecución y el nombre del archivo original con el código del
    lote al final (`<nombre original> <CÓDIGO DEL LOTE>.xlsx`, apartados 2.12.2 y
    2.28 r15).
5.  Escribe las cuotas, los totales y las combinaciones sobre una copia
temporal.
6.  Comprueba lo que quedó escrito: valores, totales, combinaciones y
que nada más cambió.
7.  Reemplaza el archivo del analista en un solo paso, con reintentos.
8.  Deja registrado el estado y las horas de la fase.

**Fase 3 -- Generación de PDFs (5 partes). Nueva sin construir.**

1.  Comprueba si hay carpeta de salida; si no hay, la fase se omite y se
informa el motivo.
2.  Genera un PDF por jubilado, con sus rubros en dos tablas.
3.  Protege cada PDF con la cédula del jubilado.
4.  Guarda cada PDF en la subcarpeta `PDFs` de la raíz de salida, con la estructura año/mes en letras/día/lote.
5.  Deja registrado el resultado de cada jubilado.

**Fase 4 -- Envío por correo (4 partes). Nueva sin construir.**

1.  Prepara la lista de correos disponibles: deja fuera a quien no tiene
correo, lo registra y no lo cuenta como envío.
2.  Envía los correos, uno por uno, sin congelar la ventana.
3.  Deja registrado el estado de cada envío: enviado, fallido, pendiente
o incierto.
4.  Al reanudar, no reenvía lo ya confirmado.

**Fase 5 -- Informe de notificaciones (3 partes). Nueva sin construir.**

1.  Arma las dos tablas del informe: notificados y no notificados con su
motivo, con el lote y las fases omitidas.
2.  Escribe el Excel en la carpeta donde se guardan los reportes —la que el
    analista indicó en Configuración, con la subcarpeta `Reportes` que la
    aplicación crea siempre dentro, o la subcarpeta `Reportes` de la raíz de
    salida si no la configuró (apartado 2.12.2):
    la falta de ruta de reportes no bloquea el informe.
3.  Cierra el lote como terminado con este informe.

Hoy las fases 1 y 2 llegan al 100 %: sus trece subprocesos existen y se
cierran. Las fases 3, 4 y 5 no están construidas, así que sus anillos
quedan en 0 % y la barra general de la corrida no puede pasar del 52 %
(13 de 25) hasta que se construyan. Que un anillo se detenga es el dato
correcto, no un defecto: marca la brecha entre lo especificado y lo
construido.

#### 2.25.2 Forma, medidas y lectura

-   Anillo, no disco: el centro queda libre para el porcentaje.
-   Los cinco anillos comparten el mismo diámetro exterior, 56 px, para
    que la fila no salte de tamaño al cambiar de fase. A 44 px la
    separación entre partes medía entre 1,3 y 2 px y el ojo leía un
    anillo continuo: el diámetro subió para que las partes se cuenten.
-   La separación entre dos partes es un sexto del arco de la parte y
    nunca baja de 3 px de ancho visible: la separación es lo que permite
    contar el avance de un vistazo, y dos partes contiguas sin corte se
    leen como una sola.
-   Con hasta diez partes el diámetro no cambia; con más de diez el
    anillo crece hasta que cada parte tenga al menos 4 px de arco, para
    que las partes sigan contándose en lugar de fundirse.
-   Las partes ya cumplidas se pintan llenas; las que faltan quedan en
    gris neutro.
-   En el centro va el porcentaje de la fase, con el mismo color de las
    partes cumplidas. El número de la fase y su nombre siguen debajo del
    anillo, sin cambiar de lugar.
-   El color nunca es la única señal: el porcentaje siempre está escrito
    y la etiqueta de estado sigue nombrando el estado con palabras.

#### 2.25.3 División y porcentaje: regla de tres

-   La cantidad de partes no es fija ni igual entre fases: es la
    cantidad de subprocesos principales de esa fase, según el apartado
    2.25.1.
-   Todas las partes valen lo mismo. El porcentaje de la fase es la
    regla de tres directa: partes cumplidas sobre partes totales,
    multiplicado por cien.
-   Con las ocho partes de la fase 2 cada una vale 12,5 %: el
    indicador muestra 0, 12,5, 25, 37,5 y así hasta 100. Cuando la
    parte no da un número entero el porcentaje se escribe con un
decimal. No se muestran valores que no se puedan alcanzar con partes
enteras.
-   Una parte se cierra sólo cuando la aplicación puede probar que el
    subproceso terminó. Que el proceso siga vivo no cierra nada.
-   Un subproceso que falla deja su parte marcada como fallida: no se
    pinta como cumplida ni se borra del anillo.
-   Un subproceso omitido (alerta y continuar, apartado 2.24.4) cierra
    su parte con la marca de omitido y cuenta para llegar al 100 %: la
    fase termina, pero lo dice.
-   El porcentaje de una fase nunca retrocede mientras la fase corre.

#### 2.25.4 Orden de llenado y fase activa

-   Las partes se llenan en el sentido de las agujas del reloj, desde
    las doce en punto, y en el orden de ejecución: el primer subproceso
    es la primera parte.
-   No se saltea una parte: si un subproceso posterior termina, no pinta
    el hueco que dejó uno anterior.
-   La parte del subproceso que está corriendo se distingue del resto
    sin cortarla a la mitad: se marca como en curso con una animación
    suave, y recién pasa a llena cuando el subproceso cierra.
-   Mientras la fase corre, el anillo conserva el giro que ya tiene hoy
    el anillo del indicador; el giro no reemplaza al porcentaje ni al
    llenado de las partes.

#### 2.25.5 Los pasos de la fase: tarjeta con el detalle

La ruleta de tres posiciones se retira. No alcanzaba: mostraba el paso en
curso y dos vecinos, y dejaba sin respuesta las preguntas que el analista
hace de verdad — cuántos pasos tiene la fase, cómo se llaman y cuáles
faltan.

-   Debajo del anillo va el nombre de la fase y un **ícono de ojo**. Al
    pasar el puntero sobre el ojo, o al pulsarlo, se abre la tarjeta del
    detalle de esa fase.
-   La tarjeta lleva el nombre de la fase, su porcentaje, y **una fila por
    subproceso** de la fase, en el orden de ejecución del apartado 2.25.1.
    Cada fila tiene el nombre del paso, su barra y su porcentaje.
-   La barra de un paso está llena cuando el subproceso está cerrado y vacía
    cuando no. Un subproceso es atómico: no hay medios pasos, así que cada
    barra vale 0 % o 100 %. El porcentaje de la fase sigue siendo la regla de
    tres de los cerrados sobre el total (apartado 2.25.3).
-   La tarjeta se lee en columna: si un nombre es largo se parte en dos
    líneas dentro de su fila, nunca se recorta. Todos los pasos se ven; si
    no entran en la altura disponible, la tarjeta tiene su propio
    desplazamiento.
-   Estados de una fila: cerrado con la barra llena en el color de la rampa;
    en curso con la barra vacía y la marca de en curso; fallido con la barra
    vacía en rojo; omitido con la barra llena en ámbar; pendiente con la
    barra vacía en gris.
-   La tarjeta es de sólo lectura: desde ahí no se ejecuta ni se cambia nada.
    Se cierra al salir o al pulsar fuera, y no tapa el anillo de la fase que
    se está mirando.
-   El giro del anillo no depende de la tarjeta: la tarjeta se abre cuando el
    analista quiere, y mientras está abierta el avance sigue su curso.

#### 2.25.6 Color

El anillo recorre una sola rampa de color a medida que avanza, y el
porcentaje del centro toma el color de las partes cumplidas.

| Avance de la fase | Color de referencia |
| --- | --- |
| 0 % | Gris neutro en todo el anillo y en el número |
| Primer tramo | Rojo vino a rojo |
| Tramo medio | Naranja a ámbar |
| Tramo alto | Amarillo verdoso a verde claro |
| 100 % | Verde oscuro, todas las partes llenas y sin gris |

-   La muestra aprobada por el analista es el criterio de aceptación del
    color; si el valor implementado no coincide con ella, gana la
    muestra.
-   El rojo se reserva para la fase que arrancó y está en problemas: una
    fase fallida o con alerta bloqueante pinta su anillo en rojo, con el
    mismo color de error que ya usa la aplicación.
-   Una fase terminada con avisos cierra en verde oscuro, con las partes
    omitidas marcadas en ámbar: terminó, y se ve que no terminó limpia.

#### 2.25.7 Lo que el anillo no hace

-   No inventa avance: si la aplicación no puede probar que un
    subproceso terminó, el anillo se queda donde estaba.
-   No reemplaza a la barra de progreso general del apartado 2.16: el
    anillo mide una fase, la barra general mide la corrida completa.
-   No muestra fracciones de parte ni porcentajes intermedios inventados
    para "que se mueva".

### 2.26 Acciones y marcas de la interfaz

**El botón principal de Ejecución**

-   Hay **un solo** botón para actuar sobre la corrida: redondo, sólo con
    ícono, centrado **arriba** del contenido, y visible con y sin lote
    cargado. El pie de la pantalla no tiene botones de acción.
-   Una sola fuente decide ícono, tooltip, habilitado y color. Los cuatro
    estados son:
    -   **falta la configuración mínima**: verde opaco, ícono de play,
        deshabilitado;
    -   **se puede iniciar o reanudar**: verde vivo, ícono de play, habilitado;
    -   **corriendo**: verde vivo, ícono de pausa, habilitado;
    -   **en pausa pedida por el analista**: amarillo, ícono de play,
        habilitado.
-   **Con el lote listo para enviar** (fase 3 COMPLETADA, al menos un destinatario con PDF
    `GENERADO` y correo, y correo activo configurado), el mismo botón sigue verde vivo con
    el ícono de play y su leyenda y su nombre accesible dicen «Enviar correos»: al pulsarlo
    ejecuta la fase 4. Si falta el correo activo o no hay destinatarios enviables, queda
    deshabilitado con la leyenda que corresponde. No hay botón de acción aparte para
    enviar correos.
-   La pausa **sólo se atiende entre pasos** y nunca en medio de la escritura
    del libro: pedida mientras escribe, deja la marca y se atiende después.
    El escritor del libro no consulta esa marca.
-   Un lote a medias **no** pone el botón en amarillo ni lo deja inerte:
    apretarlo inicia una corrida nueva. La continuación de un lote
    interrumpido todavía no está implementada y el botón no la promete.

**Configuración**

-   Con algo editado, junto a Guardar aparece **Cancelar**. Al pulsarlo se
    descarta **todo** lo editado, en todas las tarjetas, y la pantalla vuelve
    a lo guardado releyéndolo del origen de datos, no de una copia paralela.
    No pide confirmación: no destruye nada que ya estuviera guardado.
-   El título de cada tarjeta **obligatoria para el funcionamiento mínimo**
    empieza con un **asterisco rojo**. Cuáles son se deriva de la misma
    declaración que decide si se puede iniciar: no existe una lista paralela
    que pueda contradecirla.
-   Una tarjeta **completa por dentro** lleva un **halo verde tenue y difuso**
    en su borde; una tarjeta vacía, a medias o con un valor inválido no lo
    lleva. El verde dice «esto está listo» y no debe leerse como aviso.

**Logs**

-   Los tres paneles muestran barra de desplazamiento **vertical y
    horizontal, siempre visibles**, para poder volver atrás en la bitácora y
    no sólo mirar el final.

**Lo que la pantalla de Ejecución no muestra**

-   No hay tabla de avance por fase. El avance lo dicen el anillo con su
    porcentaje, el detalle de cada paso y los logs. Una tabla que repite lo
    mismo con otro número es una segunda verdad, y dos verdades en la misma
    pantalla se contradicen.
-   Con un lote cargado y nada corriendo, el anillo, la barra general y el
    detalle se derivan del estado guardado: una fase completada cuenta todos
    sus subprocesos como cerrados y una pendiente ninguno. Una fase cortada a
    la mitad **no se muestra como cero**: dice que el detalle de sus pasos no
    se guardó.


### 2.27 Cancelar una corrida y descartar el lote

Mientras una ejecución está en curso, Ejecución ofrece el botón de **cancelar la
ejecución**. La palabra «abortar» no se usa en la interfaz.

1.  Al pulsarlo se abre un **modal de confirmación** que dice, con estas ideas y
    en lenguaje llano, qué se está por hacer: que **la PLANILLA vuelve a como
    estaba antes de la corrida**, que **los PDFs ya generados se mueven a la
    carpeta de descartados y no se tendrán en cuenta para el envío de correos** y
    que **este lote se descarta**.
2.  Si el analista confirma, la corrida se detiene y el lote queda en el estado
    **`CANCELADO_POR_ANALISTA`**. Es distinto de `CANCELADO`, que cubre la
    ejecución interrumpida que se cancela al abrir la aplicación (Anexo F.10).
3.  Un lote `CANCELADO_POR_ANALISTA` **se descarta**: no se reanuda, no se
    reprocesa, no se le envían correos y no se toca en ninguna corrida posterior.
    El historial lo muestra con ese nombre.
4.  La fase que estaba en curso se cierra como **cancelada**, con su motivo.
5.  La cancelación se atiende **entre pasos**, nunca dentro de la escritura de la
    planilla ni dentro de la escritura de un PDF: se espera a que el paso en
    curso termine. Es la misma regla que la pausa (§2.26).
6.  Si el analista cierra el modal sin confirmar, la corrida **sigue**.
7.  Al confirmar la cancelación, el **botón de cancelar desaparece** y el botón de
    play queda disponible para iniciar una corrida nueva.
8.  **La aplicación no borra archivos.** Los PDFs ya generados siguen en la carpeta
    de salida y la planilla queda como quedó escrita. Lo que se descarta es el lote,
    no el trabajo en disco; los correos de ese lote no se envían porque el lote no
    vuelve a ejecutarse.

#### De dónde sale el archivo que se envía por correo

El envío de la fase 4 no busca archivos en una carpeta: lee, jubilado por
jubilado, la ruta del PDF que la fase 3 dejó guardada (`BatchRecipient.PdfPath`),
junto con su estado de envío. Por eso un lote descartado no puede enviar nada: no
es que se borren sus archivos, es que su fase 4 no corre.

#### Las dos paradas: «Cancelar y deshacer» y «Detener aquí»

Existen dos formas de cortar una corrida, y cada una dice exactamente lo que hace:

1.  **«Cancelar y deshacer»** es la cancelación de las reglas 1 a 12: restaura la
    PLANILLA, mueve los PDFs a descartados y deja el lote `CANCELADO_POR_ANALISTA`
    y descartado.
2.  **«Detener aquí»** corta la tanda donde está y **no borra ni mueve nada**: la
    PLANILLA queda como quedó escrita, los PDFs quedan donde están, los correos ya
    enviados quedan **Enviado** y el resto queda **Pendiente**, y el lote queda
    `TERMINADO_POR_ANALISTA` («Terminado por el analista»), sin ofrecer reanudar: se
    conserva hasta donde se hizo y no se le envían más correos. Es una parada con
    evidencia.
3.  **Cada modal dice la verdad de su parada**: qué se conserva, qué se deshace y
    qué queda sin hacer. El modal de «Cancelar y deshacer» aclara que **los correos
    ya enviados no se pueden desenviar**, porque un correo que salió salió.
4.  **La parada por sesión vencida** (apartado 2.30 r6 y r11) no es ninguna de las
    dos: el envío se detiene solo y el lote queda **reanudable**.
5.  **Las dos paradas están disponibles también al terminar**: con el lote esperando
    envío o ya completado, «Cancelar y deshacer» deja el lote `CANCELADO_POR_ANALISTA`
    («Cancelado por el analista») y «Detener aquí» lo deja `TERMINADO_POR_ANALISTA`
    («Terminado por el analista»); si no se enviaron correos, el lote queda hasta los
    PDFs. Los dos estados se muestran con ese nombre en el Historial y no se reanudan.
6.  **Los botones del modal siempre se ven**: con los textos largos de las paradas, el
    modal ajusta su altura al área de trabajo, el mensaje se desplaza dentro del modal
    si hace falta y los botones de confirmar y negar quedan siempre visibles con colores
    explícitos de alto contraste (aunque el tema de la aplicación sea oscuro); cerrar el
    modal sin confirmar no cambia nada.


### 2.28 Cada paso del proceso se autoriza con el botón

La ejecución **no es una corrida continua que hace todo**. Cada paso pide su propio
permiso: el botón único de la pantalla (el play redondo de §2.26) **dice siempre qué
está autorizando** el analista, con su leyenda de una línea, clara y contundente, y su
nombre accesible. No hay un botón anónimo que a veces hace una cosa y a veces otra, ni
botones de acción aparte para cada paso.

1.  **«Iniciar proceso»** (el play con un lote nuevo) ejecuta la corrida —leer los
    insumos, cruzar y escribir la PLANILLA y generar los PDFs (fases 1 a 3)— de corrido y
    se detiene al terminar. No envía correos.
2.  **«Enviar correos» es el mismo play.** Cuando la fase 3 del lote cargado quedó
    COMPLETADA y el lote espera el envío, el play sigue activo, su leyenda y su nombre
    accesible dicen «Enviar correos» y al pulsarlo ejecuta la **fase 4**. No existe un
    botón aparte de «Enviar correos». Cuando la fase 4 termina con correos `FALLIDO` o
    `INCIERTO`, la aplicación hace primero el **segundo intento** automático de esos
    destinatarios y después genera el informe (Fase 5, reglas 9 y 10); el **reintento
    manual** queda en un **botón propio con un ícono de flecha circular, debajo del
    play**, y no en el play: el play vuelve a su papel de «Iniciar proceso» o «Nueva
    ejecución». Ese botón es el **tercer intento**: al pulsarlo ejecuta una
    tanda nueva sólo con esos destinatarios fallidos o inciertos —con el aviso de que
    puede duplicar un correo— y al terminar **regenera el informe** para que no quede
    viejo (Fase 5, regla 11); los `ENVIADO` no se reenvían y los omitidos (sin correo o
    sin PDF) no entran. Si no quedan correos `FALLIDO` ni `INCIERTO`, ese botón **no
    se muestra**, y tampoco durante una corrida en marcha.
3.  Para que el play envíe se requiere la fase 3 COMPLETADA, **al menos un jubilado con
    su PDF en estado `GENERADO`** y correo, y **un correo activo configurado** (apartado
    2.9.3).
4.  **Si todos los PDFs del lote están `DESCARTADO`, o no hay ninguno enviable, o no hay
    correo activo configurado, el play no está activo** y la pantalla muestra la leyenda
    que corresponde: «Para enviar correos, debe configurar un correo» cuando falta el
    correo. No se muestra un botón que al pulsarlo solo puede negarse: eso es un botón
    que miente.
5.  **La fase 5 no se pulsa: arranca sola al terminar el envío.** Con la fase 4 terminada
    o sin envíos pendientes, la aplicación hace primero el **segundo intento** de los
    destinatarios `FALLIDO` o `INCIERTO` y **después** genera el **informe de
    notificaciones** de ese lote, haya fallos o no, sin esperar ningún clic (Fase 5,
    reglas 9 a 14). El botón de juego ya no ofrece «Generar informe de notificaciones» ni
    hay un «Generar reporte» aparte.
6.  **Ninguna fase arranca si la anterior no está COMPLETADA.** La cadena es estricta: se
    prefiere más tiempo a que un paso avance sobre una base que no terminó.
7.  Cada paso, al terminar, **devuelve el botón al analista** con la leyenda del paso
    siguiente. La única cadena que corre sola es la del cierre del envío: al terminar la
    fase 4 se hace el segundo intento automático y se genera el informe de notificaciones
    (regla 5 y Fase 5, reglas 9 a 11).
8.  **El botón de cancelar la ejecución existe sólo mientras hay un paso en curso.**
    Terminado el último paso del lote —o cancelado—, el botón de cancelar **desaparece** y
    no queda ningún botón de proceso activo: el lote terminó.
9.  **Cancelar antes de terminar no deja rastro usable.** La aplicación no borra: mueve y
    restaura.
    - **Los PDFs ya generados se mueven** a la **carpeta de los PDF descartados**
      (`<raíz de salida>\PDFs\Descartados\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\`),
      con la misma estructura de año, mes en letras, día y carpeta del lote de la
      ejecución —con la fecha en que empezó la ejecución— (apartado 2.12.2): los PDFs de
      ese lote van juntos ahí, con el nombre del jubilado. Sólo se mueven los
      PDFs generados por esa corrida: los de otras corridas no se tocan. Dejan de estar en
      la subcarpeta `PDFs` de la raíz de salida, para que esa carpeta signifique «PDFs de
      una corrida que terminó».
    - Cada jubilado queda con su PDF marcado **`DESCARTADO`** en la base, apuntando a la
      ruta nueva.
    - **Antes de restaurar**, se guarda en esa misma carpeta una copia de la PLANILLA tal
      como quedó escrita, con fecha y hora, como evidencia de lo que la corrida hizo.
    - **La PLANILLA vuelve a su ruta y con su nombre original**, con el contenido del
      respaldo verificado que esa corrida hizo. El respaldo se copia encima del archivo
      original; **no se renombra ni se mueve**, y el respaldo queda donde estaba por si
      hace falta otra vez.
    - **Si la corrida no llegó a escribir**, no hay nada que restaurar: se informa y el
      archivo queda como está. El respaldo se crea antes de escribir, así que la
      ausencia de respaldo significa que el original nunca se tocó.
    - El **consolidado (BASE) no se toca nunca**: la aplicación sólo abre para escribir la
      PLANILLA.
    - El lote queda en `CANCELADO_POR_ANALISTA` y no se reanuda.
10. **Para poder restaurar, la corrida guarda la ruta del respaldo que usó.** Sin ese dato
    la restauración es una adivinanza entre varios respaldos del mismo archivo.
11. **Cancelar durante el envío** se dice sin adornos: los correos ya confirmados quedan
    enviados y no se deshacen; los que faltaban no salen.
12. **La carpeta de los PDF descartados es la subcarpeta `Descartados` dentro de `PDFs`**, con la estructura
    `<raíz de salida>\PDFs\Descartados\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\`
    (apartado 2.12.2). La aplicación la crea dentro de la carpeta `PDFs` de la raíz de
    salida; si no hay
    carpeta de salida configurada, la raíz es `%LOCALAPPDATA%\FonPrebel\Salida\` y
    los descartados quedan en `%LOCALAPPDATA%\FonPrebel\Salida\PDFs\Descartados\…`. Nunca
    se dejan los descartados mezclados con los válidos.
15. **Año, mes y día de las carpetas.** El año, el mes y el día de las carpetas de salida,
    de respaldo, de informe, de bitácora y de descartados (dentro de `PDFs` y de `Logs`) son los de la **fecha en que empezó la
    ejecución**, de modo que todos los archivos de un lote van siempre juntos aunque la
    corrida cruce la medianoche; el mes se escribe con su nombre en español y en
    mayúsculas y el día sin ceros (apartado 2.12.2). El código del lote es su número
    consecutivo único con el prefijo `LOT-` (por ejemplo `LOT-048`), sin año ni mes. El asunto y el cuerpo del
    correo, y el período del PDF, siguen saliendo de la pestaña de la PLANILLA que se
    procesa.
13. **Las fases 4 y 5 todavía no están construidas** (B5, B6, B7). Mientras no lo estén,
15. **El objetivo de esta entrega es que un lote nunca deje la pantalla trabada y que la lectura, el copiado, el llenado, el cálculo de totales y la generación de PDFs queden sin errores.** Las fases 4 y 5 quedan fuera de alcance hasta que se construyan.
14. **Mientras las fases 4 y 5 no estén construidas, el lote se cierra `COMPLETADO` al
    terminar la fase 3.** No queda abierto esperando un permiso que todavía no existe: un
    lote que terminó lo que sabe hacer no puede aparecer como interrumpido al abrir la
    aplicación. Cuando el envío se construya, el lote queda abierto esperando ese permiso.
    el botón de esos pasos **lo dice con un texto claro** en vez de fingir que hace algo.

### 2.29 Las bitácoras dicen la verdad y la pantalla no muestra trazas

1.  **Ninguna pantalla distinta de Logs muestra registros del proceso.** La sección
    de registros que aparece **debajo de los anillos de avance** en Ejecución **se
    retira**: lo que había ahí se lee en Logs.
2.  La **bitácora de ejecución** registra el recorrido **paso por paso**, con hora:
    que se leyó la BASE, que se cruzó y cuántos grupos, que se escribió la PLANILLA
    y cuántas celdas, que se generaron los PDFs y cuántos, y qué fase cerró y con qué
    resultado.
3.  La misma bitácora registra **lo que hizo el analista**: inició el proceso,
    reanudó, canceló o descartó el lote, con la hora y el código del lote.
4.  Cuando algo **no se pudo hacer**, la bitácora dice **por qué y sobre qué**: el
    archivo que estaba abierto, la fila que no se pudo procesar, la hoja que no
    apareció. Un archivo tomado por otro programa no puede quedar en un aviso de
    pantalla y desaparecer.
5.  La **bitácora de errores** registra las **excepciones de verdad**, con su tipo, su
    mensaje y dónde ocurrieron, sin secretos: nunca la contraseña ni la cédula como
    dato de apertura.
6.  Si una fila o un grupo **no se procesa**, el motivo queda en la bitácora que
    corresponde. Nada se descarta en silencio.

#### La carpeta de la bitácora y su ruta a la vista

1.  Los archivos de la **bitácora** (ejecución, errores e inconsistencias) se guardan en la **misma estructura de carpetas** que el resto de salidas, pero **sin la carpeta del lote** —los logs son **por día**, no por lote—: `<raíz de salida>\Logs\<AAAA>\<MES EN LETRAS>\<DÍA>\` (si no hay carpeta de salida configurada, `%LOCALAPPDATA%\FonPrebel\Salida\Logs\…`). La subcarpeta `Logs\` **la crea el sistema** dentro de la **raíz de salida**, al lado de `PDFs`, `Respaldo` y `Reportes`, y queda **oculta** (atributo «oculto» de Windows): ante el Explorador del analista no se ve salvo que active «Ver → Mostrar → elementos ocultos». La carpeta del día **la crea el sistema** y los archivos del día **siempre están allí**; los que se ven en pantalla son **exactamente** los de esa carpeta.
2.  En **Configuración** la **ruta de la bitácora** aparece como un dato **de solo lectura**: el analista puede **copiarla** (por si algo falla y quiere archivarla) pero **no** escribirla ni cambiarla; la app la crea y la mantiene. La ruta mostrada es la de la bitácora dentro de la raíz de salida (`<raíz de salida>\Logs\…`).

3.  La **bitácora tiene respaldo**, para que no se pierda nada, y funciona **igual que el respaldo del Excel de insumos**: antes de **vaciar** un log desde la pantalla de Logs, la app **copia** el archivo a `<raíz de salida>\Logs\Descartados\<AAAA>\<MES EN LETRAS>\<DÍA>\` (dentro de la carpeta oculta `Logs\`) con **la hora en el nombre** (por ejemplo `ejecucion 2026-12-22 11-36.log`) y **después** vacía el archivo actual. Cuando se borran **los tres** logs, en esa carpeta se ven **las tres** copias; se acumulan **tantas copias como veces se borre o se ejecute** en ese día. Además, el propio log deja **constancia de a qué hora se pidió el borrado**, para que quede rastro de la operación. Esa carpeta también es un dato **de solo lectura** en Configuración, para que el analista pueda copiarla si quiere archivarla.
#### La tarjeta del detalle va sincronizada con el anillo

1.  **La tarjeta y el anillo muestran el mismo avance en el mismo instante.** Si el
    anillo va por 6 de 10 subprocesos, la tarjeta tiene 6 filas llenas y la séptima
    en curso. La tarjeta no puede quedar vacía mientras el anillo ya avanzó, ni
    llenarse entera recién cuando la fase termina.
2.  **La fila del subproceso en curso se ve en curso y dice cuál es**, para que el
    analista sepa en qué fase y en qué subproceso quedó.
3.  **Un subproceso sigue siendo atómico**: su barra se llena cuando cierra, no a
    medias. No se inventa un porcentaje dentro de un paso que no lo tiene.
4.  **Una fase que corre en milisegundos se ve pasar por sus pasos.** El trabajo no se
    ralentiza de forma artificial: lo que se hace es **ceder el turno de pintado**
    después de cada marca para que las transiciones se vean en vivo (Fase 5, regla 12).

#### Abrir el detalle y ver las divisiones

1.  **La tarjeta del detalle se abre al pasar el puntero sobre la fase completa** —anillo,
    nombre, estado y leyenda—, no sólo sobre el ojo, y también al pulsarla.
2.  La apertura al pasar el puntero **espera medio segundo**, para que cruzar la pantalla no
    abra tarjetas al pasar.
3.  **Las divisiones del anillo se ven con el máximo de subprocesos** que tiene una fase (ocho).
    La separación entre segmentos crece con el tamaño del anillo y no se confunde con el grosor
    del trazo: dos segmentos seguidos tienen que distinguirse a simple vista.
4.  El anillo puede **crecer dentro de su columna** sin que la quinta fase se caiga a una
    segunda fila.

#### Leer y vaciar las bitácoras

1.  **Cada bitácora muestra sólo lo suyo.** Lo de ejecución en ejecución, lo de errores
    en errores y lo de inconsistencias en inconsistencias. Nada se mezcla.
2.  **Cada línea se pinta según su severidad.** La información en el color de texto
    normal; **las advertencias en ámbar**; **los errores en rojo**. En la bitácora de
    inconsistencias **todas las líneas van en ámbar**, porque todo lo que hay ahí es una
    inconsistencia.
3.  **Todos los pasos de la corrida quedan en la bitácora de ejecución**, en orden y con
    su hora. Una corrida se tiene que poder seguir de principio a fin leyendo ese
    archivo, sin saltos ni pasos que falten.
4.  **Cada bitácora tiene su propio botón de borrar**, que vacía esa y sólo esa, para
    poder seguir varias corridas sin que se mezclen.
5.  **Lo borrado no vuelve**: si se vacía una bitácora y la aplicación se cierra y se
    vuelve a abrir, sigue vacía. El vaciado se hace **a través del escritor de la
    aplicación**, nunca borrando el archivo por fuera mientras está abierto.

#### Los botones del modal dicen qué hacen

6.  En el modal que confirma cancelar una corrida interrumpida, los dos botones dicen
    **«Sí, descartar el lote»** y **«No, dejarlo»**. Nunca dos botones que digan
    «cancelar» con significados opuestos: es la forma más fácil de que el analista
    descarte un lote creyendo que lo conserva, o al revés.

#### Nombre, tamaño y vaciado de las bitácoras

1.  **Los tres archivos se llaman en español**: `ejecucion.log`, `errores.log` e
    `inconsistencias.log`. Los días anteriores **conservan el nombre con el que se
    escribieron**: cambiar el nombre no renombra el pasado ni borra nada.
2.  **Cada panel tiene alto suficiente para leer.** La pantalla se desplaza si los tres no
    entran, y el desplazamiento interno del texto sigue como está. Un panel que obliga a
    leer en una ventanita de dos renglones no sirve.
3.  **Toda inconsistencia detectada deja su línea.** Si el cruce encuentra un grupo sin
    tocar, una fila sin completar o un conflicto de importes, y la pantalla lo muestra
    pero la bitácora no lo registra, es un defecto, no una preferencia.
4.  **Vaciar una bitácora pide confirmación** y el modal dice **cuántas líneas se van a
    perder**. Cerrar el modal sin confirmar no toca el archivo.

#### El correo y la sesión en la bitácora

1.  **Ingreso y sesión.** La bitácora de ejecución registra cada intento de ingreso a
    Outlook con su resultado, el pedido de verificación en dos pasos y su finalización
    por el analista, y cada cambio del estado de la sesión (Activa o Caducada) con su
    hora.
2.  **Cada correo.** El envío de cada correo deja su línea: a quién se envió o que
    falló y por qué. La parada por sesión vencida deja su línea con el lote y el
    resultado de los dos intentos. En la bitácora **nunca** se escribe la dirección de
    correo, el asunto ni el cuerpo del mensaje: lo que no se pudo enviar tras el segundo
    intento queda dicho **«no se pudo enviar después del segundo intento»**, con su
    motivo (Fase 5, regla 10).
3.  **Sin secretos.** La contraseña, el código de verificación y el contenido del
    correo no se registran nunca.

### 2.30 El envío de correos por Edge y Outlook web

El banco no habilitó SMTP ni relay para la aplicación. El envío de correos usa
entonces Microsoft Edge con Outlook web: la aplicación abre Edge con un perfil propio
que conserva la sesión y hace el trabajo dentro del navegador. El envío y la validación
periférica de la conexión corren **en segundo plano (headless)**, sin ventana visible ni
robo de foco; solo se abre una ventana visible de Edge para el ingreso o la verificación
en dos pasos que el analista deba completar al enviar. Esta es la trampilla acordada y
reemplaza al servidor SMTP.

#### La sesión y el ingreso

1.  **Edge, sí o sí.** El navegador es Microsoft Edge, con el Edge instalado en la
    máquina; no se descarga ni se usa otro navegador.
2.  **Perfil propio y persistente.** La aplicación usa un perfil de Edge propio
    (carpeta dentro de los datos locales de la aplicación, apartado 2.6) que conserva
    la sesión de Outlook entre corridas y entre reinicios. La sesión no se pierde
    porque la aplicación se cierre.
3.  **La aplicación completa usuario y contraseña.** Al abrir Outlook, la aplicación
    escribe la cuenta y la contraseña guardadas (cifrada con DPAPI, apartado 2.10) en
    la pantalla de ingreso. El analista no tiene que tipearlas de nuevo en cada
    corrida mientras la sesión siga activa.
4.  **Doble factor de autenticación.** Si Outlook pide verificación en dos pasos, la
    pantalla de envío lo avisa: que hay que completarla en la ventana de Edge. El
    analista la completa en Edge o en su celular, como pida Microsoft. El código
    **nunca pasa por la aplicación**: la aplicación no lo muestra, no lo pide y no lo
    lee. Cada pedido y cada finalización quedan en la bitácora (apartado 2.29). **La
    espera no tiene tope de tiempo**: la corrida queda ahí, en el último punto donde
    llegó, hasta que el analista resuelva, reanude o cancele.
5.  **Estado de la sesión en la base.** La base guarda si la sesión está **Activa**
    o **Caducada**, con el momento en que se comprobó, y ese estado se actualiza cada
    vez que se comprueba. Es lo que permite saber después cuándo se cayó la sesión y
    por qué se detuvo la tanda.
6.  **Dos intentos de ingreso.** Si la aplicación intenta ingresar y no queda una
    sesión activa, vuelve a intentarlo una vez más: **dos intentos**. Si el segundo
    tampoco logra la sesión, se registra en la bitácora, la sesión queda Caducada en
    la base y **se detiene el envío del lote**. Un intento cuenta cuando la aplicación
    completó usuario y contraseña y el ingreso no quedó hecho; no cuenta el tiempo
    que el analista tarda en completar una verificación en dos pasos.

#### El envío

7.  **Todo lo hace la aplicación con Playwright.** Cuando el analista autoriza el
    envío de correos, la aplicación hace el resto: por cada jubilado pendiente con
    correo, arma el correo en Outlook web, adjunta el PDF de ese jubilado
    (`BatchRecipient.PdfPath`, apartado 2.27) y lo envía. Un correo por jubilado;
    cada jubilado recibe solo su archivo.
8.  **Un fallo no frena la tanda.** Si un correo falla (por ejemplo Outlook rechaza
    al destinatario), ese jubilado queda **Fallido** con su motivo y la tanda sigue
    con el siguiente.
9.  **El estado se graba cuando pasa.** Cada destinatario queda en la base como
    **Pendiente**, **Enviando**, **Enviado** o **Fallido** en el momento en que
    ocurre, no al final. Si la aplicación se cierra a mitad de la tanda, al reabrir
    el estado dice la verdad: los enviados quedan Enviado y el resto Pendiente.
10. **La lista de progreso.** La pantalla del envío muestra los jubilados del lote
    con su estado y el contador de enviados contra pendientes, actualizándose a
    medida que se envían. La lista y el contador salen del mismo dato que la base: no
    hay dos fuentes que se puedan desfasar.
11. **La sesión vencida a mitad de la tanda.** Si la sesión se cae mientras se envía,
    la aplicación intenta ingresar de nuevo con las credenciales guardadas. Si el
    ingreso funciona, la tanda sigue desde el primer pendiente. Si tras los dos
    intentos no queda sesión activa, se registra en la bitácora, la sesión queda
    Caducada y el envío del lote se detiene: lo enviado queda Enviado, el resto
    Pendiente, y el lote queda **reanudable para la próxima** (§2.30 r6).
12. **Cancelar se atiende entre correo y correo**, nunca a mitad del envío de uno: lo
    ya enviado queda enviado y lo que faltaba no sale (§2.27).
13. **Sin correo configurado no hay envío.** Con la tarjeta Correo y credenciales vacía
    o con el correo eliminado, la fase de envío queda inactiva, con la leyenda «Para
    enviar correos, debe configurar un correo», y no arranca: queda en cero (§2.9.3,
    §3 Fase 4).
14. **El lote queda abierto esperando el envío.** Al terminar la fase 3 el lote no se
    cierra `COMPLETADO`: queda pendiente por envío de correos, que es el permiso
    siguiente (§2.28 r14).

#### Las bitácoras del correo

15. La bitácora de ejecución registra: cada intento de ingreso y su resultado, que se
    pidió la verificación en dos pasos, que el analista la completó, el cambio de
    estado de la sesión, el envío de cada correo —enviado o fallido con su motivo— y la
    parada por sesión vencida. Sin contraseñas ni códigos.
16. **La selección de la cuenta.** Cuando la pantalla de ingreso de Microsoft es la
    selección de cuenta (la que ofrece las cuentas ya conocidas por Windows o Edge y
    la opción «Usar otra cuenta», sin campo de correo), la aplicación pulsa «Usar otra
    cuenta» y continúa el ingreso con la cuenta y la contraseña guardadas, igual que
    en la regla 3; desde ahí valen la verificación en dos pasos, los dos intentos y el
    estado de la sesión de las reglas 4 a 6. Si la página no ofrece «Usar otra
    cuenta», el intento falla con su motivo como hasta ahora.
17. **La copia (CC).** Si la tarjeta Correo y credenciales tiene direcciones en
    **Copia (CC)** (§2.9.3 r7), cada correo de la fase 4 las escribe en el campo Cc de
    Outlook web (copia visible), además del destinatario en Para. Si Outlook no deja
    abrir o llenar el campo Cc, el envío de ese destinatario queda Fallido con el
    motivo «No se pudo agregar la copia (CC) en Outlook.» y no sale sin la copia. Sin
    direcciones de copia, el envío no toca el campo Cc.
18. **Si el redactor no aparece o falta un botón o un campo, la bitácora lo dice.**
    Cuando el envío no encuentra el botón de redactar o un campo del redactor (Para, Cc,
    Asunto, cuerpo, adjuntar o Enviar), `errores.log` registra el motivo, la URL saneada
    y el título de la página y las etiquetas visibles de botones y campos (`aria-label`,
    `placeholder`, texto de controles, acotadas), **sin contenido del correo**: nada de
    destinatarios, asunto, cuerpo, códigos ni contraseñas.
19. **El PDF se adjunta de verdad y el cuerpo va en párrafos.** El PDF se adjunta por
    el control de archivos que admite PDF (no por el de imágenes insertadas en el
    editor) y se espera a que el adjunto aparezca en el compositor antes de pulsar
    Enviar; si no queda adjunto, el envío falla con motivo claro y **no se pulsa
    Enviar**. El cuerpo conserva el texto acordado pero se escribe en párrafos con
    saltos de línea y espacios entre ellos (saludo, destinatario, cuerpo, contraseña,
    nota, agradecimiento, duda y despedida), sin un bloque único ni componentes ajenos.
    El destinatario escrito en Para queda confirmado como chip y el botón Enviar debe
    estar habilitado antes de pulsarlo; si está deshabilitado, el envío falla con motivo
    claro.
20. **Después de pulsar Enviar no se descarta a ciegas.** Si tras pulsar Enviar el
    compositor no se cierra en el plazo, el envío devuelve su fallo con motivo y
    diagnóstico **sin pulsar Descartar** (el correo pudo ser aceptado) y se recupera la
    bandeja para el siguiente destinatario. Los fallos anteriores a Enviar sí descartan
    el compositor, para que el siguiente destinatario no herede «No se encontró el botón
    «Nuevo mensaje» en Outlook web.»
21. **Segundo plano sin robar el foco (S102).** El envío de la fase 4 abre Edge en modo
    headless con el perfil persistente cuando la sesión ya está activa, de modo que el
    analista puede trabajar en otras ventanas mientras envía. Si la sesión exige ingreso
    o verificación en dos pasos, se abre Edge visible solo para esa intervención humana y
    tras autenticar el envío continúa en segundo plano. La validación periódica de la
    conexión del correo (cada 2 minutos) y el botón «Comprobar conexión» corren también en
    headless, sin ventana ni foco; si hay verificación en dos pasos pendiente no se abre
    ventana ni se espera: se informa el estado correspondiente.
22. **Redactor y diálogos reales (S96, S99, S101).** El destinatario se confirma como chip
    visible real, por el campo vacío leyendo su valor real o por el botón Enviar visible y
    habilitado; el texto tecleado dentro del campo no cuenta como chip y no se deja abierto
    el desplegable de sugerencias bloqueando Asunto/Cc/cuerpo. La bandeja usa el host
    actual `https://outlook.cloud.microsoft/mail/`. Si el botón Enviar desaparece un
    instante durante un re-render, el envío lo reintenta durante el plazo antes de
    fallar. Los diálogos de Outlook «Discard message» y «Please wait to send» se confirman
    con OK/Aceptar (texto exacto en el primer control visible, no Cancel) y, si el
    compositor no cierra tras el OK, se aplica la recuperación existente.
23. **La pantalla de Ejecución no muestra el listado de correos (S103).** Ejecución no
    muestra la sección/tarjeta «Envío de correos» ni contadores ni filas de personas con
    su estado o motivo; esa información se consulta en el Historial (apartado 2.31), que
    conserva el detalle por lote y persona. El envío real y el registro en base no cambian.
24. **El reintento también toma los inciertos (S114).** El play «Reintentar envíos
    fallidos» reenvía los destinatarios en estado `FALLIDO` **y también los
    `INCIERTO`**, nunca los `ENVIADO` ni los omitidos. Un `INCIERTO` significa que la
    sesión se perdió y no hubo confirmación: **el correo pudo salir igual**, así que
    reenviarlo puede hacer que el jubilado reciba dos correos. Por eso la **leyenda
    bajo el botón de play** nombra cuántos inciertos entran en la tanda y avisa de ese
    riesgo, sin un paso de confirmación adicional.
25. **El correo del destinatario se valida antes de enviarlo (S115).** La dirección de
    la columna de correo se comprueba al registrarla: si está vacía o su formato no es
    válido, ese destinatario **queda omitido con su motivo** («sin correo registrado» o
    «correo no válido»), **no se intenta enviar** y **no cuenta como fallo**: no entra
    en las tandas ni en el reintento, y aparece en el Historial con su motivo. La
    validación usa el mismo criterio de la tarjeta de correo (apartado 2.9.3).
26. **Después del segundo intento se avisa (S116).** La aplicación cuenta los intentos
    de envío de cada destinatario. Cuando, tras una tanda de reintento, quedan
    destinatarios que **no se pudieron enviar** y que ya tuvieron al menos un
    reintento, aparece
    bajo el botón de play una leyenda del tenor de «Hay correos que después del segundo
    intento siguen sin poder enviarse. ¿Qué deseas hacer: terminar hasta aquí
    conservando los cambios, o cancelar?». Las dos salidas son las que ya existen:
    **«Detener aquí»** (conserva la PLANILLA, los PDFs y los correos ya enviados) y
    **«Cancelar y deshacer»** (restaura la PLANILLA y mueve los PDFs a descartados).
27. **La app registra con qué cuenta inició sesión (S166, versión 0.61).** La app entra a Outlook con su
    **propio perfil** (separado del Edge personal del usuario), pero **la sesión que vale es la del correo
    configurado**. Para garantizarlo **sin depender de leer el DOM**, la app **registra en su configuración
    local** (la clave `Outlook.SessionAccount` de la tabla `AppConfiguration`, en blanco hasta que haya un
    ingreso) **la cuenta con la que inició sesión la última vez en ese perfil**. Al comprobar la sesión:
    si **no hay cuenta registrada**, o la registrada **no es la configurada**, la app **descarta la sesión
    guardada** —las cookies y el almacenamiento del sitio de Outlook; **nunca** el perfil completo ni el Edge
    personal del usuario— y **vuelve a entrar con la cuenta configurada**, pidiendo su contraseña y su
    verificación en dos pasos si hacen falta (en el envío la ventana se abre visible y la espera no tiene
    tope; en la comprobación periódica corre en segundo plano y, si la verificación en dos pasos está
    pendiente, informa sin esperar y la intervención humana queda para el envío). Cuando el ingreso queda
    hecho, la app **registra esa cuenta**. Si la cuenta registrada **es** la configurada, la sesión se usa
    como hasta ahora, sin volver a pedir nada. Con esto, **cambiar el correo activo en Configuración ya no
    deja que la app siga usando la sesión de la cuenta anterior**.
28. **Antes de enviar se comprueba el «De» (S150).** **Antes de enviar**, la app
    **comprueba el «De»** del mensaje ya compuesto: si no es la cuenta configurada, **no
    envía** y avisa de que la sesión no corresponde. Es la segunda barrera, para el caso
    raro de que Outlook tenga otra cuenta abierta en el mismo perfil.
29. **«Comprobar conexión» nombra la cuenta registrada (S166).** El botón «Comprobar conexión» **nombra la
    cuenta con la que corresponde la sesión** —la registrada al iniciar sesión en el perfil propio— y, si no
    hay cuenta registrada o la registrada no es la configurada, la línea lo dice con honestidad; **nunca**
    nombra la cuenta ajena y **jamás** supones la configurada.
30. **El aviso ámbar y el botón de reingreso (S166, versión 0.61).** En la tarjeta del correo de
    **Conexiones**, cuando la cuenta registrada de la sesión no es la configurada, aparece un **aviso en
    ámbar**: «Cambiaste el correo de envío: la sesión de Outlook es de otra cuenta. Al iniciar la próxima
    corrida se abrirá Edge para que inicies sesión con el correo nuevo, o puedes pulsar «Iniciar sesión de
    nuevo con la cuenta configurada» ahora. Mientras no se vuelva a entrar con el correo configurado, la
    aplicación no puede garantizar que el envío salga desde ese correo.» El aviso **no bloquea nada**. Junto
    al botón «Comprobar conexión» está el botón **«Iniciar sesión de nuevo con la cuenta configurada»**,
    que **descarta la sesión guardada** en el perfil propio y **vuelve a entrar con la cuenta configurada**
    (contraseña y verificación en dos pasos si hacen falta, con la ventana visible y sin límite de tiempo);
    al terminar, la tarjeta **vuelve a comprobar la conexión** y el mini-log muestra el resultado. Es la
    **misma vía** del reingreso automático del punto 27: un solo mecanismo, no dos. La ayuda de la tarjeta
    dice la regla de uso: «La cuenta con la que se inicia sesión en el perfil de Edge de la aplicación es la
    que usa para enviar. Si cambias el correo de envío, la próxima corrida abrirá Edge para iniciar sesión
    con el correo nuevo. No se usa una ventana de incógnito: ahí la sesión no se conserva y habría que
    autenticarse con la clave y la verificación en dos pasos en cada corrida.»
31. **Diagnóstico enmascarado de los marcadores de la cuenta (S166, apoyo).** La lectura del DOM de la
    cuenta de la sesión **ya no decide nada** (la regla es la cuenta registrada del punto 27), pero queda
    como **diagnóstico de apoyo**: cuando la cuenta no se pueda leer del DOM, la bitácora registra la
    **forma** de los candidatos visibles —etiqueta, `id`, `data-automationid` y `aria-label`, con cualquier
    correo enmascarado como «usuario@dominio» y los identificadores largos recortados— y, si se pudo leer,
    lo dice sin escribir la dirección. **Nunca** se escribe una dirección de correo completa en la bitácora;
    esas líneas son las que el analista manda para fijar los marcadores reales de la bandeja.
32. **Antes de abrir Edge se cierran las ventanas huérfanas del perfil propio (S168, versión 0.62).**
    Chromium no admite dos instancias sobre la misma carpeta de perfil: si quedó viva una ventana de Edge de
    una corrida anterior —o de un cierre a la fuerza, o de la propia aplicación al terminar anormalmente—,
    el lanzamiento muere al instante y la comprobación responde «no se pudo comprobar la sesión en Edge» en
    milisegundos. Por eso, **antes de cada apertura de Edge** —la comprobación, el reingreso y **el inicio de
    una tanda de envío**— la aplicación cierra las ventanas de Edge que usen **el perfil propio** (la carpeta
    dentro de los datos locales de la aplicación, apartado 2.6). La regla de seguridad es innegociable: sólo
    se cierra un proceso cuya línea de comandos declara **exactamente** el perfil propio —el valor completo
    de su argumento `user-data-dir`, comparado entero y nunca por fragmento, de modo que «Outlook Extra»,
    «Outlook2» o una carpeta hermana jamás cuentan—; **jamás** el Edge personal del analista ni una ventana
    que no use ese perfil, y un proceso sin línea de comandos legible nunca se cierra. Primero cierre suave
    (como el botón de cerrar de la ventana), y después, sólo si el proceso no terminó, forzado. Si al
    enviar queda una ventana huérfana del perfil, la corrida recibe el mismo trato y no se muere en silencio.
33. **El motivo real del fallo se ve en la tarjeta (S168, versión 0.62).** Cuando Edge no se pudo abrir, el
    mini-log de la tarjeta del correo —y la pantalla del envío— muestran un motivo corto y accionable:
    «Hay otra ventana de Edge usando el perfil de la aplicación.», «No se encontró Edge en este equipo.» o
    «El perfil de Edge no se pudo abrir.». El motivo se decide con evidencia (los procesos vivos que usan el
    perfil, o el mensaje del lanzamiento cuando falta el Edge) y **nunca** arrastra rutas del usuario,
    direcciones de correo ni detalle técnico largo. Cuando no hay evidencia suficiente, la tarjeta muestra
    el motivo de siempre («No se pudo comprobar la sesión de Outlook en Edge.») como respaldo; la bitácora
    de errores conserva el detalle técnico completo de la excepción, sin secretos (apartado 2.29 r3).
34. **La comprobación siempre termina y el botón de reingreso vuelve (S168, versión 0.62).** El estado
    «Comprobando…» de la tarjeta se limpia siempre —éxito, fallo o cancelación— y tras un reingreso que
    termina (bien, con fallo o con el perfil ocupado) el botón **«Iniciar sesión de nuevo con la cuenta
    configurada»** vuelve a habilitarse: el analista puede actuar, y el botón no queda muerto para nunca.
    El reingreso espera su turno del perfil de Edge **sin rendirse** (la espera del ingreso y del
    doble factor conserva su regla propia, sin tope, apartado 2.30 r4; la espera del perfil es la de
    la regla 47, versión 0.67).
35. **El reingreso no falla en silencio (S168, versión 0.62 y S174, versión 0.67).** Si el reingreso no
    puede abrir Edge, el resultado del reingreso —con su motivo accionable (regla 33) y, cuando la pantalla
    quedó sin reconocer, qué se vio (regla 49)— aparece en el mini-log de la tarjeta; la bitácora de
    ejecución anota además el resultado del reingreso cuando no quedó activo.
36. **La aplicación inicializa su propio perfil de Edge por sí sola (S169, versión 0.63).** El primer
    arranque de un perfil de Edge que nunca se usó ofrece la importación de ajustes de otro navegador y, sin
    ventana que la muestre (headless), el proceso muere al instante (exitCode 21). Para que eso no vuelva a
    pasar, antes de cada apertura de Edge —la comprobación, el reingreso y el envío— la aplicación prepara
    su perfil propio si todavía no está inicializado: escribe, **sólo dentro de la carpeta del perfil de la
    aplicación** (apartado 2.6), `Default/Preferences` con las banderas de primera ejecución ya vistas
    (`profile.exit_type=Normal`, `profile.exited_cleanly=true`, `browser.has_seen_welcome_page=true`,
    `browser.has_seen_welcome_page_2=true`, `import.ask=false`) y el centinela `Default/First Run`. Las reglas
    son innegociables: un perfil con datos (preferencias, centinela o cookies) **no se toca** —ni sus
    cookies, ni su historial, ni sus preferencias—; la escritura es **atómica** (archivo temporal y
    reemplazo, nunca un `Preferences` corrupto) y **idempotente** (se puede ejecutar en cada arranque sin
    efecto); **jamás** se escribe fuera del perfil propio, **jamás** se toca el Edge personal del analista y
    **jamás** se toca el registro de Windows ni políticas del sistema. Es best-effort: si el sistema no
    permite escribir, el flujo sigue sin la pre-semilla.
37. **Si aun así Edge muestra su pantalla de bienvenida, la aplicación la cierra sola (S169, versión
    0.63).** En la apertura visible el navegador busca en el DOM el botón de no importar («No ahora»,
    «Not now», «Skip», «Omitir», «Más tarde», «Later») y lo pulsa; la regla es la del resto del código de
    Outlook: selectores reales del DOM (id estable, `aria-label`, texto visible) probados en orden, **nunca**
    suposiciones. Si el botón no está, la apertura **continúa igual**: la aplicación nunca queda esperando a
    una persona.
38. **El primer arranque que muere al instante se reabre una vez en visible, con aviso y sin pedir nada
    (S169, versión 0.63).** Cuando el arranque headless de un perfil sin inicializar muere al instante (el
    «Target page, context or browser has been closed» del lanzamiento, el exitCode 21 de la importación), la
    aplicación **avisa** con el texto «Edge se abrió con su pantalla de bienvenida y la aplicación la cerró
    sola; continúa el ingreso con el correo configurado.» y **reintenta una sola vez** con ventana visible;
    la ventana cierra él mismo la pantalla de bienvenida (regla 37) y el flujo sigue igual que siempre:
    navegador vivo → descarte (si corresponde, regla 27) → ingreso con la cuenta configurada. Un segundo
    fallo **no se reintenta en bucle** (máximo un reintento por operación) y su motivo es el del arranque —
    «El perfil de Edge no se pudo abrir.»—, **nunca** el del descarte de la sesión. Si el perfil ya quedó
    inicializado (la marca `Outlook.ProfileInitialized` de la configuración local, que la aplicación escribe
    cuando una comprobación de sesión termina bien, como la cuenta de la sesión de la regla 27), el camino
    headless de siempre no cambia: no hay reintento visible.
39. **El botón de reingreso queda disponible siempre que haya correo configurado (S169, versión 0.63).**
    El botón **«Iniciar sesión de nuevo con la cuenta configurada»** de la tarjeta del correo
    (Conexiones, regla 30) es justamente el que repara la sesión, así que su disponibilidad **no depende**
    del resultado de la comprobación de conexión —ni de que la comprobación haya fallado—: sólo se
    deshabilita mientras dura la operación (el reingreso en curso, regla 34). Ningún mensaje de este
    apartado le pide al analista una acción fuera de la aplicación: los textos informan lo que la
    aplicación ya hizo o va a hacer.
40. **La propiedad del navegador de Outlook (S170, versión 0.64).** El navegador que la aplicación abre
    para una operación de sesión —comprobación, reingreso o inicio de una tanda de envío— lo **usa y lo
    destruye quien lo recibe**: el flujo de la sesión declara el navegador con su propio `await using`
    al recibirlo, y al terminar la operación lo cierra. El método que lo abre **no lo destruye al
    devolverlo**: un `await using` en la apertura (defecto visto en producción el 23/12/2026) cerraba
    Edge al salir del método y quien lo recibía llegaba un navegador ya cerrado —la comprobación fallaba
    con «El navegador de Outlook no está abierto.» sin que Edge se abriera a la vista, porque en
    realidad se abría headless y se cerraba al instante—. Si la apertura **falla**, el navegador se
    destruye antes de propagar el fallo, para no dejar una ventana de Edge huérfana usando el perfil
    propio. **Nada del comportamiento previsto cambia**: la comprobación de la conexión sigue siendo
    headless (regla de la 0.31), el envío sigue abriendo Edge visible cuando Outlook pide la verificación
    en dos pasos, el reingreso sigue abriendo Edge visible y el primer arranque del perfil se sigue
    resolviendo solo (reglas 36-38). La **prueba de regresión** que ata la regla, en la suite: el
    navegador que la apertura entrega llega **vivo** a quien lo usa (la marca de «destruido» sigue en
    falso en el momento de la inspección), el flujo completo comprobación → inspección → sesión llega a
    la sesión activa sin el mensaje «El navegador de Outlook no está abierto.», y si la apertura falla
    el navegador **sí** queda destruido.
41. **Las garantías de la propiedad del navegador (S171, versión 0.65).** La regla 40 se cierra con
    cuatro garantías: (a) el navegador se destruye en **toda salida en la que todavía no tiene dueño**,
    no sólo cuando la apertura falla: el aviso de la fase «Comprobando» se publica dentro del `try` cuyo
    `catch` lo destruye, así que también si un suscriptor de esa fase lanza una excepción antes del
    primer intento de apertura, el navegador queda destruido y no queda una ventana de Edge huérfana;
    (b) cuando la apertura falla, el **motivo real del arranque siempre gana**: si destruir el
    navegador falla, ese fallo de destrucción **nunca reemplaza** a la excepción original —el «El
    perfil de Edge no se pudo abrir.» que la vía de reintento arma para contar por qué no arrancó
    sigue llegando a la tarjeta y a la bitácora—, y una fábrica que no entrega navegador no rompe la
    salida; (c) la **vía de recuperación del primer arranque** (regla 38) entrega el navegador
    **vivo** a quien lo recibe, igual que la apertura directa: la marca de «destruido» sigue en falso
    en el momento de la inspección; y (d) las **pruebas** que atan el contrato completo quedan en la
    suite: el navegador entregado llega vivo a quien lo usa y, al terminar la operación, **quedó
    destruido por quien lo recibió** —la prueba de éxito comprueba los dos estados, no sólo la vida
    al recibirlo—.
42. **La ventana viva de la propia aplicación no se mata a sí misma (S172, versión 0.66).** La apertura
    de Edge sobre el navegador propio —el reingreso, el descarte de la sesión ajena o sin registrar y el
    reintento del primer arranque vuelven a abrir Edge sobre el mismo objeto— cierra **primero** el
    contexto anterior con su **cierre normal** (el mismo de la destrucción) y **tolera** su fallo: si la
    ventana ya se fue, la apertura continúa. Sin esto, cada re-apertura **sobrescribía** el contexto
    anterior sin cerrarlo —cada re-apertura dejaba el Edge anterior vivo: los 9-10 procesos huérfanos que
    la bitácora del analista mostró el 23/12/2026 a las 22:45— y el limpiador de huérfanas, llamado antes
    de lanzar, cerraba **también la ventana viva de la propia aplicación** (la del reingreso): por eso
    «no abre el edge». Con la regla nueva, la app jamás cierra su propia ventana y **no quedan procesos
    huérfanos**: ni al terminar una comprobación (la destrucción ya lo garantizaba, reglas 40-41) ni
    entre re-aperturas (el contexto anterior se cierra antes de abrir el nuevo). El limpiador conserva
    su regla de seguridad intacta: sólo toca procesos cuya línea de comandos declara **exactamente** el
    perfil propio (regla 32); **jamás** el Edge personal del analista.
43. **El limpiador de huérfanas no cierra nada con la instancia viva declarada (S172, versión 0.66).**
    Cuando la propia aplicación tiene su navegador de Outlook vivo —la ventana del reingreso o la espera
    del doble factor—, sus procesos **no se pueden identificar con certeza por fuera de Playwright** (no
    hay un PID consultable del contexto vivo), así que cerrar ahí podría matar la ventana propia: el
    limpiador **no cierra nada** y lo registra en la bitácora con su aviso. Sin instancia viva, el
    cierre de huérfanas funciona como siempre (regla 32): los procesos de una corrida anterior que usen
    el perfil propio se cierran primero suave y después forzado. La comprobación sigue siendo **headless**
    a propósito (S102): lo que debe dejar ventana visible es el **reingreso** y el **envío con doble
    factor** (regla 30 y §2.30 r4); con las reglas 42 y 43, el reingreso deja la ventana visible viva
    para que el analista complete el ingreso.
44. **El motivo que se informa cuando el navegador no queda vivo es el real (S172, versión 0.66).**
    Después de un descarte y re-apertura, si la pantalla que aparece no es reconocible o el navegador
    no queda vivo, la tarjeta informa el motivo real del fallo —el del arranque de Edge («Hay otra
    ventana de Edge usando el perfil de la aplicación.», «No se encontró Edge en este equipo.», «El
    perfil de Edge no se pudo abrir.», regla 33)— y **nunca** el del descarte («No se pudo descartar la
    sesión anterior de Outlook en el perfil propio; el envío de correos se detiene.») cuando lo que
    pasó fue que el navegador se cerró: con las reglas 42 y 43 el navegador ya no se cierra solo, así
    que ese motivo queda reservado al caso real de un descarte que no dejó pantalla de ingreso. Si la
    pantalla que aparece es la de bienvenida de Edge, se aplica el cierre automático ya existente
    (regla 37). Los avisos de la tarjeta, el registro de la cuenta de la sesión y el aviso ámbar no
    cambian.
45. **La verificación —automática y manual— nunca inicia sesión ni abre Edge (S174, versión 0.67).** El
    analista fijó la regla: **la verificación no abre el navegador ni inicia sesión**. La comprobación del
    correo —la automática de cada intervalo y la manual del botón «Comprobar conexión»— **sólo consulta el
    estado de la sesión que la base local guarda** (apartado 2.30 r5) y lo informa: **activa** ⇒ «la sesión
    de Outlook está activa para la cuenta … (comprobada …)», **sin abrir Edge**; **caducada o desconocida**
    ⇒ «hay que ingresar de nuevo al enviar correos», sin abrir Edge, sin 2FA y sin esperar. La verificación
    tampoco toma el perfil de Edge de la aplicación, así que **nunca estorba al reingreso ni al envío**. El
    **envío** y el **reingreso explícito** (el botón) **sí** inician sesión por Edge, igual que siempre.
    Antes (versión 0.66, S172) la comprobación automática con la sesión confirmada y vigente leía el estado
    guardado, pero con la sesión caducada o desconocida —y siempre la manual— abría Edge headless y, con la
    cuenta sin registrar, el motor descartaba la sesión y volvía a entrar: la verificación tomaba el perfil
    de Edge y el reingreso del analista se quedaba esperando sin poder empezar (evidencia del analista del
    24/12/2026: «sigue sin abrir el navegador, se queda pegado el botón y no hace nada»). El parámetro
    automático/manual que viaja del monitor al mecanismo (S172) se conserva; ya no cambia nada en la
    comprobación.
46. **El interruptor «Verificar la conexión automáticamente» (S172, versión 0.66).** En Configuración,
    tarjeta de intervalos, está el interruptor **«Verificar la conexión automáticamente»**, **encendido
    por omisión** (valor confirmado por el analista, clave `Connections.AutoCheckEnabled`). Encendido,
    la conexión se comprueba automáticamente cada intervalo (§2.14) —leyendo el estado guardado, regla
    45—. Apagado, la comprobación automática **no ocurre** y quedan la comprobación **manual** del botón
    «Comprobar conexión» y la del **envío**. El interruptor entra por el mismo camino de siempre de
    Configuración: carga, guardado con el botón Guardar (§2.9.2 r10-r11) y cancelación (r13).
47. **El reingreso espera el perfil en vez de rendirse (S174, versión 0.67).** Si el perfil de Edge de la
    aplicación está ocupado —por una comprobación o por un envío en curso—, el reingreso **espera a que se
    libere** y **entra** cuando llega su turno: ya no se rinde a los 15 segundos con «El reingreso no
    empezó…» (el botón del analista se quedaba sin hacer nada). Mientras espera, el reingreso deja en la
    bitácora, cada intervalo, su aviso «… se sigue esperando a que termine la comprobación o el envío de
    correos…», así que **no queda pegado en silencio**. La espera sondea el puesto libre y no encola
    esperas abandonadas sobre el semáforo del perfil; la cancelación del llamador se respeta siempre.
48. **Tras el descarte, la pantalla de bienvenida de Edge se reconoce y se cierra sola (S174, versión
    0.67).** Si después del descarte y la re-apertura la pantalla no se reconoce (marcador desconocido) y
    lo que se ve es la **pantalla de bienvenida de Edge** —por su DOM real: la dirección (edge://welcome,
    edge://first-run), el título y los botones propios de la bienvenida—, la aplicación la **cierra sola**
    con el mecanismo de la regla 37 (el botón de no importar) y **vuelve a navegar a Outlook web**, para
    que el ingreso aparezca de verdad. Si no es la bienvenida, no se toca nada. Best-effort: si la
    bienvenida no se deja cerrar, el flujo sigue y el diagnóstico (regla 49) dice qué se vio.
49. **Cuando la pantalla no se reconoce, el diagnóstico dice qué se vio (S174, versión 0.67).** La
    bitácora anota y el mini-log de la tarjeta muestra —corto y seguro: sin correos (enmascarados como
    «usuario@dominio»), sin rutas del usuario y sin la contraseña— **qué se vio**: por ejemplo «Se vio:
    título «Panel desconocido de usuario@dominio», sitio paginarara.ejemplo, se vio «el botón
    Comenzar».» o, sin controles reconocibles, «… ninguno de los marcadores esperados». Con ese renglón el
    analista puede decir qué hay delante sin idas y venidas.
50. **Tras el descarte, la aplicación espera a que la página termine de redirigir antes de decidir la
    pantalla (S175, versión 0.68).** Después de descartar la sesión y reabrir Edge, la página puede seguir
    en la dirección de Outlook mientras el servidor responde con la redirección hacia la pantalla de
    ingreso: una lectura a destiempo daba la sesión por activa (el atajo del host de la regla 3) cuando en
    realidad la sesión ya estaba descartada, y el reingreso terminaba con «No se pudo descartar la sesión
    anterior…» sin decir qué había en la ventana (evidencia del analista del 24/12/2026, 03:52: «Sesión de
    Outlook: el descarte no dejó una pantalla de ingreso; el envío de correos se detiene.» dos segundos
    después del descarte). Por eso:

    -   **El atajo del host de Outlook sólo cuenta con la página cargada y la URL estable**: la sesión se
        da por activa por estar en un host de Outlook web (S78, la regla que reconoce la bandeja por el
        dominio) únicamente cuando la página terminó de
        cargar (`document.readyState == "complete"`) y la dirección siguió siendo de un host de Outlook
        durante toda una ventana de asentamiento (unos 1,5 segundos). Si durante el asentamiento la
        dirección deja de ser de un host de Outlook —la redirección aterrizó— o la página no terminó de
        cargar, el atajo no cuenta y la pantalla se sigue mirando con sus marcadores.
    -   **Después de un descarte la ventana de asentamiento es más larga** (unos 5 segundos), porque la
        redirección al ingreso puede tardar; mientras se asienta, si la pantalla de ingreso aparece, es el
        ingreso lo que decide y el flujo sigue igual.
    -   **Si aun así después del descarte la ventana sigue con una sesión activa**, la aplicación falla con
        el motivo de siempre y **el diagnóstico dice qué se vio**, en el mismo formato corto y seguro de la
        regla 49: la bitácora lo anota y el mini-log lo muestra —por ejemplo «No se pudo descartar la
        sesión anterior de Outlook en el perfil propio; el envío de correos se detiene. Se vio: título
        «Bandeja de entrada», sitio outlook.cloud.microsoft, ninguno de los marcadores esperados.»—, sin
        correos, sin rutas del usuario y sin la contraseña.
    -   Nada más cambia: la verificación que no inicia sesión (regla 45), el reingreso que espera el
        perfil (regla 47), la bienvenida de Edge (regla 48) y el resto del flujo de sesión quedan como
        están.
51. **Descartar la sesión borra el perfil propio de la aplicación (S176, versión 0.69).** Evidencia del
    analista del 24/12/2026 (11:34-11:36): después de descartar la sesión (cookies y almacenamiento del
    sitio), Edge reabría directo en el buzón de la otra cuenta —el título decía «Email - … - Outlook» en
    `outlook.cloud.microsoft/mail/`, con sesión activa— y el reingreso terminaba con «No se pudo descartar
    la sesión anterior de Outlook en el perfil propio; el envío de correos se detiene. Se vio: título
    «Email - …», sitio outlook.cloud.microsoft, ninguno de los marcadores esperados.». La causa, confirmada
    por esa evidencia: **el perfil de Edge está firmado con una cuenta Microsoft** y esa sesión del
    navegador vuelve a autenticar Outlook por SSO después de limpiar sólo cookies. Por eso:

    -   **Descartar la sesión borra la carpeta del perfil propio de la aplicación** (la de siempre,
        `%LOCALAPPDATA%\FonPrebel\Edge\Outlook`, apartado 2.6): con Edge ya cerrado, la carpeta se borra
        **completa** —cookies, `Local State`, `Login Data`, preferencias, todo— y se vuelve a crear
        **con la pre-semilla** de la regla 36, para que el siguiente arranque no muestre la pantalla de
        bienvenida. La limpieza de cookies y almacenamiento del sitio queda como acompañe, pero **la vía
        es el borrado del perfil**.
    -   **La regla de seguridad es innegociable**: sólo se borra la carpeta cuyo camino llega **exacto**
        —la que la aplicación ya usa para su perfil propio—; **jamás** el Edge personal del analista,
        **nunca** una carpeta parecida («Outlook2», «Outlook_Bak», un hermano de la carpeta) y jamás una
        raíz de disco. Nada fuera de esa carpeta se borra; la suite lo comprueba con la ruta exacta y con
        rutas semejantes.
    -   **El borrado es tolerante a archivos bloqueados**: si Edge tarda en soltar sus archivos, la
        aplicación reintenta unos instantes; si aun así no se puede borrar, **no se finge el descarte**:
        el flujo se detiene y la tarjeta y la bitácora informan el motivo real —sin rutas del usuario—,
        con el detalle técnico en `errores.log` (apartado 2.29 r3). El disco no queda con el perfil viejo
        a medias presentado como descartado.
    -   **Nada más cambia**: el diagnóstico «Se vio: …» de la regla 49 y su paso por el descarte sin
        pantalla de ingreso (regla 50) quedan tal cual, igual que la verificación que no inicia sesión
        (regla 45), el reingreso que espera el perfil (regla 47), la bienvenida de Edge (regla 48), el
        cierre de huérfanas (regla 32) y la propiedad del navegador (reglas 40 y 41).

52. **Tras el descarte, si la sesión de Windows (SSO) vuelve a abrir el buzón, la aplicación cierra la sesión
    de Microsoft una sola vez y vuelve a ingresar (S177, versión 0.70).** Evidencia del analista del
    24/12/2026 (12:12, su equipo `C:\Users\PedrazaJh\`): con el perfil recién borrado (regla 51), Edge volvió
    a abrir el buzón de otra cuenta —«12:12:22 AVISO | Pantalla de Outlook tras el descarte: título «Email -
    Jhonatan Pedraza - Outlook», dirección outlook.cloud.microsoft/mail/ (estado sesión activa); se vio
    título «Email - Jhonatan Pedraza - Outlook», sitio outlook.cloud.microsoft, ninguno de los marcadores
    esperados.» y «12:12:22 AVISO | Sesión de Outlook: el descarte no dejó una pantalla de ingreso; el envío
    de correos se detiene.»—. La identidad no viene del perfil de Edge: viene de **Windows** (el equipo está
    con la cuenta de otra persona y esa cuenta de Windows firma a Microsoft a callada, SSO/WAM), así que
    **cualquier perfil nuevo vuelve a quedar firmado igual**. La salida es cerrar la sesión de Microsoft —no
    la del perfil de Edge—: así se rompe la firma silenciosa y aparece la «Selección de la cuenta», donde el
    código ya sabe pulsar «Usar otra cuenta» (regla 16). Por eso:

    -   **Tras el descarte, si la pantalla vuelve a ser sesión activa, la aplicación cierra la sesión de
        Microsoft desde el navegador y vuelve a navegar a Outlook**: usa el extremo de cierre de sesión de
        Microsoft 365 (`https://login.microsoftonline.com/common/oauth2/v2.0/logout`, sin
        `post_logout_redirect_uri`, para no depender de un registro de aplicación), espera a que el cierre
        termine, navega a `outlook.cloud.microsoft/mail/` y espera el asentamiento de la regla 50 antes de
        mirar la pantalla. **Un solo intento de cierre por operación**: jamás un bucle.
    -   **Después del cierre, la pantalla decide**: si sale la **«Selección de la cuenta»**, se pulsa
        **«Usar otra cuenta»** (regla 16) y sigue el ingreso normal con la cuenta configurada y su
        contraseña → doble factor; si sale el **ingreso** (los campos), sigue el ingreso normal; si **otra
        vez** aparece sesión activa —la sesión de Windows no se rompió—, la aplicación **se detiene** con el
        diagnóstico honesto: «La sesión de Outlook la abre la cuenta de Windows de este equipo (SSO); hay
        que cerrar esa sesión en Outlook o usar una cuenta de Windows que no la tenga. El envío de correos
        se detiene.», con el diagnóstico «Se vio: …» de la regla 49.
    -   **El resultado del cierre se registra** en la bitácora y en el mini-log, con una línea corta de qué
        pasó («Se cerró la sesión de Microsoft y se volvió a abrir Outlook para ingresar con el correo
        configurado.»; «La sesión de Microsoft no se pudo cerrar en el navegador; el envío de correos se
        detiene.»), más el «Se vio: …». Si el cierre no se pudo hacer —por ejemplo un fallo de red— **no se
        esconde**: el motivo lo dice y conserva el diagnóstico de lo que se vio.
    -   **Nada más cambia**: esto vive en el camino del descarte —el reingreso y el envío cuando toque
        descartar—, no en la verificación, que nunca abre el navegador (regla 45); quedan intactos la espera
        de la redirección y el asentamiento (regla 50), el borrado del perfil (regla 51), la bienvenida de
        Edge (regla 48), el cierre de huérfanas (regla 32), la propiedad del navegador (reglas 40 y 41) y el
        interruptor de verificación automática (regla 46).

53. **El cierre de sesión de Microsoft pulsa el botón de la página de confirmación, tolera las navegaciones
    abortadas y deja la causa real en la bitácora (S178, versión 0.71).** Evidencia del analista del
    24/12/2026 (12:50, su equipo): tras el descarte la pantalla quedó de nuevo en el buzón —«12:50:46 …
    título «Outlook», dirección outlook.cloud.microsoft/mail/ (estado sesión activa); se vio título
    «Outlook», sitio outlook.cloud.microsoft, ninguno de los marcadores esperados.»— y el reingreso
    terminó en un segundo con «12:50:47 … Reingreso de la sesión de Outlook: La sesión de Microsoft no se
    pudo cerrar en el navegador; el envío de correos se detiene.»: el cierre devolvía nulo sin dejar rastro
    de la causa. Diagnóstico del padre (verificado contra el servidor real): la página de
    `https://login.microsoftonline.com/common/oauth2/v2.0/logout` es una **confirmación con botón** —HTML
    con título «Sign out», `$Config` con `"fShowButtons":true` y `"urlPost":"…/logoutsession"`— que se
    resuelve pulsando su botón (texto visible «Sign out»/«Cerrar sesión») o con el envío automático a
    `logoutsession`; el código no pulsaba nada, y la navegación de vuelta a Outlook chocaba con la
    redirección de la propia página de cierre (`net::ERR_ABORTED`), excepción que el captura silencioso
    del cierre se tragaba sin registrarla. Por eso:

    -   **La página de confirmación se completa**: después de cargar el extremo de cierre, si hay un botón
        visible de cierre —«Cerrar sesión» o «Sign out» (botón o campo de envío con ese texto), «Cerrar
        sesión en todas las cuentas» o «Sign out of all accounts», o el botón primario enviable de esa
        página— se pulsa y se espera a que la página termine (la redirección o el POST a
        `logoutsession`); si no hay botón, se sigue igual, porque el envío es automático. El botón primario
        del flujo de Microsoft sólo se pulsa en esa página, nunca en otra pantalla.
    -   **Las navegaciones abortadas se toleran**: si la navegación al cierre o la de vuelta a Outlook se
        aborta por la redirección de la propia página (`net::ERR_ABORTED`, «navigation interrupted»,
        «frame was detached»), se espera un instante y se reintenta **una sola vez**; el reintento en bucle
        no existe. Un fallo que no sea abortado no se toca: sube tal cual.
    -   **La causa real queda en la bitácora de errores**: si aun así el cierre no se pudo hacer, la
        bitácora de errores lleva la excepción real —tipo y mensaje saneados: correos enmascarados, sin
        rutas del usuario y sin secretos—; hoy se perdía en silencio, y eso impidió diagnosticar el fallo.
        El motivo que llega a la tarjeta conserva el «Se vio: …» de la regla 49.
    -   **El resultado de verdad**: tras el cierre y la vuelta a Outlook —con el asentamiento de la regla
        50—, la pantalla decide: ingreso o «Selección de la cuenta» ⇒ sigue el ingreso; sesión activa ⇒
        se detiene con el motivo honesto de la regla 52. Nada más cambia: quedan intactas la verificación
        que no inicia sesión (regla 45), el reingreso que espera (regla 47), el asentamiento (regla 50), el
        borrado del perfil (regla 51), la bienvenida de Edge (regla 48), el cierre de huérfanas (regla 32)
        y la propiedad del navegador (reglas 40 y 41).

54. **Con la sesión activa y sin cuenta registrada, la aplicación lee la cuenta de la página de Outlook y
    acepta la sesión si es la configurada (S179, versión 0.72).** Defecto de diseño confirmado en el código:
    con la sesión activa y sin cuenta registrada —el estado de la primera corrida en cualquier equipo con
    SSO de Windows—, la aplicación descartaba siempre la sesión y volvía a entrar, aunque la cuenta
    configurada fuera la del propio Windows del analista («Email - Jhonatan Pedraza - Outlook», bitácora
    del analista del 24/12/2026, 13:24), así que fallaba la primera corrida de cualquier equipo con SSO.
    Por eso:

    -   **La lectura de la página es mejor esfuerzo y no decide sola**: la aplicación pide al navegador los
        correos con forma de cuenta que la página de Outlook muestra —los **marcadores del control de
        cuenta** (control «Me», data-automationid, aria-label, title, data-user y atributos semejantes, con
        su diagnóstico enmascarado de siempre) y un **barrido del contenido de la página** (título del
        documento, HTML completo y textos visibles, buscando correos con forma válida)—. La lectura devuelve
        el conjunto de correos hallados, sin duplicar, y queda vacía cuando no se leyó nada: nunca inventa
        una cuenta.
    -   **La decisión la toma el motor con la cuenta configurada**: si el conjunto contiene la cuenta
        configurada, **la sesión se acepta** —se registra la cuenta (clave `Outlook.SessionAccount`), se
        marca Activa y se devuelve el resultado activo de siempre, con la línea «Sesión de Outlook: ya
        estaba activa con la cuenta configurada; se registra la cuenta de la sesión.» en la bitácora— **sin
        descartar el perfil y sin pedir credenciales**. Si la página muestra **una sola cuenta distinta**, la
        sesión es ajena: sigue el camino de siempre (descarte y reingreso, reglas 45-53). Si **no se pudo
        leer nada** —o hay varias cuentas y ninguna es la configurada—, camino prudente de siempre.
    -   **La bitácora enmascara**: ninguna línea escribe una dirección completa; cualquier correo queda como
        «usuario@dominio» (apartado 2.29 r3), y el diagnóstico de los marcadores de la cuenta sigue como
        estaba.
    -   **Nada más cambia**: la verificación que no inicia sesión (regla 45), el reingreso que espera el
        perfil (regla 47), la bienvenida de Edge (regla 48), el asentamiento (regla 50), el borrado del
        perfil (regla 51), el cierre único de Microsoft (regla 52) y su página de confirmación (regla 53)
        quedan tal cual.

55. **El reingreso abre la ventana visible desde la primera apertura (S179, versión 0.72).** El analista lo
    reportó («sigo sin ver el navegador hacerlo, no abre, o si lo hace lo está haciendo oculto») y el código
    lo confirmaba: la apertura y la reapertura tras el descarte eran siempre en segundo plano. Ahora el
    **reingreso** (el botón «Iniciar sesión de nuevo con la cuenta configurada») abre Edge con **ventana
    visible desde la primera apertura** y la **reapertura después del descarte también es visible**: el
    analista ve el proceso y puede completar la verificación en dos pasos en la misma ventana, que queda
    abierta. **Los demás modos no cambian**: la verificación no abre navegador (regla 45) y el envío sigue
    abriendo en segundo plano, visible sólo cuando el ingreso o el doble factor lo necesitan (S102).

56. **La vía del cierre de sesión es el menú de la cuenta de Outlook; la URL de cierre queda como respaldo
    (S179, versión 0.72).** El analista capturó el DOM real del menú de la cuenta de Outlook web —el control
    «mectrl» de Microsoft: el disparador `#mectrl_main_toggle` con el avatar `#mectrl_headerPicture` dentro,
    el botón de cierre `#mectrl_body_signOut` (`aria-label="Sign out of this account"`, texto «Sign out») y
    la opción «Sign in with a different account»—. Por eso el cierre, en el camino del descarte (regla 52),
    es ahora:

    -   **Abrir el menú de la cuenta**: se pulsa `#mectrl_main_toggle`; si no está, el avatar
        `#mectrl_headerPicture` o su botón contenedor; si no, el botón con aria-label de la cuenta. Se
        espera a que aparezca el botón de cierre dentro del menú.
    -   **Entrar con otra cuenta primero**: si la opción «Sign in with a different account» («Iniciar sesión
        con otra cuenta») está a la vista, se pulsa —es la vía directa al ingreso para otra cuenta—; si no,
        se pulsa el botón de cierre `#mectrl_body_signOut` («Sign out»/«Cerrar sesión»). Después se espera
        a que la página termine y se vuelve a navegar a Outlook, con el asentamiento de la regla 50, antes
        de mirar la pantalla: ingreso o «Selección de la cuenta» ⇒ sigue el ingreso normal con la cuenta
        configurada; sesión activa ⇒ se detiene con el motivo honesto de la regla 52.
    -   **Respaldo**: si el menú no aparece —ningún disparador lo abre—, se usa la vía de siempre: la URL de
        cierre de Microsoft con su página de confirmación y su botón (reglas 52 y 53), tal como está.
    -   **La bitácora queda limpia**: el cierre por el menú no escribe correos ni rutas del usuario, igual
        que el resto del flujo (apartado 2.29 r3).

57. **El ingreso a Outlook es manual, en una ventana visible y con confirmación previa (S180, versión 0.73).**
    La regla es una sola para todos los caminos de sesión (el envío y el reingreso; la verificación no abre
    navegador, regla 45):

    -   **La sesión ya es la cuenta configurada** —registrada, o leída de la página, del menú de la cuenta o
        de las cookies (regla 54)— ⇒ se acepta **sin abrir ventana** y todo sigue en segundo plano.
    -   **Cualquier otro estado** —otra cuenta, pantalla de ingreso, doble factor, sin sesión, caducada o
        pantalla sin reconocer— ⇒ **antes de abrir nada** se muestra un modal de confirmación con título
        «Iniciar sesión en Outlook», el texto «La cuenta configurada aún no tiene la sesión iniciada en este
        equipo. Al continuar se abrirá una ventana de Edge: inicia sesión allí con el correo configurado y
        confirma la verificación en dos pasos si te la pide. La aplicación continua sola cuando entres.» y
        los botones «Continuar» / «Cancelar». Con «Cancelar» no se abre nada y el mini-log lo dice («Se
        canceló el inicio de sesión; no se abrió la ventana del navegador.»).
    -   **Al continuar se abre Edge visible en Outlook y se espera sin tope de tiempo** (la persona inicia
        sesión con calma; con doble factor, en esa misma ventana). El reingreso («Iniciar sesión de nuevo
        con la cuenta configurada») usa este mismo camino. El aviso visible es «Inicia sesión en la ventana
        de Edge con la cuenta configurada; la aplicación continúa sola en cuanto entres.».
    -   **Cuando la página ya es el buzón** la aplicación pregunta, **una sola vez por buzón**, con el
        diálogo «¿Ya iniciaste sesión con <correo configurado>?» y los botones «Sí» / «No». Con «No» la
        espera sigue en silencio —no se repite la pregunta— y sólo vuelve a preguntar si la página deja de
        ser el buzón y vuelve a serlo.
    -   **Con «Sí» se valida de inmediato** —no se confía a ciegas en la confirmación—: se lee la identidad
        de la sesión desde el elemento dedicado del menú de la cuenta (`#mectrl_currentAccount_secondary`);
        si no se puede, desde las **cookies de la sesión** del perfil propio; y si tampoco se puede leer, la
        decide el **nombre visible del buzón** —la parte central del título de la página («Email - Jhonatan
        Pedraza - Outlook»)— comparado con el usuario del correo configurado (regla 62). Si la identidad
        leída es **otra cuenta** —o el nombre del buzón es de otra persona—, se avisa («La sesión abierta es
        de otra cuenta; pulsa «Iniciar sesión de nuevo» cuando estés dentro de <correo>») y se detiene. Si
        **no hay nada legible** que compruebe la cuenta (ni menú, ni cookies, ni nombre del buzón), la sesión
        **no se acepta a ciegas**: se avisa («No se pudo comprobar la cuenta de la sesión; asegúrate de estar
        dentro del buzón de <correo> y vuelve a pulsar «Sí».») y **se sigue esperando**, volviendo a
        preguntar unos 8 segundos después. Con la cuenta comprobada se registra la cuenta (clave
        `Outlook.SessionAccount`), la sesión queda Activa y **se cierra Edge**.
    -   **Si la ventana se cierra antes de entrar**, el motivo es «Se cerró la ventana de Outlook antes de
        iniciar sesión con la cuenta configurada.» (sin bucle ni reintento). La lectura del menú espera como
        máximo 2,5 s por disparador antes de pasar a las cookies. El freno del «De» del compositor (S150)
        usa sólo controles dedicados —`data-automationid` `fromButton`/`fromField`, `aria-label` o `title`
        «De»/«From»—; si no hay lectura legible, el envío sigue, como antes.

58. **Se retiran la automatización del cierre de sesión de Microsoft y el ingreso automático (S180, versión
    0.73).** Las reglas 52, 53 y 56 quedan como historial de versiones congeladas: el flujo ya no cierra la
    sesión de Microsoft por URL ni por el menú, ni escribe la contraseña ni detecta el doble factor por su
    cuenta; para eso está el camino manual de la regla 57. La verificación (regla 45) sigue sin abrir
    navegador.

59. **Configuración de correo: sólo el correo; la contraseña queda oculta (S180, versión 0.73).** La sección
    de correo de la pantalla de Configuración muestra únicamente el campo de correo electrónico, con su
    validación de formato. El campo de contraseña deja de mostrarse, de exigirse y de validarse; la clave
    almacenada se conserva (puede volver en una versión futura) y no se borra.

60. **Los botones de conexión quedan habilitados al terminar (S180, versión 0.73).** «Comprobar conexión» e
    «Iniciar sesión de nuevo con la cuenta configurada» quedan siempre habilitados después de cualquier
    comprobación o reingreso —hayan salido bien o mal—; sólo se deshabilitan mientras hay una operación en
    curso.

61. **El informe de notificaciones lleva el remitente en su cabecera (versión 0.73).** Después de «Datos de:»
    y «Ejecutado el:», cada hoja del informe escribe «Enviado desde: <correo configurado>», la cuenta desde
    la que salieron los envíos del lote (o «—» si no hay ninguna).

62. **La cuenta de la sesión se comprueba por el menú, las cookies y el nombre visible del buzón (S181, versión
    0.74).** La verificación de S180 (regla 57) gana un tercer escalón y deja de aceptar a ciegas:

    -   **El orden de la comprobación es menú → cookies → nombre visible del buzón.** El nombre visible del
        buzón es la parte central del título de la página («Email - Jhonatan Pedraza - Outlook») y se compara
        con el **usuario del correo configurado** por palabras, sin puntos, acentos ni mayúsculas y en
        cualquier orden (`jhonatan.pedraza@…` ↔ «Jhonatan Pedraza» ✓; `viviana.nino@…` ↔ «Viviana Nino» ✓;
        «Jhonatan Pedraza» contra `viviana.nino@…` ✗; nombre vacío o nulo ✗).
    -   **Un «Sí» sin nada legible ya no se acepta a ciegas.** Si el menú y las cookies no decidieron y el
        título del buzón tampoco dice nada, la sesión no se acepta: la aplicación avisa «No se pudo comprobar
        la cuenta de la sesión; asegúrate de estar dentro del buzón de <correo> y vuelve a pulsar «Sí».» y
        **sigue esperando en la ventana visible**, volviendo a preguntar unos 8 segundos después (la pregunta
        se habilita de nuevo y se reprograma).
    -   **Un buzón de otra cuenta se avisa y no se usa.** Si el nombre visible del buzón es de otra persona, se
        avisa («La sesión abierta es de otra cuenta; pulsa «Iniciar sesión de nuevo» cuando estés dentro de
        <correo>») y **no se envía**; tampoco al abrir para enviar con la sesión activa: **aunque la cuenta
        registrada coincida con la configurada**, si el buzón abierto muestra otro nombre, la sesión **no se
        acepta** —se anota en la bitácora, con el nombre enmascarado, y sigue el camino manual—.
    -   **La sesión activa se acepta también por el nombre del buzón.** Sin cuenta registrada que la avale —o
        con una registrada distinta—, si el menú y las cookies no deciden y el nombre del buzón corresponde a
        la cuenta configurada, la sesión se acepta: se registra la cuenta, queda Activa y se anota en la
        bitácora. Un nombre legible que no corresponde **no** se acepta como aval.
    -   **La bitácora sigue enmascarada**: el nombre leído se escribe enmascarado (ningún correo completo) y
        nunca se registra la contraseña. Quedan intactas la ventana visible y la pregunta única por buzón
        (regla 57), la verificación que no abre navegador (regla 45) y el resto de las reglas vigentes.

63. **La leyenda de Conexiones pide completar el ingreso hasta ver el buzón (S181, versión 0.74).** El texto
    de ayuda de la tarjeta del correo —el que explica cómo se ingresa en la ventana visible— pide completar el
    ingreso **hasta que se vea el buzón de esa cuenta**: si Microsoft ofrece crear una llave de acceso o un
    paso extra, se omite o se cancela, y **no se cierra la ventana antes de llegar al buzón**; la aplicación
    detecta el ingreso cuando la página ya es el buzón.

#### El botón «Nueva ejecución» después de una corrida

-   **Terminada la corrida, el botón de juego ofrece empezar de nuevo.** Queda
    **azul** y su rótulo dice «Nueva ejecución» (o «Empezar otra ejecución»):
    es una invitación a comenzar otro lote, no una acción sobre el lote anterior.
-   **Al pulsarlo se vuelve a validar la PLANILLA** igual que al inicio de una
    corrida: si el archivo está bien y **sin** valores en `CUOTA MENSUAL` ni en
    `TOTAL MENSUAL POLIZA`, el botón pasa a **verde** con su rótulo normal
    («Iniciar proceso») para arrancar el lote siguiente; si el archivo **tiene**
    esos valores, el botón queda **inactivo** con el mensaje de que el archivo
    está lleno y que por favor lo limpie.
-   La validación **no borra ni modifica nada** por su cuenta: sólo dice qué hay
    que hacer. El lote anterior queda intacto en la base y en el Historial.

### 2.31 Historial

La sección **Historial y reportes** (antes «Historial») consulta los lotes guardados en la
base local, del más reciente al más antiguo. Consultar es **sólo lectura**: consultar no
modifica, no borra, no reanuda y no envía nada. La sección tiene **dos acciones** sobre un
lote, y sólo esas dos: descargar su informe cuando está listo y cerrar un lote que quedó
con la corrida abierta.

-   **Informe del lote.** En la fila de cada lote, antes del botón que despliega el
    detalle, hay un botón con el ícono de Excel y una flecha, con el texto
    emergente «Descargar reporte del lote <código>». El botón está **inactivo mientras
    el informe no esté listo** y **sólo se habilita cuando el informe existe y está
    terminado**; **no genera** el informe bajo demanda. Habilitado, al pulsarlo se abre
    la carpeta donde está el informe ya escrito (la **carpeta donde se guardan
    los reportes** —con la subcarpeta `Reportes` que la aplicación crea siempre
    dentro— si está configurada, o `Reportes\` de la raíz de salida, con la
    estructura del apartado 2.12.2) para que el analista vea el archivo. No hay
    una sección nueva de reportes: el botón vive en la fila del lote.
-   **Cancelar un lote con la corrida abierta.** Un lote cuya ejecución quedó
    `EJECUTANDO` porque la aplicación se cerró a mitad de una corrida no se
    reconcilia solo y puede quedar así para siempre. En la fila de ese lote, el
    Historial ofrece **«Cancelar lote»**: cierra la ejecución y el lote como
    `CANCELADO_POR_ANALISTA`, **sin borrar nada** (la PLANILLA y los PDFs se
    conservan donde están, como con «Detener aquí») y avisa de lo que hizo. Con
    eso, esos lotes dejan de aparecer como «En ejecución» para siempre.
-   La sección se renombra a **«Historial y reportes»** en el menú y en su
    encabezado.

-   **Una fila por lote** con: **código** del lote, **fecha** (la de la última ejecución; si
    no hay ejecuciones, la de creación), **estado** del lote con el mismo texto y color que
    en el resto de la aplicación, **correos** (enviados y pendientes o fallidos, por ejemplo
    «0 enviados · 55 pendientes») y **PDFs** (generados sobre el total de jubilados del
    lote, por ejemplo «61 PDFs»).
-   **Detalle expandible.** Cada fila se expande y se colapsa con su indicador visible y, al
    abrirse, muestra el **resumen** del lote (código, periodo, estado, correos y PDFs) y el
    **listado de personas** del lote: nombre, cédula, correo, estado del correo (Enviado,
    Fallido, Pendiente o el que corresponda) y el motivo cuando lo haya. Cada fila se
    expande y se colapsa por su cuenta; por omisión todas empiezan colapsadas.
-   **Búsqueda.** Una caja de búsqueda filtra la tabla por **código de lote** o por el
    **correo** de alguna de las personas del lote; sin texto se muestran todos los lotes.
    No hay otros filtros por ahora.
-   Los **datos de las tablas** se pueden **seleccionar y copiar** con `Ctrl+C`: los del
    lote (código, fecha, estado, correos y PDFs) y los de cada persona (nombre, cédula,
    correo, estado del correo, tiempo y motivo). Es para pegar el dato en Excel y buscarlo
    con comodidad. Los encabezados de columna no se copian y el resto de la sección sigue
    siendo de sólo lectura.
-   El **portapapeles** recibe el dato: con el **botón derecho** sobre una celda aparece el
    menú con **«Copiar»** (el valor de esa celda) y **«Copiar fila»** (la fila completa
    separada por tabuladores, para que al pegarla en Excel caiga una columna por campo).
    Con **doble clic** se selecciona la **palabra** y con **triple clic** todo el texto de la
    celda, y `Ctrl+C` copia la selección. Si otra aplicación tiene tomado el portapapeles,
    la aplicación lo avisa con un mensaje breve en lugar de fallar en silencio.
-   El **refresco** de la lista (cada dos segundos) **no rehace la vista**: reutiliza las
    filas y actualiza sólo los valores que cambiaron, de modo que la selección de texto y
    el foco se conservan y el copiado no se pierde.
-   **Carga perezosa**: la página de lotes carga lo mínimo para mostrarse —los contadores
    de correos y PDFs se calculan en la base de datos— y las **personas de un lote se
    cargan sólo cuando ese lote se abre**; mientras llegan, la fila avisa «Cargando
    personas…». El refresco automático vuelve a consultar los contadores de la página y
    sólo las personas del lote abierto.
-   La sección no tiene botones de acción: no reanuda, no envía, no descarta y no borra
    lotes.
-   Si no hay lotes guardados, se muestra el estado vacío de la sección.

18. **Cuando el envío no encuentra un botón o un campo del redactor** de Outlook web, la
    bitácora de errores registra la dirección y el título de la página y las etiquetas
    visibles de botones y campos (sin el contenido del correo) para ajustar los
    selectores, y el destinatario queda Fallido con su motivo; nunca se envía a medias.

## 3. Flujo de fases

Cada corrida abre **un lote, y uno solo**, después de leer y contar los dos
insumos y antes de pedir la confirmación. El lote guarda su código, la fecha
y hora de inicio y la huella de cada insumo —tamaño, fecha y SHA-256 del
archivo real—, para que después se pueda probar con qué archivos se corrió.

Cada fase deja su fila en ese lote con su hora de inicio, su hora de fin, su
estado y su resultado; cuando falla, además, el motivo. Una fila de fase
cerrada **no se reabre**: un reintento no convierte un fallo en un éxito. Si
el lote no se pudo registrar, la corrida lo dice y no finge que quedó
guardada.

### Fase 1: Lectura y validación de los dos insumos

1.  El analista da iniciar.
2.  La aplicación verifica que el archivo destino del Consolidado 2 no esté
    bloqueado. Si lo está, el proceso queda en pausa con el nombre del
    archivo y espera a que el analista lo cierre y presione play
    (apartado 2.24.2). No se aborta.
3.  Abre el archivo del Consolidado 1 y revisa que la hoja configurada
    exista y tenga las columnas del Anexo A, **ubicadas por nombre**.
4.  Abre el archivo del Consolidado 2 y revisa lo mismo con las columnas
    del Anexo B.
5.  Cuenta las filas de póliza de cada hoja y deja el resultado listo para
    la fase 2. **No crea hojas ni modifica archivos**: la fase 1 es de
    solo lectura.
6.  El resultado y el estado de la fase se registran en SQLite asociados al
    lote y a la ejecución, con la hora de inicio y de fin.

La aplicación ya no arma el consolidado: recibe el Consolidado 1 armado por
la operación (apartados 1.1 y 1.2).

### Fase 2: Cruce y llenado del Consolidado 2

1.  El analista pulsa el botón para iniciar la fase 2. El sistema arranca con
    los dos insumos ya llenos y listos: no hay ninguna espera por llenado
    manual dentro de la fase.
2.  La aplicación lee las dos hojas **una sola vez** y arma en memoria un
    índice por cédula y número de póliza. No aplica filtros de Excel ni
    depende de que el analista los tenga puestos (Anexo H.4).
3.  Recorre el Consolidado 2 por bloques de cédula, en el orden del
    archivo. Dentro de cada bloque agrupa por número de póliza.
4.  Para cada grupo toma los valores de CUOTA MENSUAL del Consolidado 1 en
    el orden de aparición y los escribe en las filas de póliza del
    Consolidado 2. **Las filas que no son póliza no se tocan**: se
    reconocen porque el número de póliza trae texto.
5.  Asegura el TOTAL MENSUAL POLIZA del grupo: la columna trae una
    fórmula (`=(H5+H6+H7)` en un grupo de tres filas, `=+H5` en uno de
    una) o un número suelto. La aplicación verifica que esa fórmula cubra
    exactamente las filas del grupo, la corrige si no, y guarda la fórmula
    junto con su resultado en caché, en la celda combinada que abarca el
    grupo (Anexo C.7). **Si el grupo se va a escribir, el total queda
    siempre como fórmula con su resultado en caché, aunque la celda ya
    tuviera el número correcto escrito como valor**: un total congelado
    deja de responder cuando alguien cambia una cuota a mano. Un grupo que
    no se escribe no se toca, ni su total ni sus celdas.
6.  Escribe los valores con la precisión exacta del Consolidado 1 y no
    cambia ningún formato de celda.
7.  Si una fila de póliza de la PLANILLA no encuentra su dato en la BASE, si un
    grupo tiene distinta cantidad de filas entre los dos archivos, o si encuentra
    un conflicto de valor, **la corrida no se detiene**: se deja ese grupo sin
    modificar, se registra el motivo con el archivo, la hoja, la fila y la
    persona, y se continúa con el siguiente grupo. Nunca se sobrescribe un valor
    distinto ni se elige por su cuenta. Al terminar se informa cuántos grupos
    quedaron sin completar y por qué.

    Una celda de `CUOTA MENSUAL` de una **fila de póliza** se considera vacía
    cuando no tiene valor **o cuando vale cero**: en los dos casos se completa
    con el valor de la BASE, siempre que el grupo tenga la misma cantidad de
    filas en los dos archivos. Una celda con cualquier otro valor distinto de
    cero es un dato del analista: se informa y no se sobrescribe. Las filas de
    concepto nunca se completan, aunque estén vacías o en cero.
8.  Al terminar, reemplaza el archivo del Consolidado 2 en un solo paso,
    desde lo calculado en memoria. El archivo original no se toca hasta
    ese momento.
9.  El estado y el resultado se registran en SQLite, con la hora de inicio
    y de fin.

La llave del cruce queda definida: **cédula + número de póliza**, y dentro
de cada grupo se asigna por orden de aparición. El riesgo asegurado **no**
se usa como llave, porque no coincide entre los dos archivos en una parte
de los casos (Anexo H.5.4). La columna CUOTA MENSUAL es la que se completa
y la columna TOTAL MENSUAL POLIZA es la que calcula la aplicación.

### Fase 3: Generación de PDFs

1.  Por cada cédula del archivo completado, la aplicación genera un PDF
    con los rubros asociados a ese jubilado, mostrados en dos tablas. El
    diseño detallado está pendiente.
2.  Apenas termina de generarse, cada PDF se protege con contraseña. La
    contraseña es la cédula del jubilado asociado a las pólizas.
3.  Hoy son 70 jubilados, es decir, 70 PDFs, pero la cantidad es
    variable.
4.  Los PDFs se guardan en la subcarpeta `PDFs` de la raíz de salida configurada, en la carpeta del día de la
    ejecución y del lote: `<raíz de salida>\PDFs\<AAAA>\<MES EN LETRAS>\<DÍA>\<CÓDIGO DEL LOTE>\`, con el año, el
    mes en letras y el día sin ceros de la fecha en que empezó la ejecución (apartado
    2.12.2). Cada tipo de archivo de esa ejecución queda en su subcarpeta bajo las
    carpetas de su día —`PDFs` para los PDF (con `Descartados` dentro para los
    descartados), `Respaldo` para el respaldo, `Reportes` para el informe y `Logs`
    para la
    bitácora—, y el informe va en su ruta
    configurable. El título del PDF sigue usando el período del lote, y cada PDF se llama con el
    **nombre del jubilado** (apartado 2.12.2). **Si no hay carpeta configurada, la fase 3
    y la fase 4 se omiten** y el proceso termina después de la fase 2 informándolo
    (apartado 2.24.1).
5.  La generación corre en segundo plano y su barra de progreso muestra
    los PDFs generados sobre el total.
6.  El resultado por jubilado y el estado de la fase se registran en
    SQLite para permitir consultar y recuperar el proceso.

Pendiente: confirmar si el PDF incluye solo pólizas o también otros
conceptos como fondo navideño o ahorro de vacaciones. Los datos de cada
jubilado disponibles están en el Anexo B.

#### El documento de la fase 3

Un PDF por jubilado, con este contenido y este orden:

1.  **Encabezado**: el logo de Fonprebel arriba a la derecha, chico y opaco,
    y centrado el título «REPORTE FACTURACIÓN MENSUAL FONPREBEL AÑO» seguido
    del año del período del lote. El año no se escribe a mano. Entre el bloque
    del logo y el bloque de identificación queda **un margen vertical claro**
    (del orden de siete milímetros), para que el logo no quede pegado a la
    tabla.
2.  **Bloque de identificación**, una fila de encabezados y una de valores:
    `MES`, `CÉDULA ASOCIADO` y `NOMBRE ASOCIADO`. El mes es el del lote, en
    mayúsculas, y el nombre es el del asociado en la planilla.
3.  **Tabla de detalle**, una fila por cada fila del asociado en la
    planilla: `RIESGO ASEGURADO`, `COMPAÑÍA`, `CONCEPTO`, `# PÓLIZA`,
    `CUOTA MENSUAL` y `TOTAL`. Las cuotas y los totales son los que la
    corrida dejó escritos en la planilla: el PDF no calcula nada por su
    cuenta.
4.  **La columna `TOTAL` se agrupa con la misma regla que la planilla**: las
    filas que son lo mismo van juntas en una sola celda combinada con su suma.
    Son «lo mismo» las filas de la misma póliza y, cuando la fila no trae
    póliza, las del mismo concepto: dos filas de «FONDO NAVIDEÑO» seguidas se
    combinan igual que dos filas de la misma póliza, y dos conceptos distintos
    son dos grupos. Es la misma agrupación del TOTAL MENSUAL POLIZA, con los
    conceptos incluidos como filas propias.
5.  **Fila de cierre `TOTALES`** con la suma de todo lo que muestra el
    documento.

Reglas del documento:

-   Los importes se escriben en formato colombiano, con separador de miles y
    sin decimales, igual que en la planilla.
-   **El PDF sólo se genera para un jubilado con todos sus datos completos.**
    Si alguna de sus filas quedó sin completar por una incongruencia, no se
    genera su documento y el motivo queda en la bitácora; se informa cuántos
    quedaron sin generar. La fase queda **COMPLETADA** cuando se generaron todos los PDFs
    posibles (los de los jubilados con datos completos), aunque queden jubilados sin
    documento: la pantalla lo informa con el aviso de cuántos quedaron sin documento.
    Queda **Fallida** sólo si falla la generación o la escritura de alguno de los
    documentos que sí podían generarse, o si la lectura de la hoja lo impide.
-   Cada PDF se cifra con **la cédula del jubilado, sin puntos**, como
    contraseña de apertura.
-   **La columna `# PÓLIZA` de una fila de concepto lleva el texto del
    concepto**, no queda vacía: una celda en blanco se lee como un dato que
    falta y en esa fila no falta nada.
-   El orden de las filas es el de la planilla, para que el documento se pueda
    cotejar contra el archivo sin buscar.

### Fase 4: Envío por correo

El envío usa Microsoft Edge con Outlook web y Playwright (apartado 2.30); no hay
SMTP. Requiere un **correo activo configurado** (apartado 2.9.3) y que la fase 3
haya terminado con al menos un jubilado con su PDF en estado `GENERADO`. Sin
correo configurado la fase **no arranca y queda en cero** con la leyenda «Para
enviar correos, debe configurar un correo»; el lote queda pendiente por envío y
se puede enviar más adelante sobre el mismo lote, que no repite los envíos ya
confirmados.

1.  Cada PDF se envía en un correo individual al correo indicado en el
    archivo del analista (columna CORREO ELECTRÓNICO, Anexo B). Cada jubilado recibe solo su archivo.
2.  Si el registro no tiene correo (por ejemplo, solo tiene WhatsApp), no se
    envía, queda registrado en los logs y no cuenta como correo disponible
    para enviar.
3.  La aplicación abre Edge con su perfil propio —cerrando antes las ventanas huérfanas de una corrida
    anterior que usen ese perfil, nunca el Edge personal del analista (apartado 2.30 r32)— y hace el ingreso
    con las credenciales guardadas; si la sesión guardada en su perfil es de otra cuenta,
    la descarta y vuelve a entrar con la cuenta configurada, y antes de enviar
    comprueba que el «De» del mensaje sea la cuenta configurada (apartado 2.30
    r27 y r28); si Outlook pide verificación en dos pasos, avisa en la pantalla y
    espera sin tope de tiempo (apartado 2.30). Si Edge no se pudo abrir, el motivo corto y accionable
    aparece en la pantalla y en la bitácora, y la corrida no se muere en silencio (apartado 2.30 r33).
4.  El envío corre en segundo plano, uno por uno, sin bloquear la interfaz.
5.  Cada destinatario queda en la base en el momento en que ocurre: **Pendiente**,
    **Enviando**, **Enviado** o **Fallido** con su motivo. La pantalla del envío
    muestra la lista y el contador de enviados contra pendientes, actualizándose a
    medida que se envían (apartado 2.30 r10).
6.  Si un correo falla, ese jubilado queda Fallido y la tanda sigue con el siguiente.
7.  Si la sesión de Outlook se cae a mitad de la tanda, la aplicación intenta
    ingresar de nuevo; si tras dos intentos no queda sesión activa, registra, marca
    la sesión Caducada y detiene el envío del lote, que queda reanudable para la
    próxima.
8.  Al reanudar un lote, no se vuelven a enviar los correos cuyo estado esté
    confirmado como enviado.
9.  Los casos pendientes, fallidos o inciertos se muestran de forma diferenciada.
10. Los errores de envío también se registran en la bitácora de errores.
11. Un destinatario cuyo correo esté vacío o tenga un formato inválido queda **omitido
    con su motivo** y no se intenta enviar (apartado 2.30 r25).
12. El reintento del play reenvía los `FALLIDO` y los `INCIERTO`, con la leyenda que
    avisa del riesgo de duplicar un envío incierto (apartado 2.30 r24 y r26).

### Fase 5: Informe de notificaciones

1.  Al terminar el envío de correos, la aplicación genera un archivo
    Excel de resumen con tablas, no en formato de log.
2.  Una tabla lista las cédulas de los jubilados que sí fueron
    notificados por correo y otra las de quienes no fueron notificados,
    por ejemplo por no tener correo o por un error de envío.
3.  El Excel se genera en la **carpeta donde se guardan los reportes** —la que el
    analista configuró en Configuración, con la subcarpeta `Reportes` que la
    aplicación crea siempre dentro—, o en la subcarpeta `Reportes` de la raíz de
    salida si no la configuró:
    **la falta de ruta de reportes no bloquea el informe** (apartado 2.12.2). El informe tiene
    **exactamente dos hojas**, «Notificados» y «No notificados»; no lleva
    una hoja de fases: el estado de cada fase se consulta en la pantalla de
    Ejecución y en el Historial.
4.  Con este informe se cierra el proceso.
5.  El informe debe corresponder al lote procesado e identificarlo para
    mantener trazabilidad.
6.  Este Excel es un informe de resultado final presentado en tablas, no
    un log. Los logs técnicos y de ejecución siguen en archivos `.log`
    (apartado 2.17).

7.  **Columnas de las tablas (definidas en esta versión).**
    -   Tabla **Notificados**: `CÉDULA`, `NOMBRE`, `CORREO` y `FECHA DE ENVÍO`.
    -   Tabla **No notificados**: `CÉDULA`, `NOMBRE`, `CORREO`, `ESTADO` y `MOTIVO`. El
        estado es el que ya muestra el Historial (Enviado, Fallido, Incierto, Pendiente,
        Omitido) y el motivo es su explicación, o «—» si no la tiene.
8.  **Nombre y ubicación del archivo.** El informe se llama
    `Informe de notificaciones <código del lote>.xlsx` (por ejemplo
    `Informe de notificaciones LOT-048.xlsx`) y se escribe en la **carpeta donde se
    guardan los reportes** —la configurada, con la subcarpeta `Reportes` que la
    aplicación crea siempre dentro— o en la subcarpeta `Reportes` de la raíz de
    salida si no, en la subcarpeta del lote (apartado 2.12.2): no en la carpeta del lote
    junto con sus PDFs.
9.  **Al terminar el envío de correos, la Fase 5 arranca sola**: no hace falta que el
    analista pulse nada. Primero se hace el **segundo intento** de los destinatarios que
    quedaron `FALLIDO` o `INCIERTO` (los inciertos también, porque puede que ya salieron y
    ese es el riesgo que el analista acepta); después se genera el **informe de
    notificaciones** de ese lote, haya fallos o no. La hoja «No notificados» lista lo que
    no salió.
10. Lo que **no se pudo enviar tras el segundo intento** queda dicho **«no se pudo enviar
    después del segundo intento»**, con su motivo, **en la bitácora** y **en el archivo de
    reporte**; en la bitácora **nunca** se escribe la dirección de correo, el asunto ni el
    cuerpo del mensaje. Los que sí salieron se reportan igual, en la hoja «Notificados».
11. El **reintento manual** «Reintentar envíos fallidos» se conserva como **tercer
    intento**, con su aviso de que puede duplicar un correo, y al terminar **regenera el
    informe** para que no quede viejo; vive en un **botón propio con un ícono de flecha
    circular, debajo del play** (el play vuelve a «Iniciar proceso» o «Nueva
    ejecución»), y **no se muestra** si no quedan destinatarios reintentables ni durante
    una corrida en marcha.
12. Los **pasos de la fase** (los que se pintan en rojo, ámbar y verde) **dicen la verdad**
    y **se ven en vivo**: la marca de «armar las tablas del informe» no se pone verde antes
    de armar las tablas, se cede el turno de pintado después de cada marca para que se vean
    las transiciones, y **el paso en curso se muestra junto al indicador de la fase** (por
    ejemplo, «Escribe el Excel del informe»). El anillo de la Fase 5 llega al **100 %**
    y se queda lleno al terminar la corrida: el tablero no se reinicia solo, y los anillos
    y el progreso general vuelven a cero únicamente cuando el analista empieza otra
    corrida o cancela y deshace (regla de la versión 0.58).
13. Al terminar la corrida y **volver a Ejecución**, la fase 5 y el informe siguen siendo
    coherentes: el estado del lote recién terminado no desaparece al navegar.
14. **La comprobación previa no bloquea a un lote ya avanzado.** El aviso de que la
    PLANILLA trae importes escritos en `CUOTA MENSUAL` o `TOTAL MENSUAL POLIZA` aplica sólo
    a una corrida que empieza de cero: esas celdas las llena la propia Fase 2. Con el
    informe generado, la Fase 5 queda `COMPLETADA` y el lote se cierra.

Los datos de cada jubilado disponibles están en el Anexo B.

------------------------------------------------------------------------

## 4. Especificación de negocio

Reglas de negocio conocidas hasta ahora; se irán afinando.

-   El proceso es mensual y lo opera un analista; no es un bot
    desatendido.
-   El consolidado anual lleva una hoja por mes, y cada ejecución agrega
    la del mes en curso.
-   El analista tiene del día 1 al 5 de cada mes para crear, mediante
    la aplicación, la hoja del mes actual. En ese plazo la hoja debe
    estar consolidada y cruzada, los PDFs armados y los correos
    enviados. Por ejemplo, para noviembre el plazo es del 1 al 5 de
    noviembre (Anexo A).
-   Solo las pólizas se completan con valores del consolidado. Los demás
    rubros (ahorro navideño, pagos extraordinarios, salud, pensión) los
    llena el analista y no se tienen en cuenta en el cruce.
-   Se genera un PDF por jubilado, protegido con contraseña igual a su
    cédula, sujeto a validación de seguridad del banco.
-   La notificación es solo por correo electrónico y de forma
    individual. Los jubilados con únicamente WhatsApp no se notifican.
-   Al cierre se entrega un Excel con quiénes fueron notificados y
    quiénes no, escrito en la carpeta donde se guardan los reportes —con la
    subcarpeta `Reportes` que la aplicación crea siempre dentro— si está
    configurada, o en
    `Reportes\` de la raíz de salida si no (apartado 2.12.2). Es un informe
    de resultado en tablas, no un log.
-   El proceso se organiza en lotes identificables.
-   Una reanudación continúa el mismo lote cuando corresponda; un
    procesamiento nuevo con información corregida genera un lote nuevo.
-   Los lotes anteriores se conservan para consulta y trazabilidad.
-   El estado de lotes, ejecuciones, fases y destinatarios se persiste
    en SQLite.
-   Los logs técnicos permanecen en archivos `.log` diarios, no en
    SQLite.
-   Las credenciales se cifran con DPAPI antes de almacenarse en SQLite.
-   La configuración (correo y credenciales, rutas de los insumos y de la
    carpeta de salida (raíz) se edita desde la pantalla de Configuración y se
    guarda en SQLite; no se usa archivo `.env`.
-   El acceso a la aplicación requerirá inicio de sesión con un usuario
    validado contra una base central de la empresa. Se desarrollará
    al final.
-   Pendiente: resto de la especificación de negocio y las métricas.

------------------------------------------------------------------------

## 5. Pendientes y decisiones por confirmar

-   **Registro de correos enviados.** Hoy la base guarda, por jubilado, el estado
    del envío, el número de intentos, la fecha de confirmación y el último error.
    No existe un registro por mensaje —asunto, plantilla, adjunto, resultado—; si
    el analista lo necesita para auditoría, es una tabla nueva y se decide con la
    fase 4 (§3).

### 5.1 Datos y reglas de negocio

**Postergado a una etapa posterior (versión 0.16):** los pendientes sobre
los archivos de pólizas —sus nombres, su extensión, cuántos son y cómo se
identifica el que corresponde a cada tipo— **no aplican a la versión
1.0.0**. La aplicación no los lee. Se conservan aquí porque la automatización
de esos archivos vuelve a necesitarlos más adelante.

**La ruta 2 quedó retirada en la versión 0.16 (S32):** era la carpeta con los
archivos de pólizas y la aplicación ya no la lee ni la configura. La reemplazan
los dos insumos: el Consolidado 1 (la BASE) y el Consolidado 2 (la PLANILLA).

Los pendientes que sí aplican a la 1.0.0 son los nombres y extensiones de
los dos consolidados y todo lo que depende de ellos.

-   Columnas de origen de cada uno de los 13 archivos y su
    correspondencia con las 8 columnas del consolidado (Anexo A).
-   Confirmar si la reducción de 16 a 13 insumos corresponde también a
    la cantidad de tipos de póliza, o sólo a la cantidad de archivos que
    se entregan de la ruta 2.
-   Nombres y extensión de los 13 archivos de la ruta 2, y cómo se
    identifica el que corresponde a cada tipo de póliza.
-   Confirmar que RAMO y CEDULA ASOCIADO son dos columnas distintas del
    consolidado.
-   Confirmar el nombre exacto y la extensión del archivo consolidado, y
    cómo se determina el archivo de cada año.
-   Definir qué hace la aplicación si la hoja del mes ya existe en el
    consolidado.
-   Definir el plazo mensual (Anexo A): si son días calendario o
    hábiles, y si la aplicación solo informa o también advierte o bloquea
    fuera de la ventana.
-   Confirmar el nombre exacto y la extensión del archivo del analista, si
    se renueva cada mes y cómo se identifica el del mes en curso.
-   Confirmar si RIESGO ASEGURADO (archivo del analista) y RIESGO
    ASOCIADO (consolidado) son la misma columna con nombre distinto.
-   Definir el significado y quién llena las columnas MES, TOTAL MENSUAL
    POLIZA y OBSERVACIONES del archivo del analista.
-   Confirmar que CELULAR contiene el número de WhatsApp de los
    jubilados sin correo.
-   Definir qué columnas llena el analista y cuáles completa la
    aplicación en la fase 2 (Anexo B).
-   Llave del cruce entre consolidado y archivo del analista, y manejo
    de casos sin coincidencia.
-   Contenido y diseño de los PDFs (solo pólizas o también otros rubros;
    dos tablas).
-   Formato de la cédula como contraseña del PDF (con o sin puntos).
-   Columnas exactas del informe en Excel de la fase 5 (notificados y no
    notificados).
-   Resto de la especificación de negocio.

### 5.2 Correo y seguridad

-   **Resuelto en la versión 0.31 (apartado 2.30):** el banco no habilitó SMTP ni
    relay; el envío usa Microsoft Edge con Outlook web. Las credenciales son la
    cuenta y la contraseña de la tarjeta «Correo y credenciales» (apartado 2.9.3);
    el ámbito DPAPI queda confirmado en `CurrentUser`.
-   Definir límites de envío y política de reintentos en Outlook web.
-   Definir cómo tratar un envío cuyo resultado sea incierto por una interrupción.
-   Validar la política de contraseña de los PDFs y el tratamiento de
    datos personales.
-   Confirmar con TI el tipo de proxy (HTTP, SOCKS u otro) y su formato
    (dirección y puerto juntos o separados).

### 5.3 Lotes e historial

-   Confirmar el formato definitivo del identificador de lote.
-   Definir los estados exactos de lote, ejecución, fase y destinatario.
-   Definir las condiciones precisas para permitir reanudar una fase o
    un lote.
-   Definir cuándo un analista debe continuar un lote existente y cuándo
    crear uno nuevo.
-   Definir la retención del historial y las políticas de eliminación,
    si existen.
-   Definir la fórmula exacta del progreso general cuando las fases 2,
    3 y 4 estén trabajando simultáneamente.

### 5.4 Base de datos

-   Confirmar las columnas, tipos, claves, relaciones, restricciones e
    índices de las tablas propuestas.
-   Definir la política de respaldo y recuperación de SQLite.
-   Validar ubicación local y permisos con TI.
-   Confirmar el contenido definitivo de `DatabaseDictionary.md`.
-   Definir cómo se distribuyen las migraciones con la aplicación (se
    aplican al iniciar) y si se exportan scripts SQL para TI.
-   La versión de .NET quedó cerrada en **.NET 8 LTS** (`net8.0-windows`, decisión
    D-01, es la que está en `global.json` y en los `.csproj`); con ella se alineó EF
    Core en 8.x. Queda pendiente con TI la política de actualización de plataforma.
-   Definir el tiempo de espera ante bloqueo y la configuración del
    modo WAL de SQLite.

### 5.5 Instalación y entorno corporativo

-   Validar con TI si se permite instalar aplicaciones en el equipo del
    analista.
-   Definir si el despliegue será MSI, MSIX, portable u otra modalidad
    autorizada.
-   Confirmar arquitectura objetivo de Windows y permisos de ejecución.
-   Confirmar si el equipo dispone de las dependencias y políticas
    necesarias para acceder al correo y a las rutas locales.
-   Validar con seguridad/TI el almacenamiento local de datos,
    protección DPAPI, permisos de SQLite y tratamiento de información de
    jubilados.

### 5.6 Interfaz, recursos y métricas

-   Nombre y formato del archivo del logo para la marca de agua (se
    entrega en la raíz del proyecto y se mueve a `Assets/`).
-   Umbral en milisegundos para considerar lenta una conexión (punto
    amarillo). **Retirado en la versión 0.17:** la pantalla ya no lo muestra y
    la conexión sólo informa verde, rojo o gris (S44).
-   Confirmar los indicadores, filtros y gráficos definitivos del
    tablero de métricas.
-   Definir si las métricas incluyen el cumplimiento del plazo del 1 al
    5 de cada mes.
-   Definir la fórmula del progreso general del modal de seguimiento.
-   Detalles visuales finales de la sección de historial y
    configuración.

### 5.7 Configuración y carpeta de salida

-   Cuenta y contraseña de correo reales (las entrega el analista).
-   Rutas locales de los dos insumos y sus nombres de archivo: los entrega
    el analista para el mes en curso y se configuran (apartado 2.9).
-   Duda funcional pendiente de aclarar con el funcional; se incorporará
    cuando se resuelva.
-   Confirmar la lista final de parámetros editables (apartado 2.9.1).
-   Confirmar la carpeta de salida (raíz, con `PDFs` (y `Descartados` dentro),
    `Respaldo`, `Reportes` y `Logs` (oculta, con `Descartados` dentro)) y, si se
    quiere aparte, la ruta de reportes
    (opcional: sin ella el informe va en `Reportes\` de la raíz). Sin la carpeta
    de salida el proceso termina en la fase 2 (apartado 2.24.1).
-   Nombre y estructura del Excel de salida.
-   Definir si un cambio de configuración aplica de inmediato o desde la
    siguiente operación o lote.
-   Definir si la pantalla de Configuración requiere algún control de
    acceso.
-   Definir dónde se almacenan las columnas por tipo de póliza y la
    llave del cruce.
-   Confirmar si el proxy aplica solo a las conexiones de correo o
    también a otras.

### 5.8 Inicio de sesión y base central

-   Fecha en que estará disponible la base central de SQL Server.
-   Cómo se conecta la aplicación a la base desde el equipo del analista
    (red, cadena de conexión y credenciales de servicio).
-   Si la aplicación solo lee, con un usuario de solo consulta, o también
    escribe el registro de sesiones.
-   Dónde se guarda el registro de sesiones: base central o local.
-   Qué se guarda de cada sesión (inicio, cierre, duración y
    desconexión).
-   Si habrá roles o solo acceso sí o no.
-   Esquema de la base: tablas, columnas y cómo se relaciona cada
    usuario con el aplicativo o cliente.
-   Quién administra la base central y quién puede restablecer
    contraseñas.
-   Cómo se almacenan y verifican las contraseñas: el criterio técnico
    está fijado en el apartado 2.23.5. Falta confirmar con quien
    administre la base si el directorio o la base central ya imponen un
    mecanismo propio, que tendría prioridad sobre ese criterio.
-   Qué ocurre si la base central no está disponible (se recomienda
    bloquear el acceso).
-   Si habrá cierre de sesión por inactividad.

### 5.9 Lectura y llenado de los consolidados

-   Confirmar el nombre y la extensión del archivo de cada mes y de cada
    año, que se configuran (apartado 2.9).
-   Confirmar cuál es la hoja del mes en curso en cada libro; se elige en la
    configuración y no por el nombre ni por la fecha del archivo.
-   Confirmar que `COBRO CIA` no se usa en ninguna hoja (Anexo A.2).
-   Confirmar la regla del Anexo C.6: cuando el Consolidado 2 tiene una sola
    fila para una póliza y el Consolidado 1 varias, se escribe la suma.
-   Definir quién revisa la bitácora de filas sin correspondencia y con qué
    frecuencia. Hoy solo se registran y no detienen el proceso
    (Anexo H.5.6).

------------------------------------------------------------------------

## 6. Reglas para el equipo de desarrollo y agentes de codificación

Estas reglas aplican al implementar esta especificación:

1.  Leer la especificación completa antes de modificar o crear código.
2.  No inventar rutas, columnas, llaves de cruce, reglas de negocio,
    credenciales, nombres de hojas ni formatos que estén marcados como
    pendientes.
3.  Si una decisión pendiente bloquea una implementación, solicitar
    aclaración antes de asumirla.
4.  Mantener la arquitectura sencilla descrita en este documento. No
    introducir sobreingeniería ni patrones sin una necesidad
    demostrable.
5.  Aplicar POO, interfaces y SOLID de forma pragmática.
6.  Respetar el máximo de 400 líneas de código por archivo.
7.  Mantener la interfaz desacoplada de la lógica de negocio y de
    infraestructura.
8.  No almacenar contraseñas ni secretos en texto plano, en código
    fuente, logs o archivos de configuración.
9.  Cifrar las credenciales con DPAPI antes de persistirlas en SQLite.
10. No almacenar logs en SQLite: los logs permanecen en archivos diarios
    `.log`.
11. No borrar el historial de lotes al crear un lote nuevo ni al
    actualizar la aplicación.
12. Gestionar los cambios de esquema mediante migraciones versionadas.
13. Mantener el diccionario de datos y las migraciones organizados y
    documentados.
14. No marcar un correo como enviado sin confirmación del mecanismo de
    envío.
15. Antes de implementar decisiones relacionadas con seguridad,
    instalación o acceso a recursos corporativos, respetar las políticas
    del banco y las autorizaciones de TI.
16. No usar archivos `.env` ni otros archivos de configuración en texto
    plano para contraseñas o secretos. La configuración editable vive
    en SQLite y se gestiona desde la pantalla de Configuración.
17. No inventar valores por defecto para parámetros pendientes (rutas,
    servidor de correo, puerto, seguridad, umbrales). Si falta un
    parámetro obligatorio, bloquear la operación afectada y mostrar un
    mensaje claro con el nombre del parámetro.
18. No escribir SQL en texto dentro del código: usar EF Core y LINQ.
    Si un caso no se puede resolver así, consultar antes.
19. No compartir un contexto de EF Core entre hilos. Crear contextos
    de vida corta con `IDbContextFactory`.
20. Mover el logo entregado en la raíz del proyecto a `Assets/` y
    registrarlo como recurso. No inventar ni sustituir el logo; si no
    está, solicitarlo.
21. No implementar el inicio de sesión hasta que se indique y exista
    la información de la base central. Diseñar la autenticación como
    un contrato que pueda incorporarse después (apartado 2.23). No
    inventar tablas, columnas ni roles.

------------------------------------------------------------------------

## 7. Historial de versiones

| Versión | Descripción | Estado |
|---|---|---|
| 0.2 | Especificación funcional inicial: flujo de cinco fases, Excel, PDF, correo, logs e interfaz. | Borrador anterior |
| 0.3 | Incorporación de MVVM, arquitectura por capas sencilla, POO, SOLID pragmático, límite de 400 líneas, SQLite, DPAPI, lotes, reanudación, historial y organización de scripts SQL. | Borrador anterior |
| 0.4 | Seguimiento modal con dos barras, métricas, procesamiento progresivo por jubilado y edición segura de credenciales. | Borrador anterior |
| 0.5 | Propuesta de configuración externa con archivo `.env`. Reemplazada en la versión 0.6. | Borrador anterior |
| 0.6 | Se descarta el `.env`: la configuración (correo, puerto, seguridad, rutas) se edita desde la pantalla de Configuración y se guarda en SQLite, con la contraseña cifrada con DPAPI. Se especifica la carpeta local `Salida/` para el Excel final. Se reordena y renumera la sección 2 (el procesamiento progresivo pasa a 2.16 y el flujo de fases queda continuo). No se elimina contenido de la versión 0.4. | Borrador anterior |
| 0.7 | Acceso a datos con EF Core, sin SQL en texto en el código (apartado 2.7). Proxy configurable con interruptor. Logo entregado en la raíz del proyecto y movido a `Assets/`. Inicio de sesión contra una base central de SQL Server como etapa final (apartado 2.23). Excepción del límite de 400 líneas para código autogenerado. | Borrador anterior |
| 0.8 | Anexo A: nombre y columnas del archivo consolidado y plazo mensual del 1 al 5. Referencias en la ruta 1, la fase 1, la fase 2, negocio y pendientes. | Borrador anterior |
| 0.9 | Anexo B: nombre y 12 columnas del archivo del analista que se cruza con el consolidado, y comparación entre ambos archivos. Referencias en la ruta 3, las fases 2 a 5 y los pendientes. | Borrador anterior |
| 0.10 | Aclaración del cálculo y presentación de TOTAL MENSUAL POLIZA: agrupación por asociado y póliza, suma única y combinación vertical de celdas en Excel. | Borrador anterior |
| 0.11 | La ruta 2 pasa de 16 a 13 archivos de póliza por decisión del analista. Se actualizan el resumen (apartado 1), la ruta 2 (apartado 2.12), el flujo de la fase 1 (apartado 4), los pendientes de datos y reglas de negocio (apartado 5.1) y el Anexo A. Los nombres, el contenido y la correspondencia de columnas de esos archivos siguen pendientes. | Borrador anterior |
| 0.12 | Comportamiento del guardado de Configuración (apartado 2.9.2, reglas 10 a 15): el botón Guardar arranca inactivo y se activa sólo con un cambio real, no se reescribe lo idéntico, el guardado incompleto se permite con un diálogo modal de advertencia, cada guardado sobrescribe el valor anterior, los campos se editan de a uno con un ícono de lápiz sobre un formulario en sólo lectura, y cada campo de ruta comprueba existencia y acceso con un indicador de progreso dentro del propio campo. | Borrador actualizado |
| 0.13 | Corrección del guardado de Configuración (apartado 2.9.2, reglas 16 a 19): un campo vacío no es inválido y no impide guardar — dispara el aviso del punto 12 —, un valor inválido sí bloquea, el rechazo nombra los campos que lo causan, el indicador de validación se mantiene visible un tiempo perceptible y la edición no atrapa el foco. Corrige la versión 0.12, donde un obligatorio vacío bloqueaba el guardado en silencio. | Borrador actualizado |
| 0.14 | Bitácoras legibles y útiles (apartado 2.17): se escriben en español, con el nivel nombrado en español; no se registra el ruido técnico de las librerías de infraestructura —sentencias SQL, conexiones de base de datos, ciclo de vida del host—; cada proceso deja su entrada con su resultado, incluidos el arranque con la versión y el rechazo de un guardado con su motivo y sus campos. | Borrador actualizado |
| 0.15 | Insumos y resultados en SharePoint (apartado 2.12 y Anexo G). Se descarta el servidor de archivos y se descarta usar el enlace compartido con token, porque ese token es un permiso de la cuenta de una persona y vence. La aplicación accede con un registro de aplicación de Entra ID, autenticación solo aplicación con certificado y el permiso mínimo `Sites.Selected` sobre un único sitio. Se agregan los campos de SharePoint en Configuración (apartado 2.9), el apartado 2.10.3 para el certificado y el apartado 5.9 para los pendientes con TI. Las rutas 1 a 4 pasan a ser carpetas del sitio; la ruta 2 se organiza en subcarpetas por tipo de póliza y la ruta 4 recibe también el informe de la fase 5, que deja de tener a `Salida/` como destino final. Se actualizan validaciones (2.13), conexiones (2.14), concurrencia (2.15), la interfaz (2.19), las cinco fases, la sección 4 y los anexos A, B, D y E. **No se implementa nada por esta versión:** define el comportamiento esperado y espera orden explícita. No se modifica ninguna decisión de la versión 0.14 sobre el correo. Además, se fija SHA-256 como único algoritmo de huella de insumos (Anexo F.4), se prohíben MD5 y SHA-1 en esa función, y se define el almacenamiento de contraseñas de usuario (apartado 2.23.5) con derivación lenta (Argon2id o PBKDF2-HMAC-SHA256 con 600.000 iteraciones como mínimo), sal por usuario y prohibición de hash rápido y de cifrado reversible. | Borrador actualizado |
| 0.16 | Alcance de la versión 1.0.0 (apartados 1.1 y 1.2): la aplicación deja de armar el consolidado y pasa a leer dos insumos, el Consolidado 1 y el Consolidado 2, para completar en el segundo las columnas CUOTA MENSUAL y TOTAL MENSUAL POLIZA de las filas de póliza. Se reescriben la fase 1 (solo lectura y validación) y la fase 2 (cruce por cédula y póliza, asignación por orden, total calculado y celda combinada) y se elimina la ruta 2 de los archivos de pólizas. La configuración pasa a tener ruta y hoja por insumo, elegida de un desplegable. El correo y la carpeta de salida son opcionales: el botón INICIAR ya no se bloquea por su falta (Anexo D redefinido) y el proceso informa hasta dónde llegó (apartado 2.24). Se agregan la pausa por archivo bloqueado con reanudación desde el punto exacto, la barra de alerta permanente, el cronómetro por fase y la verificación posterior a la escritura. Se alinean los anexos A y B con las cabeceras reales de los archivos, se amplía el anexo C con la precisión exacta, la combinación sin descombinar y el caso de grupo con menos filas, y se agrega el anexo H con el algoritmo de lectura, cruce y escritura. Los pendientes sobre los archivos de pólizas quedan postergados (apartado 5.1). | Borrador actualizado |
| 0.17 | Escritura por grupo y corrida completa (apartado 3, fase 2): un grupo con incongruencia se deja sin modificar y la corrida continúa; se agrega la regla de la celda en cero para filas de póliza; se documenta `inconsistencias.log` como tercer destino. No se agrega una tabla de pólizas en Configuración: el alcance lo define la hoja del mes. | Borrador actualizado |
| 0.18 | Indicador de fases en anillo segmentado (apartado 2.25, nuevo): el avance de cada fase deja de ser una barra y pasa a ser un anillo con una parte por subproceso principal y el porcentaje en el centro, con una rampa de color de gris a verde oscuro. Se enumeran los 25 subprocesos de las cinco fases —5 en la fase 1, 8 en la fase 2, 5 en la fase 3, 4 en la fase 4 y 3 en la fase 5— como fuente de verdad de la división, se retira la barra de progreso por fase (apartado 2.18) y se cierra el pendiente de la barra de progreso general (apartado 2.16) con la misma regla de tres aplicada sobre los 25 subprocesos de la corrida. Queda escrito que las fases 3, 4 y 5 y tres subprocesos de las fases 1 y 2 todavía no están construidos, y que por eso su anillo no llega al 100 %. La versión 0.17 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.17.md`. Se agrega la ruleta de pasos debajo de cada anillo (apartado 2.25.5), sincronizada con el llenado, y se corrige el flujo de la fase 2: se retira la espera por llenado manual, porque el sistema arranca con los dos insumos ya llenos. | Borrador actualizado |
| 0.19 | Cierre del indicador y del camino de escritura. **Se agregan dos requisitos que el código ya exigía y el documento no decía**: cada corrida abre **un lote, y uno solo**, con la huella de los dos insumos, y cada fase deja sus horas, su estado y su motivo de fallo sin reabrir una fila cerrada (apartado 3); y el nombre del paso en foco se lee **completo**, partido en dos líneas y nunca recortado. **Después, en la misma versión y antes de que nadie la usara, el analista miró la ruleta funcionando y la descartó**: mostraba el paso en curso y dos vecinos, así que no decía cuántos pasos tiene la fase, cómo se llaman ni cuáles faltan. La ruleta se retira con su control y sus pruebas, y en su lugar va una **tarjeta con el detalle de la fase**, una fila por subproceso con nombre completo, barra y porcentaje (apartado 2.25.5). Quedan además fijados acá: el total del grupo como fórmula cuando el grupo se escribe (fase 2), la validación del paquete escrito antes de reemplazar (Anexo H.5.6) y el diámetro de 56 px con separación de un sexto y piso de 3 px (apartado 2.25.2). La 0.18 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.18.md`; el borrador intermedio de esta versión, que llevó el número 0.20 unas horas antes de la tarjeta, vive en el commit `e25c68b` y en el `0e24666`. | Borrador actualizado |
| 0.20 | **Acciones y marcas de la interfaz** (apartado 2.26, nuevo): el botón principal de Ejecución es uno solo, redondo, arriba y con cuatro estados de color e ícono; la pausa sólo se atiende entre pasos y nunca dentro de la escritura; un lote a medias no lo pinta de amarillo ni lo deja inerte. En Configuración aparecen **Cancelar** para descartar todo lo editado releyendo lo guardado, el **asterisco rojo** en las tarjetas obligatorias derivado de la misma declaración que la compuerta, y el **halo verde tenue** en las tarjetas completas. Los tres paneles de log llevan barra vertical y horizontal siempre visibles. Se retira la **tabla de avance por fase**, que repetía el anillo con otro número, y queda escrito que con un lote cargado el detalle se deriva del estado guardado. La 0.19 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.19.md`. | Borrador actualizado |
| 0.21 | **El PDF de la fase 3** (apartado 3): el concepto sin póliza lleva su texto en la columna `# PÓLIZA` y los conceptos repetidos se agrupan con la misma regla que las pólizas. | Congelada |
| 0.22 | **Cancelar una corrida** (apartado 2.27, nuevo): modal de confirmación, estado `CANCELADO_POR_ANALISTA` distinto de `CANCELADO`, cancelación atendida entre pasos y lote descartado. | Congelada |
| 0.23 | **Cada paso se autoriza con el botón** (apartado 2.28, nuevo): «Iniciar proceso» hace las fases 1 y 2 solas; PDFs, correos y reporte piden permiso; ninguna fase avanza si la anterior no terminó; cancelar mueve los PDFs a descartados y devuelve la PLANILLA a como estaba. | Congelada |
| 0.24 | **Lo construido y lo que cambió al construirlo**: la fase 3 completa con un PDF cifrado por jubilado; la cancelación que restaura la PLANILLA a su ruta y nombre originales desde el respaldo exacto de esa corrida; `DESCARTADO` en el registro del jubilado; la carpeta de PDFs descartados en Configuración; el lote que se cierra `COMPLETADO` al terminar la fase 3; y la detección de la corrida interrumpida que ya no deja el play muerto. Las fases 4 y 5 quedan fuera de alcance. | Borrador actualizado |
| 0.25 | **El avance que no se borra y los avisos antes de arrancar** (apartado 2.24): los anillos y sus tooltips conservan el avance de cada fase al terminar la corrida; si la BASE o la PLANILLA están abiertas el play no se habilita y la alerta nombra cuál cerrar; y si la PLANILLA llega con valores ya escritos en las celdas de las pólizas, la aplicación avisa antes de empezar que tienen que estar vacías porque no reemplaza lo establecido. | Borrador actualizado |
| 0.26 | **Las bitácoras dicen la verdad y la pantalla no muestra trazas** (apartado 2.29, nuevo): se retira la sección de registros que estaba debajo de los anillos en Ejecución; la bitácora de ejecución registra cada paso con hora, las acciones del analista (inició, reanudó, canceló, descartó) y el motivo concreto cuando algo no se pudo hacer, nombrando archivo o fila; la bitácora de errores registra las excepciones con tipo, mensaje y origen, sin secretos. | Borrador actualizado |
| 0.27 | **La tarjeta del detalle y el anillo muestran el mismo avance** (apartado 2.25): la tarjeta de subprocesos se sincroniza con el anillo en el mismo instante, la fila del subproceso en curso se ve en curso y dice cuál es, el subproceso sigue siendo atómico y una fase instantánea se llena de golpe porque es su velocidad real. | Borrador actualizado |
| 0.28 | **El detalle se abre desde toda la fase y las divisiones se ven siempre** (apartado 2.25): la tarjeta se abre al pasar el puntero sobre la fase completa y al pulsarla, con medio segundo de retardo; las divisiones del anillo se distinguen con el máximo de ocho subprocesos; y el anillo crece dentro de su columna sin romper la fila de cinco. | Borrador actualizado |
| 0.29 | **Las bitácoras se leen por color y se pueden vaciar de a una** (apartado 2.29): cada bitácora muestra sólo lo suyo; las advertencias en ámbar y los errores en rojo, y todas las inconsistencias en ámbar; todos los pasos de la corrida quedan en la bitácora de ejecución con su hora; cada bitácora tiene su botón de borrar, el vaciado pasa por el escritor de la aplicación y lo borrado no vuelve al reabrir. Apartado 2.27: los dos botones del modal de cancelación dicen «Sí, descartar el lote» y «No, dejarlo». | Borrador actualizado |
| 0.30 | **Las bitácoras en español, más altas, con vaciado que avisa** (apartado 2.29): los tres archivos se llaman `ejecucion.log`, `errores.log` e `inconsistencias.log` y los días anteriores conservan su nombre; cada panel tiene alto suficiente para leer con el desplazamiento interno intacto; toda inconsistencia detectada deja su línea, y si no queda es defecto; y vaciar una bitácora pide confirmación diciendo cuántas líneas se pierden. | Borrador actualizado |
| 0.32 | **Sin SharePoint: la 1.0.0 trabaja local** (apartado 2.12 reescrito; se retiran 2.10.3, 5.9 y el Anexo G): TI no entregó el Tenant ID ni el Client ID del registro de aplicación, así que la 1.0.0 trabaja con rutas locales en el equipo del analista y SharePoint queda fuera del producto. Se quitan las filas de SharePoint de 2.9.1, la tarjeta de Configuración (2.19), las menciones de 1.1, 1.2, 2.1, 2.6, 2.7, 2.9, 2.9.2 r13/r15, 2.14, 4, 5.1, 5.5, 5.7, Anexo A.1, Anexo E.3/E.5; la 0.31 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.31.md`. | Borrador actualizado |
| 0.31 | **El envío de correos por Edge y Outlook web** (apartado 2.30, nuevo; 2.9.3, nuevo; 2.10, 2.27, 2.28, 2.29, 3 Fase 4 y 5.2 actualizados): el banco no habilitó SMTP y el envío usa Microsoft Edge con un perfil persistente; Playwright completa usuario y contraseña y envía cada correo con su PDF; la base guarda el estado de la sesión (Activa o Caducada); la verificación en dos pasos se completa en Edge y nunca pasa por la aplicación; tras dos intentos fallidos de ingreso se detiene el envío y el lote queda reanudable; un fallo individual no frena la tanda; la pantalla muestra la lista de destinatarios y el contador de enviados. Configuración gana la tarjeta «Correo y credenciales» con vacío permitido, leyenda «Para enviar correos, debe configurar un correo», eliminar que marca inactivo en la base y un solo correo activo; se retiran servidor, puerto, seguridad y remitente. Se agrega «Detener aquí», la parada que no borra nada; la 0.30 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.30.md`. | Borrador actualizado |
| 0.33 | **Conexiones y correo: el log sigue al último registro y dice qué correo se prueba; la contraseña guardada se ve enmascarada con su ojo; el ingreso elige «Usar otra cuenta»** (apartados 2.14, 2.9.3 r6 y 2.30 r16): el mini-log de Conexiones baja solo hasta el último registro cada vez que se agrega o reemplaza uno; las líneas del chequeo del correo dicen la cuenta que se está probando (nunca la contraseña); el campo Contraseña de Configuración abre con la contraseña guardada enmascarada y su botón de ojo; y cuando Microsoft muestra la selección de cuenta, la aplicación pulsa «Usar otra cuenta» y continúa el ingreso con la cuenta y la contraseña guardadas. | Vigente |
| 0.34 | **Copia (CC) en el correo** (apartados 2.9.3 r7 y 2.30 r17): la tarjeta Correo y credenciales gana el campo Copia (CC), con una o varias direcciones separadas por `;` o `,` (vacío permitido); todos los correos de la fase 4 las escriben en el campo Cc de Outlook web como copia visible; si no se puede poner la copia, el envío de ese destinatario falla y no sale sin ella. | Vigente |
| 0.35 | **Salida y descartes por año y mes** (apartados 2.28 r9 y r15, 2.12.1, 3 Fase 2 paso 4 y Fase 3 paso 4): los PDFs se guardan en `<carpeta de salida>\<AÑO>\<MM>\` y el título del PDF usa ese período; los respaldos del libro van en `Respaldo\<AÑO>\<MM>\` conservando su nombre y formato; al cancelar y deshacer, sólo los PDFs de esa corrida se mueven a la carpeta de descartados en `<AÑO>\<MM>\`, enumerando `MM (1)`, `MM (2)`… si ya existe; año y mes salen de la pestaña de la PLANILLA. | Vigente |
| 0.36 | **Un solo botón para todo el proceso y la fase 3 completada con jubilados sin documento** (apartados 2.26, 2.28 r1-r4 y 3 Fase 3): el play único hace la corrida (fases 1 a 3) y, con la fase 3 COMPLETADA y el lote esperando envío, el mismo play —con leyenda y nombre accesible «Enviar correos»— ejecuta la fase 4; se retira el botón «Enviar correos» aparte; si falta correo activo o no hay destinatarios enviables el play queda inactivo con su leyenda. La fase 3 queda COMPLETADA cuando se generaron todos los PDFs posibles aunque queden jubilados sin documento (con el aviso); Fallida sólo si falla la generación/escritura de los posibles o la lectura. | Vigente |
| 0.37 | **La sección Historial** (apartado 2.31, nuevo; 2.19 actualizado): tabla de lotes del más reciente al más antiguo (código, fecha, estado, correos y PDFs), búsqueda por código de lote o correo de una persona, y detalle expandible por lote con el resumen y el listado de personas con el estado de su correo y su motivo; sección de sólo lectura. | Vigente |
| 0.38 | **Cierre del proceso y reintento** (apartados 2.24, 2.27 r2 y r5, 2.28 r2, 2.30 r18 y 2.31): el play reintenta los correos `FALLIDO` («Reintentar envíos fallidos», sin reenviar `ENVIADO` ni tocar omitidos); «Detener aquí» deja el lote `TERMINADO_POR_ANALISTA` («Terminado por el analista») y «Cancelar y deshacer» `CANCELADO_POR_ANALISTA`, ambos disponibles también al terminar; los chequeos previos (archivo abierto, celdas llenas) se re-evalúan solos al cambiar los archivos; los anillos y contadores vuelven a 0 al terminar o cancelar (reemplaza la regla de la 0.25); y si el envío no encuentra un botón o campo del redactor, `errores.log` deja URL, título y etiquetas visibles para ajustar los selectores. | Congelada |
| 0.39 | **Correcciones tras probar el cierre** (apartados 2.24, 2.27 r6, 2.30 r18-r20): los anillos, porcentajes y contadores conservan el avance al completar las fases 1-3 y la fase 4 en `COMPLETADO`; sólo «Cancelar y deshacer» y «Detener aquí» (en curso o lote cargado, con éxito o fallo) los reinician a 0, y una corrida nueva parte de cero (reemplaza la regla de la 0.38); los modales de parada muestran siempre los botones de confirmar y negar con el mensaje desplazable y acotado al área de trabajo; el correo adjunta el PDF por el control correcto y espera verlo antes de Enviar, escribe el cuerpo en párrafos, confirma el destinatario, exige Enviar habilitado y, si tras Enviar el compositor no cierra, no pulsa Descartar y recupera la bandeja; `errores.log` deja URL, título y etiquetas visibles (regla 2.30 r18) sin contenido del correo. La 0.38 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.38.md`. | Congelada |
| 0.40 | **Correos en segundo plano y cierre de defectos del envío** (apartados 2.24, 2.27 r6, 2.30 r21-r23 y 2.31): los anillos de fases `COMPLETADA` se ven llenos al cargar o reintentar un lote; el envío de correos y la validación periódica de la conexión corren en headless (sin ventana ni foco; visible solo para login/2FA del envío, y la validación no espera 2FA); el destinatario se confirma por chip visible real, campo vacío por valor real o Enviar habilitado, sin dejar abierto el desplegable de sugerencias; la bandeja usa `https://outlook.cloud.microsoft/mail/` y Enviar se reintenta si desaparece un instante; los diálogos «Discard message» y «Please wait to send» se confirman con OK/Aceptar exacto visible; los botones de los modales de parada tienen colores explícitos y son visibles en tema oscuro; y la pantalla de Ejecución deja de mostrar el listado «Envío de correos», cuyo seguimiento queda solo en Historial. La 0.39 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.39.md`. | Congelada |
| 0.41 | **PDFs con el nombre del cliente y carpeta por lote** (apartados 2.11, 2.12.2, 2.28 r9 y fase 3): cada PDF se llama con el nombre completo del jubilado de la planilla, con el nombre saneado para Windows y un contador (` (2)`, ` (3)`…) si dos personas comparten nombre; la contraseña del PDF sigue siendo la cédula; los PDFs generados se guardan en `carpeta de salida\<AÑO>\<MM>\<código del lote>\` y los descartados en `Descartados\<AÑO>\<MM>\<código del lote>\`; y el documento deja un margen vertical de unos siete milímetros entre el logo y la tabla de identificación. La 0.40 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.40.md`. | Congelada |
| 0.42 | **Reintento de inciertos, validación del correo y aviso del segundo intento** (apartados 2.30 r24-r26 y fase 4): el play «Reintentar envíos fallidos» reenvía también los `INCIERTO`, con la leyenda bajo el play que avisa que esos correos pudieron salir y podrían llegar duplicados; un correo del destinatario vacío o mal formado queda **omitido con su motivo**, sin intentar el envío y sin contar como fallo; y tras el segundo intento fallido aparece bajo el play la leyenda que pregunta si se termina conservando los cambios o se cancela, con las salidas que ya existen («Detener aquí» y «Cancelar y deshacer»). La 0.41 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.41.md`. | Congelada |
| 0.43 | **Anillos reales, play de la Fase 5 e informe de notificaciones** (apartados 2.25 y Fase 5): al reabrir un lote, una fase persistida como fallida **cuya fase siguiente ya corrió** se muestra **llena** (no en 0); cada anillo muestra el porcentaje con su símbolo «%»; la comprobación previa de celdas llenas de la PLANILLA **no bloquea** a un lote ya avanzado (esas celdas las llena la Fase 2); y se construye la **Fase 5**, que escribe en la carpeta de salida `Informe de notificaciones <código del lote>.xlsx` con dos tablas (Notificados: cédula, nombre, correo y fecha de envío; No notificados: cédula, nombre, correo, estado y motivo), cerrando el proceso. La 0.42 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.42.md`. | Congelada |
| 0.44 | **Métricas parejas y con las cuentas cuadradas, e Historial y reportes** (apartados 2.22 y 2.31): todas las tarjetas de Métricas se dibujan con el mismo ancho y el mismo alto, con el detalle que no cabe debajo y desplegable; los lotes se cuentan por su estado real (los terminados por el analista y los listos para reanudar en su propia línea, de modo que las líneas suman el total); la tarjeta de envíos separa «sin correo» de «pendientes de enviar» y la de PDFs separa «descartados» de «pendientes»; y al refrescar no se consulta lote por lote. La sección **Historial** pasa a llamarse **«Historial y reportes»**: en la fila de cada lote hay un botón con ícono de Excel y flecha («Descargar reporte del lote <código>») que genera el informe de la Fase 5 en la carpeta del lote y abre esa carpeta, y un «Cancelar lote» para los lotes con la corrida abierta, que los cierra como `CANCELADO_POR_ANALISTA` sin borrar nada. La 0.43 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.43.md`. | Congelada |
| 0.45 | **Métricas con indicadores que dicen algo** (apartado 2.22): cada lote se clasifica en **éxito total**, **éxito parcial**, **fracaso** y **detenido o descartado por el analista**, y el indicador «Éxito de los procesos» muestra el porcentaje con numerador y denominador; «Fallos por causa» agrupa los fallos por motivo (falta de correo, falta de PDF, adjunto, destinatario, asunto, Enviar, sesión caída y otros); «Tiempo medio por fase» muestra el promedio de cada fase y cuántas corridas la ejecutaron; los indicadores se pueden filtrar **por periodo** además de por lote; y el detalle desplegable pertenece a su tarjeta, lleva su título y cada línea está redactada en palabras. La 0.44 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.44.md`. | Congelada |
| 0.46 | **La última corrida a la vista, el informe con sus fases y un tablero de Métricas legible** (apartados 2.24, 2.22 y Fase 5): los anillos **se reinician al terminar cualquier corrida** (completa con informe, cancelada, detenida o cancelada y deshecha) y al abrir la aplicación sin corrida en marcha quedan los cinco en cero de forma uniforme, nunca unos llenos y otros en cero; el lote que se muestra nunca es el lote actual (el play arranca uno nuevo); el informe de notificaciones lista **siempre las cinco fases** con su estado y el motivo de las omitidas, venga de Ejecución o del Historial; y el tablero de Métricas se queda **sin botones «Ver detalle»**, con el detalle desplegable **dentro de la tarjeta mediante una flecha** que cambia al abrirse y hace crecer la tarjeta, con **títulos autoexplicativos** y a la vista los éxitos totales, éxitos parciales, fracasos, cancelados y detenidos o descartados por el analista, el total de correos enviados y los PDFs generados; la tarjeta «Comparación entre periodos» **se elimina**. La 0.45 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.45.md`. | Congelada |
| 0.47 | **Informe con dos hojas, anillo de la Fase 5 visible y botón «Nueva ejecución»** (apartados 2.24, 2.30 y Fase 5): el informe de notificaciones tiene **exactamente dos hojas** («Notificados» y «No notificados») y **la hoja de fases se elimina**; el anillo de la Fase 5 **llega al 100 % antes** de que el ciclo termine y los anillos se reinicien; y terminada la corrida el botón de juego queda **azul** con el rótulo «Nueva ejecución», que al pulsarse **vuelve a validar la PLANILLA** y pasa a **verde** si el archivo está limpio, o queda **inactivo** con el mensaje de que el archivo está lleno y que por favor lo limpie, sin borrar ni modificar nada. La 0.46 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.46.md`. | Congelada |
| 0.48 | **Los datos de las tablas del Historial y reportes se pueden copiar** (apartado 2.31): el texto de las celdas de datos del lote y de cada persona es **seleccionable** y se copia con `Ctrl+C`, para que el analista lo pegue en Excel y lo busque; los encabezados no se copian y la sección sigue siendo de sólo lectura. La 0.47 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.47.md`. | Congelada |
| 0.49 | **Copiar de verdad en el Historial y carga perezosa** (apartado 2.31): el menú contextual con **«Copiar»** y **«Copiar fila»** (tabuladores) sobre cualquier celda de datos, el **doble clic** para la palabra, el **triple clic** para todo el texto de la celda y `Ctrl+C` que **sí deja el dato en el portapapeles**, con aviso honesto si otra aplicación lo tiene tomado; el refresco de dos segundos **reutiliza las filas** y conserva la selección y el foco; y la **tabla de personas se carga sólo del lote abierto**, con los contadores de la página calculados en la base de datos. La 0.48 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.48.md`. | Congelada |
| 0.50 | **Sin inicio de sesión en esta versión y con la versión a la vista** (apartado del menú lateral): la entrada «Inicio de sesión» se retira del menú lateral (la vista y su lógica se conservan en el código por si más adelante se activan) y en ese mismo lugar, al pie del menú a la izquierda, se muestra **«Versión 0.1.0»**, leída del ensamblado. La 0.49 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.49.md`. | Congelada |
| 0.51 | **Una sola carpeta por ejecución** (apartado de carpetas de archivos): los archivos de cada lote se guardan con la estructura año/mes en letras/día/lote —hoy en las subcarpetas `PDFs`, `Respaldo`, `Logs` y `Descartados` de la raíz de salida—, con el año, el mes y el día de la **fecha de inicio de la ejecución** (antes la carpeta se calculaba al escribir el archivo y un mismo lote quedaba repartido entre dos meses); el mes se escribe con su nombre en español en mayúsculas y el día sin ceros; el código del lote queda como `LOT-` más su número consecutivo de tres dígitos (por ejemplo `LOT-048`), sin año ni mes, para que la etiqueta del lote no se confunda con el periodo ni con la fecha de ejecución, y, como el código no lleva el periodo, el periodo sigue visible en el Historial, el informe y el PDF; los descartados usan la misma estructura en `Descartados\` dentro de la raíz de salida; y los archivos ya existentes no se mueven. La 0.50 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.50.md`. | Congelada |
| 0.52 | **La Fase 5 arranca sola al terminar el envío** (apartados de envío y Fase 5): al terminar el envío de correos se hace el **segundo intento** automático de los `FALLIDO` e `INCIERTO` (los inciertos incluidos, con el riesgo de duplicado que el analista acepta) y **después se genera el informe** del lote, sin que el analista pulse nada; lo que no se pudo enviar tras ese segundo intento se reporta como **«no se pudo enviar después del segundo intento»**, con su motivo, **en la bitácora** (sin direcciones, asuntos ni cuerpos) y **en la hoja «No notificados»** del reporte; el **reintento manual** se conserva en un botón propio con flecha circular debajo del play (tercer intento) y regenera el informe; los **pasos de la fase** dicen la verdad y se ven en vivo (con el paso en curso junto al indicador) y el anillo llega al 100 % antes del reinicio; y al volver a Ejecución el estado del lote recién terminado no desaparece. La 0.51 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.51.md`. | Congelada |
| 0.53 | **La sesión de Outlook es la del correo configurado** (apartado de conexión y envío): la app lee con qué cuenta está iniciada la sesión de su propio perfil y, si no es la cuenta configurada, la descarta y vuelve a entrar con la configurada (contraseña y verificación en dos pasos si hace falta); además, antes de enviar comprueba el «De» del mensaje compuesto y no envía si no es la cuenta configurada; y «Comprobar conexión» nombra la cuenta con la que la sesión responde, de modo que ya no puede engañar. La 0.52 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.52.md`. | Congelada |
| 0.54 | **Insumos cruzados: no se deja empezar** (apartado de chequeos previos al iniciar): si el Consolidado 1 y el Consolidado 2 apuntan al mismo archivo y a la misma hoja, o si la hoja del Consolidado 1 no trae ningún importe en `CUOTA MENSUAL`, el botón de juego **queda deshabilitado** y una **leyenda amarilla** explica con claridad qué se puso mal (archivo, hoja y columna) y que se corrige en **Configuración → Insumos**; con las rutas correctas no hay leyenda. La 0.53 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.53.md`. | Congelada |
| 0.55 | **El estado de Ejecución se recarga y la corrida interrumpida no crea lotes nuevos** (apartados de estado de la corrida y de chequeos previos): al terminar una corrida la pantalla vuelve a leer el lote, su estado y la hora, y los anillos vuelven a 0 si el lote ya no está activo; una ejecución que quedó «en ejecución» sin proceso vivo muestra el aviso de corrida interrumpida y **deshabilita el botón de juego** en vez de crear un lote nuevo por pulsación; y el cruce de rutas se avisa **aunque el archivo esté abierto en Excel**, porque comparar archivo y hoja no requiere leerlo. La 0.54 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.54.md`. | Congelada |
| 0.56 | **Cada archivo en su carpeta** (apartado de carpetas y archivos): la copia de respaldo del Excel de insumos va en la subcarpeta `Respaldo` de la raíz de salida (`Respaldos <CÓDIGO DEL LOTE>.xlsx`) y cada lote restaura el suyo; los PDF en `PDFs`, los descartados en `Descartados` y la bitácora en `Logs` (oculta), todos con la estructura año/mes en letras/día; el **informe de notificaciones deja de ir en la carpeta del lote** y se guarda en una **carpeta que el analista indica en Configuración** (con la misma estructura), ruta que **se valida** y que, si falta, impide generar el informe con un aviso claro; y el botón «descargar reporte» del Historial queda **inactivo hasta que el informe exista**, sin generarlo bajo demanda. La 0.55 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.55.md`. | Congelada |
| 0.57 | **La bitácora con la misma estructura de carpetas, su ruta a la vista y los logs de cualquier día** (apartados de bitácora y de la pantalla de Logs): los logs se guardan en `<raíz de salida>\Logs\<AAAA>\<MES EN LETRAS>\<DÍA>\` (por día, **sin** carpeta de lote), en la subcarpeta `Logs` **oculta** que el sistema crea dentro de la raíz de salida (junto a `PDFs`, `Respaldo` y `Descartados`), con sus respaldos en `<raíz de salida>\Logs\Respaldos\…`; su ruta aparece en Configuración como **dato de solo lectura** para poder copiarla; y la pantalla de Logs deja **elegir el día** (cargando los logs de ese día, o diciendo que no hay logs para cargar) con un **botón azul «Volver a los logs de hoy»**; y la bitácora **tiene respaldo** (copia antes de vaciar, con la hora en el nombre y constancia en el log de a qué hora se pidió el borrado). La 0.56 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.56.md`. | Congelada |
| 0.58 | **Los anillos y el progreso general se quedan llenos al terminar la corrida** (apartado del estado de la corrida): al terminar, los cinco anillos quedan con el color de cada fase y el progreso general marca «100 % de la corrida», y la pantalla sigue mostrando el resultado de esa ejecución (lote, estado, fases completadas) hasta que el analista **empieza otra corrida** o cancela y deshace; antes (regla S131 de las versiones 0.45/0.46) el tablero se reiniciaba solo a cero al terminar. La 0.57 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.57.md`. | Congelada |
| 0.59 | **Una carpeta raíz con las cuatro carpetas de salida dentro** (apartado de carpetas): la carpeta de salida configurada es la raíz y dentro se crean `PDFs\` (con sus `Descartados\` para los PDF descartados), `Respaldo\`, `Reportes\` (sin `Descartados\`: un informe sólo existe si el proceso terminó) y `Logs\` (oculta, con sus `Descartados\` para las copias de los logs vaciados), cada una con la estructura año/mes en letras/día; la ruta de reportes es **opcional** (si no se configura, el informe se genera en `Reportes\`) y la app avisa cuando la ruta configurada termina en `PDFs` (la raíz debe ser la carpeta que la contiene). La 0.58 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.58.md`. | Congelada |
| 0.60 | **Los informes van siempre en una subcarpeta «Reportes» y el respaldo conserva el nombre del archivo original** (apartado de carpetas, §2.9.1 y Fase 5): la aplicación crea **siempre** la subcarpeta `Reportes` dentro de la carpeta donde se guardan los informes —campo vacío ⇒ la raíz de salida; campo con valor X ⇒ `X\Reportes\`; si X ya termina en `Reportes`, no se duplica—, y el botón de descarga del Historial busca el informe con esa misma regla con la que la Fase 5 lo escribe; el campo se llama «Carpeta donde se guardan los reportes» con la ayuda nueva; y el respaldo del Excel de insumos se llama como el archivo original con el código del lote al final (`BD JUBILADOS-correo-mio LOT-048.xlsx`), sin una hora propia, con el contador ` (2)` después del código si coincide, y deja de existir el nombre `Respaldos <CÓDIGO>.xlsx`. La 0.59 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.59.md`. | Congelada |
| 0.61 | **La sesión de Outlook corresponde a la cuenta registrada** (apartado de conexión y envío, §2.14 y §2.30 r27-r31): la app registra en su configuración local (clave `Outlook.SessionAccount`, en blanco hasta el primer ingreso) la cuenta con la que inició sesión en su perfil propio de Edge; al comprobar la sesión, si no hay cuenta registrada o la registrada no es la configurada, descarta la sesión guardada (cookies y almacenamiento del sitio; nunca el perfil completo ni el Edge personal) y vuelve a entrar con la cuenta configurada (contraseña y verificación en dos pasos; en el envío la ventana visible y sin tope; en la comprobación periódica en segundo plano, sin esperar 2FA), y registra la cuenta tras cada ingreso con éxito; la tarjeta del correo de Conexiones gana el **aviso ámbar** al cambiar el correo («la sesión de Outlook es de otra cuenta…» + la honestidad de que sin reingreso no se puede garantizar el remitente) y el botón **«Iniciar sesión de nuevo con la cuenta configurada»**, la misma vía del reingreso automático; «Comprobar conexión» nombra la cuenta registrada y nunca supones la configurada; queda escrito que **no se usa incógnito** (la sesión no se conserva y habría que autenticarse en cada corrida) y que, mientras la sesión no se entre con el correo configurado, la app **no puede garantizar el remitente**; y el diagnóstico de los marcadores de la cuenta queda como **apoyo** (formas enmascaradas con «usuario@dominio», jamás una dirección completa). La 0.60 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.60.md`. | Congelada |
| 0.62 | **Ventanas huérfanas del perfil de Edge, motivo real del fallo en la tarjeta y comprobación que siempre termina** (apartados 2.14 y 2.30 r32-r35): antes de cada apertura de Edge —comprobación, reingreso e inicio de la tanda de envío— la aplicación cierra las ventanas de Edge huérfanas de una corrida anterior que usen el perfil propio (la línea de comandos debe declarar el perfil completo en su `user-data-dir`; jamás el Edge personal ni una ruta parecida; primero cierre suave, luego forzado), porque Chromium no admite dos instancias sobre la misma carpeta y una ventana viva mataba el lanzamiento al instante («no se pudo comprobar la sesión en Edge» en 11 ms); cuando Edge no se pudo abrir, el mini-log de la tarjeta muestra el **motivo real** —«Hay otra ventana de Edge usando el perfil de la aplicación.», «No se encontró Edge en este equipo.» o «El perfil de Edge no se pudo abrir.»— sin rutas del usuario, sin correos ni detalle técnico largo, con el motivo de siempre como respaldo y el detalle técnico completo en `errores.log` sin secretos; la comprobación **siempre termina** (éxito, fallo o cancelación) y el botón de reingreso vuelve a habilitarse, con el reingreso esperando su turno del perfil con tope y el motivo «El reingreso no empezó…» cuando el perfil sigue ocupado; y el reingreso que no puede abrir Edge deja su motivo en el mini-log y en la bitácora. La 0.61 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.61.md`. | Congelada |
| 0.63 | **El primer arranque del perfil de Edge se resuelve solo** (apartado 2.30 r36-r39): antes de cada apertura de Edge la aplicación prepara su perfil propio si todavía no está inicializado —`Default/Preferences` con las banderas de primera ejecución ya vistas (`exit_type=Normal`, `exited_cleanly=true`, `has_seen_welcome_page=true`, `has_seen_welcome_page_2=true`, `import.ask=false`) y el centinela `Default/First Run`—, sólo dentro del perfil de la aplicación, sin tocar un perfil con datos (cookies, historial, preferencias), con escritura atómica, idempotente y jamás el registro de Windows ni el Edge personal (r36); si aun así Edge muestra su pantalla de bienvenida/importación, la aplicación la cierra sola pulsando el botón de no importar («No ahora»/«Not now»/«Skip»/«Omitir»/«Más tarde»/«Later» con selectores reales del DOM) y sigue, sin esperar a una persona (r37); el arranque headless que muere al instante (el exitCode 21 de la importación de bienvenida) se reabre una sola vez con ventana visible, con el aviso «Edge se abrió con su pantalla de bienvenida y la aplicación la cerró sola; continúa el ingreso con el correo configurado.» que nunca pide una acción manual, y el flujo sigue navegador vivo → descarte → ingreso, con el motivo del arranque («El perfil de Edge no se pudo abrir.») cuando el segundo intento también falla y sin bucle; la marca `Outlook.ProfileInitialized` recuerda el perfil inicializado y el camino headless de siempre no cambia (r38); y el botón «Iniciar sesión de nuevo con la cuenta configurada» queda disponible siempre que haya correo configurado, sin depender de la comprobación de conexión, deshabilitado sólo durante la operación (r39). La 0.62 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.62.md`. | Congelada |
| 0.64 | **La propiedad del navegador de Outlook** (apartado 2.30 r40): el navegador que la aplicación abre para una operación de sesión —comprobación, reingreso o envío— lo usa y lo destruye **quien lo recibe** (el flujo de la sesión lo declara con su propio `await using` al recibirlo); el método que lo abre **no lo destruye al devolverlo** —un `await using` en la apertura cerraba Edge antes de entregarlo y la comprobación fallaba con «El navegador de Outlook no está abierto.» sin que Edge se abriera a la vista, porque se abría headless y se cerraba al instante (defecto visto en producción el 23/12/2026)—; si la apertura falla, el navegador se destruye antes de propagar el fallo, para no dejar una ventana de Edge huérfana. Nada del comportamiento previsto cambia: la comprobación sigue headless, el envío sigue abriendo ventana visible para el 2FA, el reingreso sigue abriendo Edge visible y el primer arranque se sigue resolviendo solo. La **prueba de regresión** queda en la suite: el navegador entregado llega vivo a quien lo usa (la marca de «destruido» en falso al inspeccionarlo), el flujo comprobación → inspección → sesión llega a la sesión activa sin el mensaje del defecto, y un fallo de apertura deja el navegador destruido. La 0.63 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.63.md`. | Congelada |
| 0.65 | **La propiedad del navegador, blindada** (apartado 2.30 r41): la destrucción del navegador queda garantizada en **toda salida en la que todavía no tiene dueño** —el aviso de la fase «Comprobando» se publica dentro del `try` cuyo `catch` lo destruye, así que también si un suscriptor de esa fase lanza una excepción antes del primer intento de apertura no queda una ventana de Edge huérfana—; cuando la apertura falla, el **motivo real del arranque siempre gana** —un fallo al destruir el navegador nunca reemplaza a la excepción original (el «El perfil de Edge no se pudo abrir.» sigue llegando a la tarjeta y a la bitácora) y una fábrica que no entrega navegador no rompe la salida—; la **vía de recuperación del primer arranque** entrega el navegador **vivo** a quien lo recibe, igual que la apertura directa; y la suite ata el **contrato completo de propiedad**: el navegador entregado llega vivo a quien lo usa y, al terminar la operación, quedó destruido por quien lo recibió. La 0.64 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.64.md`. | Congelada |
| 0.66 | **El navegador propio no se mata a sí misma; la verificación automática con la sesión confirmada no abre Edge** (apartados 2.14, 2.9.1 y 2.30 r42-r46): la apertura de Edge cierra **primero** el contexto anterior con su cierre normal y tolera su fallo —así reabrir Edge no deja el anterior vivo (los 9-10 procesos huérfanos que la bitácora del analista mostró el 23/12/2026 a las 22:45, con el síntoma «no abre el edge»: el limpiador cerraba la ventana viva del reingreso que la propia app tenía abierta)—; el limpiador de huérfanas conserva su regla de seguridad intacta (sólo procesos con el perfil exacto en su `user-data-dir`; jamás el Edge personal) y, con la instancia viva de la app declarada, **no cierra nada y lo registra**, porque los procesos de esa instancia no se pueden identificar con certeza por fuera de Playwright; el motivo que se informa cuando el navegador no queda vivo tras un descarte es **el real** (el del arranque de Edge), no el del descarte; y la **verificación automática** con la sesión confirmada y vigente (`ACTIVA`, comprobada dentro de la ventana del intervalo configurado y con la cuenta registrada igual a la configurada) **lee el estado guardado sin abrir Edge**, mientras que con la sesión caducada o desconocida comprueba de verdad por Edge headless, y la comprobación manual y la del envío nunca usan el atajo; en Configuración, tarjeta de intervalos, llega el interruptor **«Verificar la conexión automáticamente»**, encendido por omisión (clave `Connections.AutoCheckEnabled`): apagado, la comprobación automática no ocurre y quedan la manual y la del envío. La comprobación sigue siendo headless (S102); el reingreso deja la ventana visible viva para el 2FA. La 0.65 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.65.md`. | Congelada |
| 0.67 | **La verificación nunca inicia sesión; el reingreso espera el perfil; la bienvenida de Edge se cierra tras el descarte; el diagnóstico dice qué se vio** (apartados 2.14 y 2.30 r45 y r47-r49): la comprobación del correo —la automática de cada intervalo y la manual del botón «Comprobar conexión»— **nunca inicia sesión ni abre el navegador**: sólo consulta el estado de la sesión que la base local guarda y lo informa —activa ⇒ «la sesión de Outlook está activa para la cuenta … (comprobada …)»; caducada o desconocida ⇒ «hay que ingresar de nuevo al enviar correos»—, sin abrir Edge, sin 2FA y **sin tomar el perfil de Edge de la aplicación** (con la cuenta sin registrar, la verificación de antes descartaba la sesión, volvía a entrar y tomaba el perfil: el reingreso del analista se quedaba esperando sin poder empezar, evidencia del 24/12/2026, «sigue sin abrir el navegador, se queda pegado el botón y no hace nada»); el **envío** y el **reingreso explícito** (el botón) **sí** inician sesión, y el reingreso con el perfil ocupado —por una comprobación o por un envío— **espera a que se libere** y entra, con su aviso en la bitácora mientras espera, en vez de rendirse a los 15 segundos con «El reingreso no empezó…»; tras el descarte, si la ventana quedó en la **pantalla de bienvenida de Edge** (por su DOM real: dirección, título y botones), se la **cierra sola** con el mecanismo de S169 y se **vuelve a navegar a Outlook web**; y cuando la pantalla no se reconoce, la bitácora y el mini-log de la tarjeta dicen **qué se vio** —título, sólo el dominio y el primer control reconocible, o «ninguno de los marcadores esperados»— sin correos, sin rutas del usuario y sin la contraseña. La 0.66 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.66.md`. | Congelada |
| 0.68 | **Tras el descarte se espera a que la página termine de redirigir; el atajo del host de Outlook sólo cuenta con la página cargada y la URL estable; el descarte sin pantalla de ingreso dice qué se vio** (apartados 2.14 y 2.30 r50): después de descartar la sesión y reabrir Edge, la página puede seguir en la dirección de Outlook mientras el servidor responde con la redirección hacia el ingreso, y una lectura a destiempo daba la sesión por activa —el atajo del host de S78— cuando la sesión ya estaba descartada, por lo que el reingreso terminaba con «No se pudo descartar la sesión anterior de Outlook en el perfil propio; el envío de correos se detiene.» sin decir qué había en la ventana (evidencia del analista del 24/12/2026, 03:52:27-03:52:29, bitácora de su equipo); ahora el atajo del host sólo da la sesión por activa con la página cargada (`document.readyState == "complete"`) y con la dirección estable durante una ventana de asentamiento (unos 1,5 segundos; unos 5 después de un descarte, porque la redirección puede tardar), y si la dirección deja de ser de Outlook durante el asentamiento, la pantalla de ingreso es lo que decide; y si aun así después del descarte la ventana sigue con una sesión activa, el motivo de la tarjeta —y el mini-log del reingreso— lleva el diagnóstico de lo que se vio, en el mismo formato corto y seguro de la regla 49 («Se vio: título «Bandeja de entrada», sitio outlook.cloud.microsoft, ninguno de los marcadores esperados.»). La 0.67 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.67.md`. | Congelada |
| 0.69 | **Descartar la sesión borra el perfil propio de la aplicación; las cookies no bastan porque el perfil firmado de Edge vuelve a entrar solo por SSO** (apartados 2.14 y 2.30 r51): tras el descarte (cookies y almacenamiento del sitio), Edge reabría directo en el buzón de la otra cuenta —el título decía «Email - … - Outlook» en `outlook.cloud.microsoft/mail/`, con sesión activa— y el reingreso terminaba con «No se pudo descartar la sesión anterior de Outlook en el perfil propio; el envío de correos se detiene.» y el diagnóstico «Se vio: …» (evidencia del analista del 24/12/2026, 11:34-11:36); la causa es que **el perfil de Edge está firmado con una cuenta Microsoft** y esa sesión del navegador vuelve a autenticar Outlook por SSO. Ahora el descarte, con Edge ya cerrado, **borra completa la carpeta del perfil propio de la aplicación** (`%LOCALAPPDATA%\FonPrebel\Edge\Outlook`) y la vuelve a crear **con la pre-semilla** (regla 36); la limpieza de cookies queda como acompañe, pero la vía es el borrado del perfil; **sólo se borra la carpeta exacta** —jamás el Edge personal del analista, nunca una carpeta parecida («Outlook2», «Outlook_Bak») y jamás una raíz de disco—; el borrado **reintenta unos instantes** ante archivos bloqueados y, si aun así no se puede borrar, **no se finge el descarte**: el flujo se detiene y la tarjeta y la bitácora informan el motivo real sin rutas del usuario, con el detalle técnico en `errores.log`; y el diagnóstico «Se vio: …», la espera de la redirección (regla 50), la verificación que no inicia sesión (regla 45), el reingreso que espera (regla 47), la bienvenida de Edge (regla 48), el cierre de huérfanas (regla 32) y la propiedad del navegador (reglas 40 y 41) quedan intactos. La 0.68 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.68.md`. | Congelada |
| 0.70 | **Tras el descarte, si la sesión de Windows (SSO) vuelve a abrir el buzón, la aplicación cierra la sesión de Microsoft una sola vez y vuelve a ingresar; si aun así sigue, se detiene y lo dice** (apartados 2.14 y 2.30 r52): con el perfil recién borrado (regla 51), Edge volvió a abrir el buzón de otra cuenta —título «Email - Jhonatan Pedraza - Outlook» en `outlook.cloud.microsoft/mail/`, sesión activa— y el reingreso terminaba con «Sesión de Outlook: el descarte no dejó una pantalla de ingreso; el envío de correos se detiene.» (evidencia del analista del 24/12/2026, 12:12, su equipo `C:\Users\PedrazaJh\`); la identidad no viene del perfil de Edge: viene de **Windows** —la cuenta de Windows del equipo firma a Microsoft a callada (SSO/WAM), así que cualquier perfil nuevo vuelve a quedar firmado igual—. Ahora, tras el descarte, si la pantalla vuelve a ser sesión activa, la aplicación **cierra la sesión de Microsoft** desde el navegador —el extremo de cierre de sesión de Microsoft 365 (`https://login.microsoftonline.com/common/oauth2/v2.0/logout`, sin `post_logout_redirect_uri`), espera a que termine y navega a `outlook.cloud.microsoft/mail/` con el asentamiento de la regla 50—, **una sola vez por operación**, sin bucles; después la pantalla decide: la **«Selección de la cuenta»** ⇒ se pulsa **«Usar otra cuenta»** (regla 16) y sigue el ingreso con la cuenta configurada → doble factor; el **ingreso** ⇒ sigue; **otra vez sesión activa** ⇒ se detiene con el diagnóstico honesto «La sesión de Outlook la abre la cuenta de Windows de este equipo (SSO); hay que cerrar esa sesión en Outlook o usar una cuenta de Windows que no la tenga. El envío de correos se detiene.» y el «Se vio: …» de la regla 49; y el resultado del cierre se registra en la bitácora y en el mini-log con una línea corta («Se cerró la sesión de Microsoft y se volvió a abrir Outlook para ingresar con el correo configurado.»; «La sesión de Microsoft no se pudo cerrar en el navegador; el envío de correos se detiene.»), sin esconder un cierre fallido por un fallo de red. Vive en el camino del descarte —el reingreso y el envío cuando toque descartar—, no en la verificación (regla 45); quedan intactos la espera de la redirección y el asentamiento (regla 50), el borrado del perfil (regla 51), la bienvenida de Edge (regla 48), el cierre de huérfanas (regla 32), la propiedad del navegador (reglas 40 y 41) y el interruptor de verificación automática (regla 46). La 0.69 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.69.md`. | Congelada |
| 0.71 | **El cierre de sesión de Microsoft pulsa el botón de la página de confirmación, tolera las navegaciones abortadas y deja la causa real en la bitácora** (apartados 2.14 y 2.30 r53): el reingreso tras el descarte terminaba en un segundo con «La sesión de Microsoft no se pudo cerrar en el navegador; el envío de correos se detiene.» y sin rastro de la causa (evidencia del analista del 24/12/2026, 12:50, su equipo: «12:50:46 … título «Outlook», dirección outlook.cloud.microsoft/mail/ (estado sesión activa); se vio título «Outlook», sitio outlook.cloud.microsoft, ninguno de los marcadores esperados.» y «12:50:47 … Reingreso de la sesión de Outlook: La sesión de Microsoft no se pudo cerrar…»); el diagnóstico del padre, verificado contra el servidor real: la página del extremo de cierre es una **confirmación con botón** —HTML con título «Sign out», `$Config` con `"fShowButtons":true` y `"urlPost":"…/logoutsession"`— que se resuelve pulsando su botón (texto visible «Sign out»/«Cerrar sesión») o con el envío automático a `logoutsession`; el código no pulsaba nada y la navegación de vuelta a Outlook chocaba con la redirección de la propia página (`net::ERR_ABORTED`), excepción que el captura silencioso se tragaba. Ahora: (a) tras cargar el extremo de cierre, si hay un botón visible de cierre —«Cerrar sesión»/«Sign out» (botón o campo de envío con ese texto), «Cerrar sesión en todas las cuentas»/«Sign out of all accounts», o el botón primario enviable de esa página— se pulsa y se espera a que la página termine; si no hay botón, se sigue igual, porque el envío es automático; (b) una navegación abortada por la propia redirección del cierre (`net::ERR_ABORTED`, «navigation interrupted», «frame was detached») se espera un instante y se reintenta **una sola vez**, sin bucles, y el cierre sigue hasta su resultado; (c) si aun así el cierre no se pudo hacer, la bitácora de errores lleva la excepción real —tipo y mensaje saneados: correos enmascarados, sin rutas del usuario y sin secretos— y el motivo conserva el «Se vio: …»; el resultado de verdad se comprueba con el asentamiento de la regla 50: ingreso o «Selección de la cuenta» ⇒ sigue el ingreso; sesión activa ⇒ se detiene con el motivo honesto de la regla 52. Quedan intactos la verificación que no inicia sesión (regla 45), el reingreso que espera (regla 47), el asentamiento (regla 50), el borrado del perfil (regla 51), el cierre único de Microsoft (regla 52), la bienvenida de Edge (regla 48), el cierre de huérfanas (regla 32) y la propiedad del navegador (reglas 40 y 41). La 0.70 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.70.md`. | Congelada |
| 0.72 | **La app lee la cuenta de la página con la sesión activa y sin registro, acepta la sesión si es la configurada, cierra la sesión por el menú de la cuenta de Outlook y el reingreso abre la ventana visible** (apartados 2.14 y 2.30 r54-r56): con la sesión activa y sin cuenta registrada —el estado de la primera corrida en cualquier equipo con SSO de Windows— la app descartaba siempre la sesión y volvía a entrar aunque la cuenta configurada fuera la del propio Windows del analista («Email - Jhonatan Pedraza - Outlook», bitácora del analista del 24/12/2026, 13:24), así que fallaba la primera corrida de cualquier equipo con SSO. Ahora, con la sesión activa y sin cuenta registrada que la avale —sin registro o con una registrada distinta—, la app **lee los correos con forma de cuenta que la página muestra** (marcadores del control de cuenta —control «Me», data-automationid, aria-label, title, data-user— y barrido del contenido: título del documento, HTML completo y textos visibles, mejor esfuerzo, sin decidir sola, r54): si el conjunto contiene la cuenta configurada **acepta la sesión** —registra la cuenta (clave `Outlook.SessionAccount`), marca Activa, resultado activo de siempre y la línea «Sesión de Outlook: ya estaba activa con la cuenta configurada; se registra la cuenta de la sesión.» en la bitácora— **sin descartar el perfil ni pedir credenciales**; si la página muestra una sola cuenta distinta sigue el descarte (reglas 45-53); si no se pudo leer nada, el camino prudente; y la bitácora enmascara cualquier correo como «usuario@dominio». Además el **reingreso abre Edge visible desde la primera apertura** y la reapertura tras el descarte también es visible, para que el analista vea el proceso y complete el 2FA —el envío y la validación siguen en segundo plano (S102) (r55)—; y la **vía del cierre de sesión es el menú de la cuenta de Outlook** con el DOM real capturado en el equipo del analista (control «mectrl»: disparador `#mectrl_main_toggle`, avatar `#mectrl_headerPicture`, opción «Sign in with a different account»/«Iniciar sesión con otra cuenta» y botón `#mectrl_body_signOut` con `aria-label="Sign out of this account"`), con la URL de cierre y su botón de confirmación como **respaldo** cuando el menú no aparece (r56). Quedan intactas la verificación que no inicia sesión (regla 45), el reingreso que espera (regla 47), el asentamiento (regla 50), el borrado del perfil (regla 51), el cierre único de Microsoft (regla 52) y su página de confirmación (regla 53), la bienvenida de Edge (regla 48), el cierre de huérfanas (regla 32) y la propiedad del navegador (reglas 40 y 41). La 0.71 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.71.md`. | Congelada |
| 0.73 | **El ingreso a Outlook es manual en una ventana visible con confirmación previa, Configuración queda solo con el correo y el informe lleva el remitente en su cabecera** (apartado 2.30 r57-r61): la aplicación deja de automatizar el cierre de sesión de Microsoft y el ingreso automático con credenciales y doble factor. La regla es una sola: si la sesión ya es la cuenta configurada (registrada o leída de la página, del menú de la cuenta o de las cookies), se acepta **sin abrir ventana** y todo sigue en segundo plano; en cualquier otro estado (otra cuenta, ingreso, doble factor, sin sesión, caducada, pantalla sin reconocer) aparece **primero un modal de confirmación** («Iniciar sesión en Outlook», con «Continuar»/«Cancelar») y al continuar **se abre Edge visible en Outlook y se espera sin tope de tiempo** para que la persona inicie sesión (con doble factor, en esa ventana); el reingreso usa el mismo camino manual. Cuando la página ya es el buzón, la aplicación pregunta **una sola vez por buzón** «¿Ya iniciaste sesión con <correo>? Sí/No»; con «No» sigue esperando en silencio y con «Sí» **valida de inmediato**: lee la identidad en el elemento dedicado del menú de la cuenta (`#mectrl_currentAccount_secondary`), si no en las cookies de la sesión del perfil propio y, si tampoco se puede leer, vale la confirmación del analista y se registra la cuenta configurada; si lee otra cuenta, avisa y se detiene; con la identidad correcta registra la cuenta (`Outlook.SessionAccount`), la sesión queda Activa y **cierra Edge**. La lectura del menú espera como máximo 2,5 s por disparador. Además, **Configuración de correo queda sólo con el campo de correo** (la contraseña se oculta, no se exige ni se valida; la clave almacenada se conserva); los botones «Comprobar conexión» e «Iniciar sesión de nuevo con la cuenta configurada» quedan **habilitados al terminar** cualquier operación; el freno del «De» del compositor usa sólo controles dedicados y, sin lectura legible, el envío sigue; y la cabecera del **informe de notificaciones** escribe «Enviado desde: <correo configurado>». Quedan intactas la verificación que no abre navegador (regla 45), el asentamiento (regla 50), el borrado del perfil (regla 51), la bienvenida de Edge (regla 48), el cierre de huérfanas (regla 32) y la propiedad del navegador (reglas 40 y 41). La 0.72 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.72.md`. | Congelada |
| 0.74 | **El nombre visible del buzón decide la cuenta de la sesión: no se acepta un «Sí» a ciegas y un buzón de otra cuenta no se usa para enviar** (apartados 2.14 y 2.30 r62-r63): el analista reportó el caso de Viviana —la aplicación registró la cuenta `viviana.nino@…` y los correos salieron desde su cuenta, pero el buzón abierto nunca fue el de Viviana—. La causa: la comprobación de la cuenta se quedaba en la identidad del menú y en las cookies y, cuando no se podía leer nada, **un «Sí» del analista valía como aval** y la sesión se aceptaba a ciegas; además, con la cuenta registrada igual a la configurada no se miraba qué buzón estaba abierto. Ahora: (a) la verificación de la cuenta va por **menú de la cuenta → cookies de la sesión → nombre visible del buzón** (la parte central del título de la página, «Email - Jhonatan Pedraza - Outlook»), que se compara con el usuario del correo configurado por palabras, sin puntos, acentos ni mayúsculas; (b) **no se acepta a ciegas** un «Sí» sin nada legible: se avisa «No se pudo comprobar la cuenta de la sesión; asegúrate de estar dentro del buzón de <correo> y vuelve a pulsar «Sí».» y **se sigue esperando** en la ventana visible, volviendo a preguntar unos 8 segundos después; (c) con el buzón de **otra cuenta** se avisa («La sesión abierta es de otra cuenta…») y **no se envía**, tampoco al abrir para enviar **aunque la cuenta registrada coincida** con la configurada: si el título muestra otro nombre, esa sesión no se acepta y sigue el camino manual; y (d) la leyenda de Conexiones pide completar el ingreso **hasta ver el buzón de esa cuenta** —omitir o cancelar la «llave de acceso» o el paso extra, y no cerrar la ventana antes de llegar al buzón—. Quedan intactas la ventana visible y la pregunta única por buzón (regla 57), la verificación que no abre navegador (regla 45), el asentamiento (regla 50), el borrado del perfil (regla 51), la bienvenida de Edge (regla 48), el cierre de huérfanas (regla 32) y la propiedad del navegador (reglas 40 y 41). La 0.73 queda congelada en `Specs/historico/especificacion-fon-prebel-v0.73.md`. | Vigente |
**La versión 0.9 no representa todavía una especificación cerrada ni
autorización para comenzar todas las funcionalidades.** Los pendientes
de la sección 5 deben resolverse progresivamente antes de implementar
las partes que dependan de ellos.

------------------------------------------------------------------------

## Anexo A. Archivo consolidado y plazo mensual

### A.1 Archivo consolidado anual

-   **Es un insumo, no un resultado.** En la versión 1.0.0 la aplicación lo
    lee y no lo modifica (apartados 1.1 y 1.2).
-   Ubicación: la ruta local configurada en el apartado 2.9, con nombre y
    extensión (apartado 2.12).
-   Nombre registrado: `BASE DE ASEGURADOS CONSOLIDADA TODAS LAS PÓLIZAS_2026`.
    El nombre real **no va en el código**: se configura junto con la ruta y
    la extensión, porque lleva el año al final y cambia cada año.
-   Trae una hoja por mes, ya armada por la operación. La aplicación **no
    crea la hoja del mes**: valida que exista la hoja elegida en la
    configuración y la lee.
-   En el archivo recibido el 25 de noviembre de 2026 hay siete hojas,
    de MARZO a SEPTIEMBRE, con unas 700 filas cada una.

### A.2 Columnas de la hoja del mes

Columnas leídas del archivo real, en este orden:

| N.º | Columna | Obligatoria |
|---|---|---|
| 1 | RAMO | No |
| 2 | CEDULA ASOCIADO | **Sí** |
| 3 | NOMBRE ASOCIADO | No |
| 4 | RIESGO ASEGURADO | No |
| 5 | COMPAÑÍA | No |
| 6 | CONCEPTO | No |
| 7 | # PÓLIZA | **Sí** |
| 8 | CUOTA MENSUAL | **Sí** |

Solo tres columnas son obligatorias para el proceso: la cédula, el número de
póliza y el valor. Las demás se leen cuando existen y sirven al reporte,
pero el cruce no depende de ellas.

**Columnas extra:** la hoja `MARZO` del archivo recibido trae una novena
columna al final denominada `COBRO CIA`. La operación confirmó que **no se
tiene en cuenta**: la aplicación lee las ocho columnas anteriores e ignora
cualquier columna adicional que aparezca a la derecha. Queda escrito a
propósito, para que nadie la "recupere" después por interpretación.

**Los nombres se ubican por cabecera, nunca por posición**, porque el
archivo real no tiene exactamente las mismas columnas en todas las hojas
(Anexo H.3).

Las columnas de origen de los archivos de pólizas y su correspondencia con
estas ocho quedan postergadas (apartado 5.1).

### A.3 Plazo mensual

-   El analista tiene del día 1 al 5 de cada mes para completar el proceso
    del mes; el Consolidado 1 ya debe venir armado por la operación.
-   En ese plazo, el Consolidado 2 debe quedar cruzado y con las cuotas
    llenadas y, si corresponde, los PDFs armados y los correos enviados.
-   Ejemplo: para noviembre, el plazo es del 1 al 5 de noviembre.
-   Pendiente: definir si son días calendario o hábiles, y si la
    aplicación solo informa el plazo o también advierte o bloquea fuera
    de la ventana. No se debe asumir ninguna de las dos hasta que se
    defina (apartado 5.1).

------------------------------------------------------------------------

## Anexo B. Archivo del analista

### B.1 Archivo

-   Ubicación: la ruta configurada en el apartado 2.9. En la 1.0.0 es una
    ruta local.
-   Nombre registrado: `FINAL PLANILLA REPORTE MENSUAL NÓMINA JUBILADOS
    FONPREBEL`. El nombre no va en el código: se configura junto con la
    ruta y la extensión.
-   Es el **entregable principal** de la 1.0.0: el analista lo llena a mano
    en los rubros que no son pólizas y la aplicación completa las columnas
    de valores de las pólizas (fase 2).
-   Se trabaja **sobre este mismo archivo**, sin copias ni réplicas. Todo se
    calcula en memoria y el archivo se reemplaza una sola vez al final
    (apartado 2.24.2).
-   El libro puede traer muchas hojas y nombres repetidos entre años. Cuál
    es la del mes en curso **se elige en la configuración**; no se adivina
    por el nombre ni por la fecha del archivo.

### B.2 Columnas

El archivo tiene 12 columnas, en este orden. La tercera columna dice quién
la completa en el flujo de la versión 1.0.0.

| N.º | Columna | La llena | En el Consolidado 1 |
|---|---|---|---|
| 1 | MES | Analista | No |
| 2 | CEDULA ASOCIADO | Analista | Sí, con el mismo nombre |
| 3 | NOMBRE ASOCIADO | Analista | Sí, con el mismo nombre |
| 4 | RIESGO ASEGURADO | Analista | Sí, con el mismo nombre |
| 5 | COMPAÑÍA | Analista | Sí, con el mismo nombre |
| 6 | CONCEPTO | Analista | Sí, con el mismo nombre |
| 7 | # PÓLIZA | Analista | Sí, con el mismo nombre |
| 8 | CUOTA MENSUAL | **La aplicación** | Sí, con el mismo nombre |
| 9 | TOTAL MENSUAL POLIZA | **La aplicación** | No: se calcula (Anexo C) |
| 10 | CELULAR | Analista | No |
| 11 | CORREO ELECTRONICO | Analista | No |
| 12 | OBSERVACIONES | Analista | No |

Los nombres se registran tal como están en el archivo real. La aplicación
escribe **solo las columnas 8 y 9**, y solo en filas de póliza. Todo lo
demás lo deja como está, aunque esté vacío.

**Cómo se reconoce una fila de póliza:** la columna `# PÓLIZA` trae un
número. Cuando trae texto —`APORTES ORDINARIOS`, `AHORRO PERMANENTE`,
`PREVER`— la fila es de otro concepto y **no se toca** (Anexo H.5.1).

### B.3 Comparación con el consolidado

-   Columnas con el mismo nombre en ambos archivos: CEDULA ASOCIADO,
    NOMBRE ASOCIADO, COMPAÑIA, CONCEPTO, #POLIZA y CUOTA MENSUAL.
-   Los dos archivos usan `RIESGO ASEGURADO` con el mismo nombre. Aun así
    no se usa como llave del cruce (Anexo H.5.4).
-   Solo en el consolidado: RAMO.
-   Solo en el archivo del analista: MES, TOTAL MENSUAL POLIZA, CELULAR,
    CORREO ELECTRÓNICO y OBSERVACIONES.

### B.4 Uso de las columnas en el flujo

-   CORREO ELECTRÓNICO es la columna de la que se toma el destino de los
    correos en la fase 4. Los jubilados sin correo no se notifican y
    quedan registrados en los logs.
-   CEDULA ASOCIADO identifica a cada jubilado para generar su PDF en la
    fase 3 y su contraseña (apartado 2.11).
-   CEDULA ASOCIADO y `# PÓLIZA` son la llave del cruce. Está definida y
    ya no es un pendiente (Anexo H.5).

### B.5 Pendientes

-   Significado y uso de la columna OBSERVACIONES.
-   Si CELULAR contiene el número de WhatsApp de los jubilados sin correo.
-   Confirmar el nombre del archivo y su extensión para el mes en curso, que
    se configuran en el apartado 2.9.

Estos puntos están registrados también en el apartado 5.1.


------------------------------------------------------------------------

## Anexo C. Aclaración de TOTAL MENSUAL POLIZA (versión 0.10)

Esta aclaración complementa el Anexo B y prevalece sobre cualquier
interpretación anterior que indique que el total debe repetirse en cada
registro. No modifica los demás requisitos del documento.

### C.1 Criterio de agrupación

La aplicación debe agrupar los registros del archivo del analista por la
combinación de estos dos campos:

-   CEDULA ASOCIADO: identifica al jubilado.
-   #POLIZA: identifica la póliza de ese jubilado.

Por tanto, el agrupamiento no se realiza únicamente por número de póliza:
la misma póliza asociada a jubilados diferentes corresponde a grupos
diferentes.

### C.2 Cálculo

Para cada grupo (CEDULA ASOCIADO + #POLIZA), la aplicación suma una sola
vez los valores de CUOTA MENSUAL de todos los registros que pertenecen
a ese grupo. Ese resultado es el TOTAL MENSUAL POLIZA del grupo.

### C.3 Presentación en Excel: combinación de celdas

Cuando un grupo contiene varios registros, la columna TOTAL MENSUAL
POLIZA debe mostrarse como una única celda combinada verticalmente,
que abarque exactamente las filas de ese grupo. Dentro de esa celda se
muestra una sola vez el resultado de la suma.

**No se debe:**

-   Repetir el total en cada fila del grupo.
-   Crear una columna adicional por cada registro o por cada concepto.
-   Sumar registros de asociados diferentes aunque tengan el mismo
    número de póliza.

Si el grupo contiene un solo registro, no se requiere combinar varias
celdas: la celda de TOTAL MENSUAL POLIZA muestra el mismo valor de
CUOTA MENSUAL.

Para que la combinación vertical represente correctamente cada grupo,
los registros pertenecientes al mismo asociado y número de póliza deben
quedar en filas consecutivas en la hoja generada. Se conserva cada
registro y su CUOTA MENSUAL individual; únicamente se presenta el total
del grupo una vez en la celda combinada.

### C.4 Ejemplo

Si un jubilado tiene tres registros de la póliza 23147, con cuotas de
$795.060, $795.060 y $1.114.470, la aplicación calcula $2.704.590 y
combina verticalmente las tres celdas correspondientes de TOTAL MENSUAL
POLIZA. El valor $2.704.590 aparece una sola vez en esa celda combinada,
no tres veces.

| #POLIZA | CUOTA MENSUAL | TOTAL MENSUAL POLIZA |
|---|---:|---:|
| 23147 | $795.060 | (celda combinada: $2.704.590) |
| 23147 | $795.060 | (misma celda combinada) |
| 23147 | $1.114.470 | (misma celda combinada) |

La representación de la tabla es ilustrativa: en el archivo Excel debe
existir una única celda combinada que abarque las tres filas de la última
columna.

### C.5 Detalles confirmados contra el archivo real (versión 0.16)

Estos puntos se verificaron leyendo los archivos, no por interpretación:

-   **Se combina, no se descombina.** La aplicación nunca deshace una
    combinación existente. Si encuentra el rango combinado exactamente como
    lo necesita, lo da por hecho; si está combinado de otra forma, se deja
    ese grupo sin modificar, se registra el motivo con el archivo, la hoja, la
    fila y la persona, y la corrida continúa con el siguiente grupo.
-   **El valor se escribe una sola vez**, en la celda superior izquierda del
    rango combinado. Las demás celdas del rango quedan vacías.
-   **Grupo de una sola fila:** no se combina nada y el total es igual a la
    cuota de esa fila, con su valor exacto.
-   **Filas que no son póliza:** no se tocan. Ni su cuota, ni su total, y no
    se combinan aunque tengan valores iguales entre sí.
-   **Precisión:** se escribe el número exacto del Consolidado 1, con todos
    sus decimales. El formato de la celda no se modifica, de modo que el
    analista sigue viendo los valores redondeados igual que hoy.
-   **Los grupos no se reordenan.** Si las filas de un grupo no son
    consecutivas, se deja ese grupo sin modificar, se registra el motivo con
    el archivo, la hoja, la fila y la persona, y la corrida continúa con el
    siguiente grupo.

### C.6 Cuándo el grupo tiene menos filas en el Consolidado 2

El archivo real muestra un caso en el que el analista juntó dos riesgos de
la misma póliza en una sola fila y puso la suma en CUOTA MENSUAL: cédula
`42895311`, póliza `84001001845`, dos filas de `2.730` en el Consolidado 1 y
una sola fila de `5.460` en el Consolidado 2.

Regla adoptada:

-   Si el Consolidado 2 tiene **una** fila para la póliza y el Consolidado 1
    tiene varias, en esa fila se escribe **la suma** y el total es esa misma
    suma.
-   Si el Consolidado 2 tiene **más** filas que el Consolidado 1, no hay de
    dónde obtener el valor que sobra: se deja ese grupo sin modificar, se
    registra el motivo con el archivo, la hoja, la fila y la persona, y la
    corrida continúa con el siguiente grupo.
-   El total de un grupo siempre es la suma de todas las cuotas del grupo en
    el Consolidado 1, sin importar cómo se repartieron en las filas.


### C.7 El total es una fórmula, no un valor (versión 0.16)

En el archivo real la columna TOTAL MENSUAL POLIZA **no contiene valores
sueltos: contiene fórmulas**.

| Celda | Fórmula | Resultado guardado |
|---|---|---|
| I2 | `=+H2` | 10.505 |
| I3 | `=+H3` | 24.513 |
| I5 | `=(H5+H6+H7)` | 2.704.590 |

Por lo tanto la aplicación **no escribe el total como un número fijo**:

-   Verifica que exista una fórmula en la celda ancla del grupo.
-   Verifica que su rango cubra exactamente las filas del grupo; si no, lo
    corrige.
-   Guarda la fórmula **junto con su resultado en caché**, para que Excel
    muestre el número al abrir y para que cualquier lector que no calcule
    también lo vea.
-   Nunca reemplaza la fórmula por un valor fijo.

Motivo: si la aplicación escribiera un número en lugar de la fórmula, el
total quedaría viejo la próxima vez que alguien cambie una cuota, y el
analista perdería la mecánica que ya usa. El valor en caché es necesario
porque el libro se lee y se verifica con herramientas que no recalculan:
sin él, esas herramientas ven la celda vacía.

------------------------------------------------------------------------

## Anexo D. Habilitación del botón INICIAR

**Vigencia (versión 0.16):** este anexo reemplaza la regla anterior de "todo
o nada", que exigía completar todos los campos para habilitar el botón.
Donde los apartados siguientes digan lo contrario, prevalece este
encabezado y los apartados D.2 y D.3 reescritos.

La regla vigente: el botón **INICIAR** se habilita cuando la aplicación
puede producir el entregable principal, es decir el Consolidado 2 completo.
Los demás datos son opcionales y su ausencia no bloquea; se informa en la
barra de alerta del apartado 2.24.1.

Esta regla precisa el comportamiento visual y funcional solicitado para
el inicio del proceso. Complementa los apartados 2.9, 2.10, 2.13 y 2.14.
En caso de interpretaciones diferentes sobre cuándo habilitar el inicio,
prevalece esta regla para el botón principal INICIAR.

### D.1 Estado inicial del botón

-   El botón principal **INICIAR** (con icono de reproducción / play)
    debe mostrarse deshabilitado mientras exista al menos un campo
    obligatorio de configuración sin completar o con un valor inválido.
-   El usuario no debe poder ejecutar el flujo principal mediante ese
    botón mientras la configuración no esté completa.
-   El botón no debe aparentar estar disponible ni responder a clics
    cuando se encuentre deshabilitado.

### D.2 Campos obligatorios y campos opcionales

**Obligatorios** para habilitar INICIAR, porque sin ellos no hay
entregable principal:

1.  Ruta del Consolidado 1 y su hoja.
2.  Ruta del Consolidado 2 y su hoja.
3.  Que el archivo del Consolidado 2 se pueda abrir para escritura.

**Opcionales**, no bloquean:

-   Correo: servidor, puerto, seguridad, cuenta, remitente y contraseña.
-   Carpeta de salida (raíz, con `PDFs` (y `Descartados` dentro), `Respaldo`, `Reportes` y `Logs` (oculta, con `Descartados` dentro)).
-   Ruta de reportes (la carpeta donde se guardan los reportes de notificaciones; opcional: la aplicación crea siempre dentro la subcarpeta `Reportes`, y sin ella el informe va en `Reportes\` de la raíz).
-   Proxy e intervalos, que tienen valores del propio sistema. El umbral de
    conexión lenta y la cantidad de trabajadores se retiraron en la versión
    0.17 (S35 y S44).

Ningún campo opcional falta se completa con un valor inventado: se informa
en la barra de alerta y en el indicador de fases (apartado 2.24). No se
inventan valores por defecto para datos que debe entregar la operación.

La contraseña del correo se considera configurada cuando existe una
credencial válida guardada de forma segura; nunca se muestra como texto
plano para indicar que está completa.

### D.3 Habilitación del botón

El botón **INICIAR** se habilita cuando se cumplen estas condiciones:

1.  Las dos rutas de insumo tienen un valor y los dos archivos existen.
2.  Las dos hojas elegidas existen en su libro y tienen las columnas
    requeridas, ubicadas por nombre.
3.  El archivo del Consolidado 2 se puede abrir para escritura y no está
    bloqueado por otro programa (apartado 2.24.2).

Si falta alguna de esas tres cosas, el botón permanece deshabilitado y se
indica cuál. Si posteriormente se invalida una de ellas, el botón vuelve a
quedar deshabilitado automáticamente.

La falta de correo o de carpeta de salida **no** deshabilita el botón: el
proceso arranca igual y las fases 3 y 4 se omiten informándolo.

La habilitación por completar los campos no reemplaza las validaciones
operativas de conexión y acceso descritas en los apartados 2.13 y 2.14.
Si una conexión o recurso requerido no está disponible al iniciar, la
aplicación debe impedir la ejecución y explicar el motivo.

### D.4 Mensaje de advertencia y presentación visual

-   Mientras el botón esté deshabilitado por configuración incompleta,
    se debe mostrar un mensaje visible junto al botón o en una zona
    claramente asociada a él.
-   Texto sugerido: **"Completa todos los campos obligatorios de
    Configuración para habilitar el inicio del proceso."**
-   La advertencia debe usar un tono amarillo o naranja suave, con
    suficiente contraste para llamar la atención sin resultar chillón.
-   La apariencia debe respetar la línea visual que ya se está definiendo
    para la aplicación.
-   El mensaje debe actualizarse cuando cambie el estado de la
    configuración. Cuando todo esté completo y válido, la advertencia
    de configuración incompleta deja de mostrarse y el botón puede
    habilitarse.

### D.5 Orientación al usuario

La interfaz debe permitir identificar qué campos faltan. Cada campo
obligatorio incompleto o inválido debe mostrar su estado y, cuando sea
posible, un mensaje concreto. El usuario debe poder ir directamente a
Configuración para completar los datos.

Esta regla establece un bloqueo general del botón principal **INICIAR**:
no se debe habilitar el proceso principal con una configuración parcial.


------------------------------------------------------------------------

## Anexo E. Validación real de configuración, monitoreo de recursos, logs y alertas críticas (versión 0.10)

Este anexo complementa los anexos D y las reglas existentes de
Configuración, ejecución y manejo de errores. No reemplaza ni elimina
ningún requisito anterior.

### E.1 Validación real después de introducir cada dato

Completar un campo no significa que su contenido sea correcto ni que el
recurso exista. La aplicación debe comprobar que los datos configurados
son utilizables.

-   Al introducir o modificar una ruta, correo, servidor, puerto,
    credencial u otro dato que requiera comprobación, la aplicación debe
    ejecutar la validación correspondiente.
-   Mientras la validación esté en curso, debe mostrarse un **spinner de
    carga junto al input correspondiente**, para indicar visualmente que
    el dato está siendo comprobado.
-   El spinner debe desaparecer al terminar la comprobación y dar paso a
    un estado visual inequívoco: validación exitosa o validación fallida.
-   No se debe mostrar un campo como validado únicamente porque contiene
    texto.
-   Si el usuario modifica un valor que ya había sido validado, su estado
    de validación anterior debe invalidarse y debe realizarse una nueva
    comprobación.
-   Si la validación falla, el campo debe quedar identificado como
    incorrecto y debe mostrarse un mensaje concreto que explique el
    motivo, siempre que pueda determinarse.

### E.2 Comprobación de correo y servicio de envío

La configuración del correo debe validarse mediante comprobaciones
reales, no solo mediante la presencia de valores:

-   Validar el formato de la dirección de correo.
-   Comprobar que el servidor y el puerto configurados sean alcanzables.
-   Comprobar la conexión y el mecanismo de seguridad configurado
    (por ejemplo, TLS/SSL cuando corresponda).
-   Comprobar la autenticación con las credenciales suministradas.
-   Cuando sea técnicamente posible y esté habilitado para la cuenta,
    realizar una prueba controlada de envío o una verificación equivalente
    que confirme que el servicio puede utilizarse.
-   Mostrar el spinner junto al campo o conjunto de campos que se esté
    validando y comunicar el resultado de la comprobación.

No se debe considerar válido el correo solo porque la dirección tenga
un formato correcto o porque el usuario haya escrito una contraseña.

### E.3 Comprobación de las rutas y los archivos requeridos

Cada una de las rutas configuradas debe verificarse individualmente:

1. Comprobar que la ruta tenga un formato válido.
2. Comprobar que la ubicación exista y sea accesible desde el contexto
   en el que se ejecuta la aplicación: una ruta que solo existe en otro
   equipo no es una ruta válida.
3. Comprobar los permisos necesarios de lectura y/o escritura según el
   uso de esa ruta dentro del proceso.
4. Cuando la ruta corresponda a un archivo requerido, comprobar que el
   archivo exista, que sea el archivo esperado y que pueda abrirse y
   leerse.
5. Cuando corresponda a una carpeta de entrada o salida, comprobar que
   se pueda acceder y que existan los permisos necesarios para la
   operación prevista.

La validación debe comprobar el recurso real. No basta con verificar que
la cadena de texto de la ruta no esté vacía.

Cada ruta debe presentar su propio estado de validación junto al input.
Si una ruta falla, se debe indicar cuál es y cuál fue la inconsistencia
detectada; por ejemplo: ruta inexistente, archivo no encontrado, acceso
denegado, recurso no disponible o permiso insuficiente.

### E.4 Condición definitiva para habilitar INICIAR

El botón principal **▶ INICIAR** solo podrá habilitarse cuando se
cumplan simultáneamente todas estas condiciones:

1. Todos los campos obligatorios están completos.
2. Todos los campos que requieren validación han sido comprobados.
3. Todas las validaciones terminaron satisfactoriamente.
4. El correo y su servicio de envío superaron las comprobaciones
   aplicables.
5. La ruta de la BASE y la ruta de la PLANILLA existen y tienen los
   permisos necesarios (lectura para la BASE, lectura y escritura para la
   PLANILLA). La carpeta de salida es opcional y no bloquea el inicio.
6. No hay validaciones pendientes ni errores de configuración.

Mientras haya un spinner activo, una validación pendiente o un error,
el botón debe permanecer deshabilitado.

Si un dato cambia después de haber sido validado, se debe invalidar su
resultado anterior y deshabilitar INICIAR hasta completar nuevamente
la validación de ese dato y confirmar que toda la configuración sigue
siendo válida.

La aplicación no debe permitir iniciar el proceso basándose únicamente
en que todos los inputs contienen algún valor.

### E.5 Monitoreo continuo durante la ejecución

La validación inicial no es suficiente. Los recursos pueden cambiar o
dejar de estar disponibles después de habilitar el botón y comenzar el
proceso.

Durante toda la ejecución, la aplicación debe comprobar que los
archivos, rutas, carpetas, permisos y servicios externos requeridos
continúen disponibles cuando se necesiten.

Como mínimo, debe detectar estas situaciones:

-   Un archivo configurado fue eliminado.
-   Un archivo cambió de nombre o fue movido.
-   Una ruta dejó de existir.
-   Una carpeta configurada dejó de estar disponible.
-   La aplicación perdió permisos de lectura o escritura.
-   El archivo existe, pero ya no puede abrirse o leerse.
-   El servidor de correo dejó de estar disponible o rechazó la
    autenticación o el envío.
-   Cualquier otro recurso indispensable para continuar el flujo dejó
    de cumplir las condiciones verificadas al inicio.

La aplicación debe volver a comprobar el acceso al recurso en el
momento de utilizarlo. No debe confiar exclusivamente en el resultado
de la validación inicial ni en información almacenada en memoria.

### E.6 Detención segura ante una inconsistencia crítica

Si durante la ejecución se detecta que una ruta, archivo, permiso o
servicio indispensable dejó de estar disponible o ya no cumple las
condiciones requeridas:

1. Detener el proceso de forma controlada.
2. No continuar con los siguientes pasos del flujo mientras la
   inconsistencia no se resuelva.
3. Evitar continuar generando, modificando o enviando información con
   datos incompletos o recursos incorrectos.
4. Registrar el incidente en los logs con la fecha y hora, el recurso
   afectado, la operación que se intentaba realizar, el error detectado
   y el estado del proceso.
5. Mostrar inmediatamente una alerta modal clara y visible al usuario.

La detención debe preservar, en la medida de lo posible, los archivos
ya procesados y el estado necesario para identificar dónde se detuvo
la ejecución. No se debe presentar el proceso como exitoso si fue
interrumpido por una inconsistencia.

### E.7 Modal de alerta crítica

Ante una inconsistencia que impida continuar, se debe mostrar un modal
de alerta crítica, visible y prioritario, con una identidad visual de
advertencia de alto impacto, inspirada en una alerta de seguridad o
emergencia.

La presentación debe utilizar:

-   Rojo para identificar el error crítico y la detención del proceso.
-   Amarillo o naranja para advertencias y datos que requieren atención.
-   Contraste suficiente y una jerarquía visual clara, sin sacrificar
    legibilidad ni convertir la interfaz en una composición estridente.
-   Un icono de alerta claramente reconocible y un título que indique
    que el proceso fue detenido.

El modal debe informar, como mínimo:

-   **Qué ocurrió:** descripción concreta de la inconsistencia.
-   **Dónde ocurrió:** ruta, archivo, carpeta, servidor o recurso
    afectado.
-   **Qué estaba haciendo la aplicación:** operación o etapa del flujo.
-   **Por qué se detuvo:** motivo por el que no es seguro continuar.
-   **Qué debe hacer el usuario:** acción concreta para corregir el
    problema, por ejemplo restaurar el archivo, corregir la ruta o
    recuperar los permisos.
-   **Estado del proceso:** indicar que la ejecución quedó detenida y
    que no continuará hasta resolver la inconsistencia.

Ejemplo de mensaje:

**PROCESO DETENIDO — ARCHIVO NO DISPONIBLE**

La aplicación detectó que el archivo configurado en la ruta
`[ruta del archivo]` ya no existe o no está disponible.

- Recurso afectado: [nombre del archivo].
- Etapa: [etapa del proceso].
- Motivo: [detalle del error detectado].

El proceso se detuvo para evitar continuar con información incompleta.
Verifica que el archivo exista, que conserve su nombre y que la
aplicación tenga permisos de acceso. Una vez corregida la inconsistencia,
vuelve a validar la configuración antes de iniciar nuevamente.

Los datos entre corchetes son valores dinámicos que la aplicación debe
reemplazar por la información real del incidente; no deben mostrarse
literalmente al usuario.

El modal debe ofrecer una acción para cerrar o reconocer la alerta y,
cuando corresponda, una acción para abrir la configuración. Cerrar el
modal no debe reanudar automáticamente el proceso ni borrar el error.

### E.8 Logs y trazabilidad de validaciones e incidentes

La aplicación debe registrar los eventos relevantes de validación y
ejecución para facilitar el diagnóstico:

-   Inicio y finalización de cada validación.
-   Resultado de la validación: exitosa o fallida.
-   Tipo de recurso validado y referencia a la configuración afectada.
-   Pérdida de acceso, archivo eliminado, cambio de nombre, ruta
    inexistente o permisos insuficientes.
-   Fallos de conexión, autenticación o envío del correo.
-   Momento y etapa en que se detuvo el proceso.
-   Acción correctiva o revalidación posterior, cuando ocurra.

Cada registro debe incluir fecha y hora, nivel del evento, etapa,
operación, resultado y detalle técnico suficiente para diagnosticarlo.
Los niveles deben distinguir al menos información, advertencia y error
crítico.

Los logs no deben almacenar contraseñas, tokens, secretos ni
credenciales en texto plano. Los mensajes visibles al usuario deben
ser claros y accionables; el detalle técnico debe quedar en los logs
para diagnóstico.

### E.9 Criterio de aceptación

La funcionalidad se considera implementada correctamente solo si se
verifican, como mínimo, estos escenarios:

1. Se escribe una ruta inexistente: aparece el spinner, la validación
   falla, se informa el motivo e INICIAR permanece deshabilitado.
2. Se escribe una ruta válida y accesible: aparece el spinner, la
   validación termina satisfactoriamente y se refleja el estado válido.
3. Se completan los campos, pero los datos del correo son incorrectos:
   INICIAR sigue habilitado, porque el correo es opcional; el envío
   informará el problema cuando llegue la fase 4.
4. Todos los campos y recursos superan sus validaciones: INICIAR se
   habilita.
5. Después de validar una ruta, se elimina o renombra el archivo:
   durante la ejecución se detecta la inconsistencia, se detiene el
   proceso, se registra el evento y se muestra el modal crítico.
6. Se revocan los permisos de acceso durante la ejecución: la aplicación
   detecta el fallo al intentar utilizar el recurso, detiene el proceso,
   registra el incidente y explica el problema en el modal.
7. Se corrige una ruta o credencial previamente inválida: se ejecuta
   una nueva validación; no se reutiliza el resultado fallido ni se
   habilita INICIAR antes de confirmar el nuevo resultado.

------------------------------------------------------------------------


# ANEXO F. RECUPERACIÓN Y REANUDACIÓN SEGURA DE EJECUCIONES

## F.1. Objetivo

Definir el comportamiento de la aplicación cuando una ejecución se interrumpe por la pérdida, movimiento, eliminación, modificación o inaccesibilidad de un insumo, así como ante un cierre inesperado o apagado del equipo. La recuperación debe evitar reprocesamientos innecesarios, duplicación de resultados y uso de insumos distintos de los que fueron validados originalmente.

Este anexo complementa las reglas de validación, alertas, monitoreo y detención establecidas en los anexos anteriores. No reemplaza ni modifica su contenido.

## F.2. Decisiones funcionales confirmadas

Se establecen como decisiones definitivas las siguientes:

1. **Reanudación:** cuando se resuelva una inconsistencia, la aplicación deberá reanudar la ejecución desde el último punto confirmado, previa validación satisfactoria de los recursos requeridos.
2. **Insumos modificados:** si un insumo recuperado presenta modificaciones respecto del archivo utilizado y validado originalmente, la aplicación deberá bloquear la reanudación automática y solicitar revisión.
3. **Apagado inesperado:** al iniciar nuevamente la aplicación después de un cierre inesperado o apagado del equipo, deberá recuperar el estado persistido de la ejecución y validar los recursos antes de permitir continuar.
4. **Resultados parciales:** se conservarán los resultados parciales que estén completos, confirmados y sean válidos. La reanudación no deberá duplicarlos. Los elementos incompletos o inconsistentes deberán descartarse o regenerarse de forma controlada.

## F.3. Persistencia del estado y puntos de control

La aplicación deberá guardar el progreso de forma persistente para que una interrupción no obligue a comenzar desde cero.

- Se deberá registrar el estado general de la ejecución y el avance por cada unidad de trabajo procesable.
- Se deberá guardar un punto de control (*checkpoint*) después de completar y confirmar cada unidad de trabajo.
- El punto de control deberá permitir identificar qué archivos, jubilados, pólizas, pestañas o documentos ya fueron procesados, según corresponda al flujo real de ejecución.
- El estado persistido deberá distinguir entre trabajo pendiente, en ejecución, completado, fallido y pendiente de revisión.
- La confirmación de un resultado y la actualización de su punto de control deberán realizarse de manera consistente, para evitar que un resultado válido quede registrado como pendiente o que un trabajo incompleto figure como terminado.
- La información persistida deberá permitir identificar la ejecución y los insumos asociados a ella.

## F.4. Validación de identidad e integridad de los insumos

La aplicación no deberá considerar que un archivo recuperado es el mismo insumo únicamente porque conserva el mismo nombre o ubicación.

Para cada insumo utilizado en la ejecución se deberá conservar una huella de identificación e integridad (*fingerprint*), calculada a partir del contenido del archivo con **SHA-256** (familia SHA-2), guardada como 64 caracteres hexadecimales en mayúscula.

Quedan **prohibidos** MD5 y SHA-1. No es una preferencia de estilo: se pueden fabricar dos archivos distintos con la misma huella MD5 o SHA-1 a propósito, y entonces la comprobación deja de significar algo. SHA-256 no tiene ese problema y su costo de cálculo es despreciable frente al de leer el archivo.

El algoritmo se fija en la especificación y no se deja a criterio de la implementación: una huella solo sirve si se calcula siempre igual. Si una versión de la aplicación usa un algoritmo y otra usa otro, todas las reanudaciones fallan como si los archivos hubieran cambiado.

Al detectar nuevamente un insumo después de una interrupción:

- Se comprobará su existencia y accesibilidad.
- Se comprobarán los permisos y las condiciones necesarias para leerlo o utilizarlo.
- Se calculará nuevamente su huella y se comparará con la registrada al iniciar o validar la ejecución.
- Si la huella coincide, y las demás validaciones son satisfactorias, el insumo podrá utilizarse para reanudar.
- Si la huella no coincide, el insumo se considerará modificado o sustituido. La aplicación bloqueará la reanudación automática y solicitará revisión.
- Si el insumo no está disponible, la ejecución permanecerá detenida hasta que se restablezca el recurso o se cancele la ejecución.

La revisión de un insumo modificado deberá permitir determinar explícitamente cómo proceder. No se deberá aceptar silenciosamente un archivo distinto ni mezclar resultados de una ejecución anterior con datos nuevos.

## F.5. Comportamiento ante pérdida o inaccesibilidad de un recurso durante la ejecución

Cuando un insumo o recurso necesario desaparezca, sea movido, eliminado o deje de estar accesible durante el procesamiento:

1. La aplicación detendrá de forma controlada las operaciones que dependan del recurso afectado.
2. No iniciará nuevas unidades de trabajo que dependan de ese recurso.
3. Guardará el estado y el último punto de control confirmado.
4. Registrará el incidente en el log, incluyendo fecha y hora, recurso afectado, operación, etapa, resultado y motivo, sin exponer contraseñas ni secretos.
5. Mostrará el aviso o modal crítico definido en los anexos anteriores, indicando qué recurso falló, dónde se esperaba encontrarlo, en qué etapa ocurrió y qué acción correctiva se requiere.
6. La ejecución permanecerá detenida. Cerrar el modal no reanudará el proceso.
7. Una vez restaurado el recurso, la aplicación deberá ejecutar nuevamente las validaciones de existencia, acceso, permisos e integridad antes de habilitar la reanudación.

## F.6. Conservación y tratamiento de resultados parciales

La aplicación deberá diferenciar entre resultados completos y confirmados, archivos temporales e incompletos, y resultados inconsistentes.

- **Resultados completos y válidos:** se conservarán y se registrarán como completados. No deberán generarse nuevamente durante la reanudación.
- **Archivos o elementos temporales incompletos:** se descartarán de forma controlada y se regenerarán cuando corresponda.
- **Resultados inconsistentes o cuya validez no pueda comprobarse:** no se considerarán completados. Se deberán poner en revisión o regenerar de forma controlada, evitando sobrescribir silenciosamente un resultado válido.
- **PDF generados:** un PDF final completo y validado se conservará. La reanudación no deberá crear una segunda copia equivalente para la misma unidad de trabajo.
- **Libro Excel y pestañas generadas:** se conservarán las pestañas completas y validadas. La reanudación deberá identificar las pestañas ya procesadas y continuar con las pendientes, sin duplicar pestañas ni repetir información.
- La aplicación deberá utilizar identificadores estables de ejecución y de unidad de trabajo para reconocer resultados existentes y evitar duplicados.

La conservación de resultados parciales no significa que cualquier archivo presente en la carpeta de salida sea válido. Antes de omitir su generación, la aplicación deberá comprobar que corresponde a la ejecución, unidad de trabajo e insumos esperados y que está completo.

## F.7. Recuperación después de un cierre inesperado o apagado del equipo

Al abrir la aplicación, si existe una ejecución que no alcanzó el estado COMPLETADO o CANCELADO:

1. Recuperará el estado persistido de la última ejecución.
2. Identificará el último punto de control confirmado y las unidades de trabajo pendientes.
3. Comprobará los insumos y recursos requeridos para continuar.
4. Comparará las huellas de los insumos con las registradas para esa ejecución.
5. Verificará los resultados parciales que deban conservarse.
6. Si todas las comprobaciones son satisfactorias, dejará la ejecución en estado LISTO PARA REANUDAR y permitirá continuar desde el primer punto pendiente.
7. Si detecta un recurso faltante, inaccesible o modificado, bloqueará la reanudación y mostrará el detalle del problema y la acción requerida.

La recuperación automática del estado al abrir la aplicación no autoriza a iniciar el procesamiento sin validaciones ni implica que la ejecución deba reanudarse sin intervención del usuario. La aplicación recupera y valida; la reanudación del procesamiento se realiza únicamente cuando las condiciones sean satisfactorias y se ejecute la acción correspondiente.

## F.8. Estados de ejecución relacionados con recuperación

Como mínimo, el flujo deberá contemplar los siguientes estados:

- **LISTO:** configuración e insumos validados; todavía no se ha iniciado el procesamiento.
- **EJECUTANDO:** procesamiento en curso.
- **PAUSADO POR INCONSISTENCIA:** procesamiento detenido por pérdida, inaccesibilidad o inconsistencia de un recurso.
- **VALIDANDO RECUPERACIÓN:** comprobación de recursos, huellas y resultados parciales después de una interrupción.
- **LISTO PARA REANUDAR:** validaciones satisfactorias; existe trabajo pendiente y puede reanudarse desde el último punto de control.
- **COMPLETADO:** todas las unidades de trabajo finalizaron correctamente.
- **CANCELADO:** la ejecución fue cancelada explícitamente.

Los cambios de estado deberán quedar registrados. No se deberá pasar a EJECUTANDO si existen validaciones pendientes, errores sin resolver o insumos modificados que estén pendientes de revisión.

## F.9. Reanudación y prevención de duplicados

La reanudación deberá seguir este orden:

1. Recuperar la ejecución y su último punto de control.
2. Validar todos los recursos necesarios para las unidades pendientes.
3. Verificar la identidad e integridad de los insumos.
4. Verificar que los resultados marcados como completados existen y son válidos.
5. Mantener los resultados válidos y excluirlos del reprocesamiento.
6. Identificar la primera unidad de trabajo pendiente.
7. Reanudar desde esa unidad, actualizando los puntos de control a medida que se confirmen nuevos resultados.

La aplicación deberá implementar un comportamiento idempotente: repetir una operación de recuperación o reanudación no deberá duplicar PDFs, pestañas, registros ni otros resultados de una misma unidad de trabajo.

## F.10. Criterios de aceptación

1. **Insumo eliminado durante la ejecución:** la aplicación detiene de forma controlada el procesamiento dependiente, registra el incidente y conserva el último punto de control confirmado.
2. **Insumo restaurado sin cambios:** después de validar existencia, acceso, permisos y huella coincidente, la aplicación permite reanudar desde el primer punto pendiente.
3. **Insumo restaurado con modificaciones:** la aplicación detecta la diferencia de huella, bloquea la reanudación automática y solicita revisión.
4. **Apagado inesperado:** al abrir nuevamente la aplicación, recupera el estado persistido, valida los recursos y determina si puede dejar la ejecución lista para reanudar.
5. **PDF ya generado:** si está completo, validado y asociado a la ejecución, se conserva y no se genera un duplicado.
6. **Pestañas Excel ya generadas:** las pestañas completas y válidas se conservan; la reanudación continúa con las pendientes sin duplicarlas.
7. **Resultado temporal incompleto:** no se marca como completado; se descarta o regenera de forma controlada.
8. **Reanudación repetida:** ejecutar nuevamente la acción de reanudación no duplica resultados ya confirmados.
9. **Recurso aún no disponible:** la ejecución permanece detenida y no permite continuar hasta que las validaciones requeridas sean satisfactorias.
10. **Cancelación:** si el usuario cancela la ejecución interrumpida, el estado queda registrado como CANCELADO y no se reanuda automáticamente en una apertura posterior.

## F.11. Regla general

La aplicación deberá priorizar la integridad de los datos y la trazabilidad sobre la continuidad inmediata del procesamiento. Ante cualquier duda sobre la identidad de un insumo o la validez de un resultado, deberá detener la reanudación automática y solicitar revisión. La regla principal es reanudar desde el último punto confirmado, conservar lo válido y no duplicar resultados.

## Anexo H. Lectura y llenado de los dos consolidados (versión 0.16)

Este anexo define cómo se lee cada archivo, cómo se cruza y cómo se escribe
el resultado. Es la referencia para implementar las fases 1 y 2.

### H.1 Principio general

La aplicación lee los dos libros **una sola vez**, calcula todo en memoria y
escribe **una sola vez**. No filtra filas, no reordena, no crea hojas y no
modifica ninguna celda fuera de las columnas CUOTA MENSUAL y TOTAL MENSUAL
POLIZA de las filas de póliza.

### H.2 Prueba de fidelidad, obligatoria antes de escribir

Un archivo `.xlsx` no es un archivo: es un paquete con decenas de partes
internas. Al guardar, la librería reescribe el paquete completo, y lo que
sobreviva depende de su fidelidad, no de lo que tocamos.

El libro del analista recibido tiene 32 hojas, 11 hojas con comentarios y
410 bloques de formato condicional. Eso es exactamente lo que se puede
perder en un guardado.

Antes de implementar la escritura:

1.  Abrir el libro real y guardarlo **sin cambios**.
2.  Comparar original contra resultado: valores, formatos, combinaciones,
    cantidad de comentarios, cantidad de bloques de formato condicional, una
    hoja por una.
3.  Si no hay diferencias, la librería queda aprobada.
4.  Si hay diferencias, se cambia la estrategia de escritura a una que
    modifique solo las celdas necesarias y deje el resto del paquete
    intacto.

La prueba se hace sobre copias y su resultado se registra. Ninguna versión
se considera lista sin esa prueba.

### H.3 Ubicación de columnas por nombre

-   Las columnas se buscan por el texto de la cabecera de la fila 1,
    normalizando espacios, mayúsculas y tildes.
-   **Nunca por posición**: el archivo real no tiene las mismas columnas en
    todas las hojas.
-   Si una columna obligatoria no aparece, el proceso no arranca y el
    mensaje nombra el archivo, la hoja y la columna faltante.
-   Las columnas adicionales que existan a la derecha se ignoran.

### H.4 Lectura y armado del índice

-   Se leen todas las filas de la hoja, incluidas las ocultas. Un filtro de
    Excel no esconde filas del lector: las marca como ocultas y se leen
    igual. La aplicación **no limpia ni modifica el filtro**.
-   La cédula puede venir vacía en las filas de continuación, por celdas
    combinadas. Cuando la celda de cédula está vacía se usa la última cédula
    leída.
-   Se arma un índice `(cédula, número de póliza) → lista ordenada de
    posiciones`, con el valor de CUOTA MENSUAL de cada una.
-   Se registra aparte la cantidad de filas leídas y se compara con el rango
    usado de la hoja. Si no coincide, se informa.

### H.5 Reglas del cruce

**H.5.1 Qué es una fila de póliza.** La columna `# PÓLIZA` contiene un
número. Si contiene texto, la fila es de otro concepto y no se toca.

**H.5.2 Orden de escritura.** Se recorre el Consolidado 2 por bloques de
cédula y, dentro del bloque, por número de póliza. Los valores de cuota se
asignan en el orden de aparición de cada grupo en el Consolidado 1.

**H.5.3 Cantidades distintas.** Si el Consolidado 2 tiene una sola fila y el
Consolidado 1 varias, se escribe la suma (Anexo C.6). Si el Consolidado 2
tiene más filas, se deja ese grupo sin modificar, se registra el motivo con el
archivo, la hoja, la fila y la persona, y la corrida continúa con el
siguiente grupo.

**H.5.4 El riesgo asegurado no es llave.** Se midió sobre los archivos
reales: de 241 grupos comunes en los meses emparejados correctamente, el
valor de RIESGO ASEGURADO coincide entre los dos archivos en 213 casos y
difiere en 28, por truncamientos de texto, orden de nombres o datos
realmente distintos. Por eso el riesgo no se usa para cruzar ni para
decidir. Se registra en la bitácora cuando difiere, y nada más.

**H.5.5 Conflictos.** Una celda de póliza vacía o en cero se completa con el
valor del Consolidado 1, siempre que el grupo tenga la misma cantidad de filas
en los dos archivos (Fase 2, paso 7). Si la celda ya tiene un valor distinto
de cero y no coincide con el del Consolidado 1, no se sobrescribe: se deja ese
grupo sin modificar, se registra el motivo con el archivo, la hoja, la fila,
la persona, la póliza y los dos valores, y la corrida continúa con el
siguiente grupo.

**H.5.6 El paquete escrito tiene que seguir siendo un libro válido.** Antes de
reemplazar el archivo se valida el libro temporal contra el esquema de Excel. La
validación cubre las hojas: si una hoja queda fuera de esquema —un elemento en el
orden que no corresponde, un contador que no coincide— la escritura se rechaza, se
avisa con el nombre de la hoja y el original queda intacto. No se rechaza por avisos
que el libro ya traía antes de la corrida, como los de los comentarios: un archivo
que el analista abre sin problemas en Excel no puede quedar bloqueado por ruido del
validador. Los avisos preexistentes se registran una vez en la bitácora para que se
sepa que están y que no son de la escritura.

**H.5.6 Filas sin correspondencia.** La planilla define **qué se procesa**:
las cédulas y pólizas que contiene son las que se van a completar. El
Consolidado 1 es solo la fuente de los valores.

-   Si una fila de póliza de la planilla no encuentra su dato en el
    Consolidado 1, **se salta y se registra en la bitácora**: "no se
    encontró el dato de la fila N (cédula X, póliza Y) en el Consolidado
    1". No detiene el proceso y no se inventa el valor.
-   Si el Consolidado 1 contiene pólizas que la planilla no incluye, **no es
    un error ni un faltante**: la analista decide a quién corresponde. No se
    reporta y no se agregan filas.
-   La aplicación **nunca agrega filas, cédulas ni pólizas** a la planilla.
    Solo completa celdas que ya existen.

### H.6 Escritura

-   Se escribe el valor exacto, con todos sus decimales. No se redondea.
-   El formato de la celda no se modifica.
-   El total del grupo se escribe una sola vez, en la celda superior
    izquierda del rango, y el rango se combina verticalmente. El contenido
    es una fórmula con su resultado en caché, no un número suelto
    (Anexo C.7).
-   Si el rango ya está combinado exactamente como se necesita, se deja como
    está. No se descombina nunca.
-   Correr el proceso dos veces sobre la misma hoja no duplica valores ni
    vuelve a combinar.

### H.7 Verificación después de escribir

Al terminar, la aplicación recorre el resultado y comprueba, por grupo:

1.  Que cada celda de cuota escrita coincida con la del Consolidado 1.
2.  Que el total del grupo sea la suma de sus cuotas.
3.  Que el rango combinado abarque exactamente las filas del grupo.
4.  Que ninguna celda fuera de las dos columnas haya cambiado.

Si alguna comprobación falla, se informa y no se declara el proceso como
terminado.

### H.8 Criterios de aceptación

1.  **Sin la hoja configurada:** el proceso no arranca y nombra el archivo y
    la hoja.
2.  **Hoja con columnas corridas:** el proceso las ubica por nombre y no
    falla.
3.  **Hoja con una columna extra a la derecha:** se ignora y el proceso
    termina bien.
4.  **Póliza con tres filas en el Consolidado 1:** se llenan las tres cuotas
    y el total aparece una sola vez, en la celda combinada.
5.  **Fila que no es póliza:** queda exactamente igual.
6.  **Póliza con una sola fila:** el total es igual a la cuota.
7.  **Archivo bloqueado:** el proceso se pausa, y al cerrarlo y dar play
    continúa sin perder nada.
8.  **Celda con un valor distinto de cero:** ese grupo queda sin modificar, se
    registra el motivo con el archivo, la hoja, la fila y la persona, y la
    corrida continúa con los demás grupos hasta terminar.
9.  **Segunda ejecución:** no cambia nada respecto de la primera.
10. **Sin carpeta de salida:** el Consolidado 2 queda completo y el estado
    dice "terminado sin PDFs".


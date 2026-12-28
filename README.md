# FonPrebel — notificaciones de pago a jubilados

Aplicativo de escritorio para Windows que automatiza el proceso mensual de notificaciones de pago a los jubilados de FONPREBEL: lee la BASE consolidada y la PLANILLA del analista, completa la PLANILLA, genera un PDF por jubilado, lo envía por correo con Outlook web y deja un informe en Excel de quiénes fueron notificados y quiénes no.

- Lee la BASE consolidada (una hoja por mes) y la PLANILLA en Excel.
- Completa en la PLANILLA las cuotas de cada póliza y su total.
- Genera un PDF por jubilado, cifrado con su cédula.
- Envía cada PDF por correo, uno por uno, con Outlook web.
- Produce el informe de notificaciones del mes.

No es un bot desatendido: un analista opera la aplicación y confirma los pasos entre fases.

**Público de este documento**: alguien que llega por primera vez al proyecto y necesita orientarse sin leer todo el código.

---

## Contenido

1. [Qué es](#1-qué-es)
2. [Stack y requisitos](#2-stack-y-requisitos)
3. [Cómo compilar y ejecutar](#3-cómo-compilar-y-ejecutar)
4. [Cómo correr las pruebas](#4-cómo-correr-las-pruebas)
5. [Estructura del proyecto](#5-estructura-del-proyecto)
6. [El proceso en cinco fases](#6-el-proceso-en-cinco-fases)
7. [Dónde quedan los archivos](#7-dónde-quedan-los-archivos)
8. [Configuración y datos locales](#8-configuración-y-datos-locales)
9. [La bitácora](#9-la-bitácora)
10. [Outlook web](#10-outlook-web)
11. [Convenciones del código](#11-convenciones-del-código)
12. [La especificación y el registro de tareas](#12-la-especificación-y-el-registro-de-tareas)
13. [La revisión (RDD)](#13-la-revisión-rdd)
14. [Problemas frecuentes](#14-problemas-frecuentes)
15. [Dónde mirar](#15-dónde-mirar)

---

## 1. Qué es

El proceso mensual, hoy manual, es así: la operación arma la BASE consolidada con una hoja por mes; el analista prepara la PLANILLA de cobros; hay que completar en la PLANILLA las cuotas de cada póliza, armar una cuenta de cobro en PDF por jubilado, enviarla por correo y reportar quiénes quedaron notificados.

La aplicación hace ese recorrido completo, pero con el analista al mando:

- **No arma la BASE**: recibe la consolidada por la operación, la lee y no la modifica.
- **Sí completa la PLANILLA**, con un respaldo del archivo antes de escribir y la posibilidad de deshacer.
- Las dos últimas etapas (PDFs y correos) son **opcionales**: si falta la carpeta de salida o el correo, el proceso corre hasta donde pueda y dice exactamente dónde se detuvo.
- Todo queda registrado: el historial de lotes en una base local SQLite y la bitácora en archivos de texto diarios.

## 2. Stack y requisitos

| Componente | Elección |
|---|---|
| Plataforma | C# / .NET 8 LTS (`net8.0-windows`) |
| Interfaz | WPF con el paquete **WPF-UI** (aspecto Fluent), patrón MVVM |
| Base de datos | SQLite local con **EF Core** (consultas en LINQ, sin SQL en texto) |
| Excel | **OpenXml SDK**, lectura y escritura con fidelidad al libro original |
| PDFs | **PdfSharpCore**, con cifrado (la contraseña es la cédula) |
| Correo | **Playwright** con Microsoft **Edge** sobre Outlook web (no hay SMTP) |
| Bitácora | **Serilog**, archivos `.log` diarios |

Requisitos para compilar y correr:

- **Windows** (la aplicación es WPF y usa DPAPI de Windows para las credenciales).
- **SDK de .NET 8** para compilar y para correr las pruebas. Para usar la aplicación sin SDK existe el paquete publicado autocontenido (ver más abajo).

## 3. Cómo compilar y ejecutar

Desde la raíz del repositorio:

```bat
dotnet build Fonprebel.sln
```

Para abrir la aplicación en un solo paso (compila, cierra una instancia viva si la hay y arranca):

```bat
run.bat
```

También se puede arrancar con `dotnet run --project src/FonPrebel`. Para generar el paquete que se lleva a una máquina sin SDK:

```bat
publicar.bat
```

Ese script deja la carpeta `publish\FonPrebel` (lista para ejecutar) y el comprimido `publish\FonPrebel-win-x64.zip`.

La solución tiene tres proyectos:

| Proyecto | Qué es |
|---|---|
| `src/FonPrebel` | La aplicación de escritorio |
| `tests/FonPrebel.Tests` | Las pruebas (xUnit) |
| `tools/FonPrebel.Ensayo` | Herramienta de consola para **ensayar el llenado** de la PLANILLA sin la interfaz: sin bandera solo informa qué escribiría, con `--escribir` escribe pidiendo confirmación. Se invoca con `ensayo.bat "ruta de la BASE" "hoja" "ruta de la PLANILLA" "hoja"` |

## 4. Cómo correr las pruebas

```bat
dotnet test Fonprebel.sln
```

La suite completa tiene hoy **1.496 pruebas** y tarda **alrededor de tres minutos**. Es la comprobación estándar de todo cambio.

Se puede correr un área sola con un filtro por espacio de nombres, por ejemplo:

```bat
dotnet test Fonprebel.sln --filter "FullyQualifiedName~FonPrebel.Tests.Execution"
```

Áreas útiles: `Execution` (la pantalla y la corrida), `History`, `Configuration`, `Logging`, `Outlook` (el envío de correos y la sesión), `Pdf`, `Presentation`.

## 5. Estructura del proyecto

La aplicación está en capas sencillas (inspiradas en Clean Architecture, sin complejidad de más):

```
src/FonPrebel/
├── Domain/           Las entidades y reglas del negocio, sin dependencias técnicas
├── Application/      Los casos de uso y servicios del proceso (fases, cálculo del llenado, reportes)
├── Infrastructure/   Lo técnico: base SQLite, Excel, PDFs, correo con Edge, bitácora, credenciales
└── Presentation/     Las pantallas WPF (vistas y view-models, sin lógica de negocio)
tests/FonPrebel.Tests/   Las pruebas, organizadas por área
tools/FonPrebel.Ensayo/  El ensayo por consola del llenado
Specs/                   La especificación vigente y el histórico de versiones
docs/                    La documentación del proyecto
odd/                     El registro de tareas y decisiones del trabajo
```

Responsabilidad de cada capa:

- **Domain**: qué es un lote, una ejecución, un destinatario; los estados y sus transiciones.
- **Application**: la orquestación de las cinco fases, el cálculo del llenado de la PLANILLA, el informe de notificaciones y los servicios de la pantalla.
- **Infrastructure**: EF Core y SQLite, el lector y escritor de Excel, el generador de PDFs, el navegador Edge con Playwright, los archivos de bitácora y el cifrado DPAPI.
- **Presentation**: las secciones de la interfaz (Ejecución, Historial y reportes, Logs, Configuración, Métricas, Conexiones) con MVVM.

## 6. El proceso en cinco fases

Cada corrida abre **un lote** con su código (`LOT-048`, por ejemplo), guarda la huella de cada insumo y deja una fila por fase con su estado. Un solo botón de play conduce la corrida: inicia el proceso y, cuando el lote queda esperando envío, el mismo botón pasa a «Enviar correos».

1. **Lectura y validación de los dos insumos.** Abre la hoja configurada de la BASE y la de la PLANILLA, comprueba que existan y que tengan las columnas esperadas, y cuenta las filas de póliza. Es de solo lectura: no toca ningún archivo.
2. **Cruce y llenado de la PLANILLA.** Cruza las dos hojas por cédula + número de póliza, escribe las cuotas en las filas de póliza y asegura el total del grupo como fórmula con su resultado. Un grupo con incongruencia se deja intacto, se registra y la corrida sigue con los demás. Antes de escribir respalda el archivo y pide confirmación; después verifica lo escrito y reemplaza el archivo en un solo paso.
3. **Generación de PDFs.** Un PDF por jubilado con sus rubros en dos tablas, cifrado con la cédula. Se guarda en la carpeta de PDFs de la corrida. Un jubilado con datos incompletos no recibe documento: queda registrado con su motivo y la fase informa cuántos quedaron sin documento.
4. **Envío por correo.** Cada PDF sale en un correo individual al correo del jubilado, uno por uno, en segundo plano. Cada destinatario queda en la base en el momento: Pendiente, Enviando, Enviado o Fallido con su motivo. Un fallo no frena la tanda; si la sesión de Outlook se cae, reintenta y, si tras dos intentos no recupera, detiene el lote dejándolo reanudable.
5. **Informe de notificaciones.** Al terminar el envío **arranca sola**: primero hace el segundo intento automático de los que quedaron Fallidos o Inciertos y después genera el Excel del informe, con dos hojas («Notificados» y «No notificados», esta última con el motivo). Lo que no salió ni en el segundo intento se reporta con la frase «no se pudo enviar después del segundo intento». Existe además un reintento manual (tercer intento) con aviso de que puede duplicar un correo. La cabecera de cada hoja lleva el lote, el mes de los datos («Datos de:»), la fecha de ejecución («Ejecutado el:») y el correo desde el que salieron («Enviado desde:»).

Al terminar la corrida, la pantalla de Ejecución conserva el resultado; los anillos y el progreso general vuelven a cero cuando el analista empieza otra corrida o cancela y deshace.

## 7. Dónde quedan los archivos

La **carpeta de salida** que el analista configura es la **raíz**, y la aplicación crea dentro cuatro carpetas, cada una con la estructura `<AÑO>\MES EN LETRAS\DÍA\` de la fecha en que empezó la ejecución:

| Carpeta | Qué guarda |
|---|---|
| `PDFs\` | Los PDF del lote, en `<raíz>\PDFs\<AÑO>\MES\DÍA\LOT-NNN\` |
| `Respaldo\` | La copia del Excel de insumos antes de editarla, una por lote, con el nombre del archivo original y el código del lote al final |
| `Reportes\` | El Excel de la Fase 5: `Informe de notificaciones LOT-NNN.xlsx` |
| `Logs\` | La bitácora (**carpeta oculta**), por día y sin carpeta de lote |

Detalles que conviene saber:

- El **código del lote** es un consecutivo único con el prefijo `LOT-` y tres dígitos (`LOT-048`), independiente de la fecha: identifica el lote sin confundirlo con el período ni con el día de la ejecución.
- Los **descartados** viven dentro de su propia carpeta general: los PDF descartados en `PDFs\Descartados\…` y las copias de logs vaciados en `Logs\Descartados\…`.
- Sin carpeta de salida configurada, la raíz es `%LOCALAPPDATA%\FonPrebel\Salida\` con la misma estructura.
- La ruta de reportes es **opcional**: si se configura, la aplicación crea siempre la subcarpeta `Reportes` dentro de la carpeta indicada.
- Los archivos **que ya están en disco no se mueven ni se renombran**: la estructura aplica a lo nuevo.
- La aplicación **no borra nada**: al cancelar y deshacer, restaura la PLANILLA desde su respaldo y mueve los PDFs de esa corrida a `Descartados`.

## 8. Configuración y datos locales

Todo lo que la aplicación guarda vive en los datos locales del usuario:

```
%LOCALAPPDATA%\FonPrebel\
├── Database\FonPrebel.db   La base SQLite (configuración, lotes, ejecuciones, historial)
├── Salida\                 La salida por omisión cuando no hay carpeta configurada
└── Edge\Outlook\           El perfil propio de Edge para la sesión de Outlook web
```

No hay archivo `.env`: la configuración vive en la base SQLite y se edita desde la pantalla **Configuración**, que tiene cuatro tarjetas:

| Tarjeta | Qué se configura |
|---|---|
| **Correo y credenciales** | El correo de envío y la copia visible (CC), opcional. Desde la 0.73 el campo de contraseña no se muestra: el ingreso a Outlook es manual en la ventana de Edge (la clave guardada se conserva, pero ya no se pide). Los campos de proxy también viven acá, opcionales. Sin correo activo la fase de envío queda inactiva |
| **Lectura de la BASE y completado de la PLANILLA** | La ruta de la BASE y su hoja, la ruta de la PLANILLA y su hoja |
| **Carpetas de PDFs y Reportes de salida** | La carpeta de salida (raíz), la carpeta donde se guardan los reportes y la carpeta de descartados, todas opcionales. La ruta de la bitácora aparece como dato de **solo lectura**: la crea y la mantiene la aplicación |
| **Intervalos y concurrencia** | El intervalo de la verificación automática de conexiones, por omisión **2 minutos** |

La contraseña del correo, cuando exista, **se guarda cifrada con DPAPI** de Windows antes de ir a la base: nunca en texto claro, ni en la base, ni en pantalla, ni en la bitácora. Desde la 0.73 el ingreso es manual y la contraseña no se pide en pantalla (la clave almacenada se conserva). El botón Guardar de la pantalla valida cada campo en el momento: una ruta que no existe deja el campo en rojo con su motivo y el guardado no se completa.

Para dejar la base en ceros: cierra la aplicación, borra el archivo `FonPrebel.db` y vuelve a abrirla — la base se crea de nuevo sola, desde las migraciones, al iniciar.

## 9. La bitácora

La bitácora son **tres archivos por día**, dentro de la carpeta `Logs` de la raíz de salida, con una carpeta por día (`<AÑO>\MES EN LETRAS\DÍA\`):

| Archivo | Qué registra |
|---|---|
| `ejecucion.log` | Todo el flujo en orden: lo que se mira para reconstruir qué pasó |
| `errores.log` | Solo fallas de la aplicación. Que esté vacío significa que la aplicación funcionó bien |
| `inconsistencias.log` | Solo incongruencias de datos entre la BASE y la PLANILLA, con archivo, hoja, fila, persona y motivo. Es el que se revisa para decidir qué corregir |

- La carpeta `Logs` es **oculta**, para que no se mezcle con los PDFs en el Explorador.
- La pantalla **Logs** muestra los tres archivos del día y permite **elegir otro día** con un selector de fecha (con botón «Volver a los logs de hoy»).
- **Antes de vaciar un log se guarda una copia** con la hora en el nombre, en `Logs\Descartados\…`, y el propio log deja constancia de la hora en que se pidió el borrado.
- Los días ya escritos con la estructura antigua (`AAAA-MM-DD`) se siguen leyendo donde quedaron.

La bitácora **no registra contraseñas ni secretos**, y tampoco direcciones de correo, asuntos ni cuerpos de mensaje: nada del contenido de los correos.

## 10. Outlook web

El envío de correos no usa SMTP: la aplicación maneja **Outlook web con Microsoft Edge y Playwright**.

- Usa **su propio perfil de Edge**, aparte del Edge personal del usuario, en `%LOCALAPPDATA%\FonPrebel\Edge\Outlook`. Por eso la **sesión de Outlook es persistente**: si el analista ya inició sesión, los envíos y las comprobaciones corren en segundo plano, sin abrir ventana ni robar el foco.
- **La cuenta con la que se inicia sesión en el perfil de Edge de la aplicación es la que usa para enviar.** La regla es una sola:
  - Si la sesión de Outlook **ya es la cuenta configurada**, la aplicación la acepta **sin abrir ventana** y todo corre en segundo plano.
  - Si es **otra cuenta** (o no hay sesión, caducó o pide verificación en dos pasos), se muestra primero un **modal de confirmación** («Iniciar sesión en Outlook», con **Continuar** / **Cancelar**). Al continuar se **abre Edge visible** en Outlook y se espera **sin límite de tiempo** a que la persona inicie sesión (con el doble factor, en esa ventana).
  - Cuando la página ya muestra el buzón, la aplicación pregunta «¿Ya iniciaste sesión con <correo configurado>?» (**Sí** / **No**). Con **Sí** **valida la cuenta** —por el nombre del buzón del título (en español o inglés), o por el correo del menú de la cuenta o de las cookies de la sesión—: si coincide se registra y **cierra Edge**; si es **otra cuenta** avisa y se detiene; y si **no se puede comprobar** avisa («No se pudo comprobar la cuenta de la sesión…»), **no** registra y sigue esperando. Con **No** sigue esperando sin volver a preguntar.
  - **El idioma de Outlook debe ser español o inglés**: con otro idioma la aplicación no puede leer el nombre del buzón y lo dice en la bitácora y en la leyenda de Conexiones.
  - Antes de usar una sesión para enviar, la aplicación vuelve a mirar el buzón: si muestra otra cuenta, **no se envía**.
  - Después de registrada la cuenta, la sesión queda activa y la aplicación **cierra Edge**; las siguientes corridas ya no abren ventana.
- **No se usa una ventana de incógnito**: allí la sesión no se conserva y habría que autenticarse con la clave y la verificación en dos pasos **en cada corrida**, que es justo lo que el perfil propio evita.
- La aplicación **prepara sola su perfil de Edge** la primera vez (sin pantalla de bienvenida ni importación) y, si la pantalla de bienvenida de Edge llega a aparecer, **la cierra sola** y sigue con el ingreso.
- Si Outlook pide **verificación en dos pasos** o una comprobación de identidad, la ventana de Edge se abre y **espera sin límite de tiempo** a que el analista la complete; luego la corrida sigue sola. «Comprobar conexión» nunca abre el navegador: si la sesión no está confirmada, lo dice y ofrece el ingreso manual; los botones «Comprobar conexión» e «Iniciar sesión de nuevo con la cuenta configurada» quedan siempre habilitados al terminar cualquier operación.
- **La aplicación ya no automatiza** el cierre de sesión de Microsoft ni el ingreso con contraseña y doble factor: cuando la sesión no es la cuenta configurada, abre la ventana y la persona inicia sesión una vez. El botón **«Iniciar sesión de nuevo con la cuenta configurada»** (Conexiones → tarjeta del Correo) usa ese mismo camino manual.
- La pantalla **Conexiones** valida la conexión del correo de verdad, automáticamente cada intervalo (2 minutos por omisión) y a mano con «Comprobar conexión». Si la sesión está confirmada y vigente, la **verificación automática no abre el navegador**: lee el estado guardado; la comprobación manual y la del envío **sí comprueban de verdad**. El interruptor **«Verificar la conexión automáticamente»** (Configuración → Intervalos) apaga el ciclo automático por completo: quedan la comprobación manual y la del envío.

## 11. Convenciones del código

Reglas que se aplican en todo el repositorio:

- **Ningún archivo de código supera las 400 líneas** (excepciones: migraciones, código de diseñador, documentación y recursos).
- **Sin SQL en texto**: todas las consultas van con EF Core y LINQ.
- **Sin paquetes NuGet nuevos** sin que sea una decisión registrada en la especificación.
- **Sin archivo `.env`**: la configuración vive en la base.
- **Los textos de la interfaz, los comentarios y la documentación van en español**, claro y tuteado, sin tecnicismos innecesarios.
- **Nada de secretos en el código ni en la bitácora**: la contraseña del correo se guarda cifrada con DPAPI y la bitácora no registra direcciones de correo, asuntos ni cuerpos.
- La UI nunca se congela: el trabajo pesado corre en segundo plano y se puede cancelar de forma segura.

## 12. La especificación y el registro de tareas

- **`Specs/especificacion-fon-prebel.md`** es la **fuente de la verdad**: todo requisito y toda decisión viven ahí. Hoy es la versión **0.74**.
- **`Specs/historico/`** guarda cada versión anterior congelada, con su número.
- **`odd/tasks/fonprebel-app.md`** es el **registro de tareas y decisiones**: qué se pidió, quién lo decidió y con qué evidencia se cerró.

El flujo de trabajo es: cambio → si cambia una regla, primero la especificación (con permiso del analista) → código con sus pruebas → commit → revisión. Nadie completa puntos pendientes de la especificación suponiendo: lo que no está definido queda como pendiente.

## 13. La revisión (RDD)

Todo cambio que entra al repositorio pasa por una **compuerta de riesgo** que decide si pide una **revisión nativa** adicional antes de cerrarse. El nivel de riesgo **por omisión es medio**: los cambios de seguridad, de persistencia o de la máquina de estados piden revisión, y los cambios menores de texto o de presentación pueden no pedirla. La revisión corre con la suite completa y su veredicto (aprobado o rechazado, con sus motivos) queda registrado en el log del documento de tareas.

## 14. Problemas frecuentes

| Síntoma | Qué pasa y qué hacer |
|---|---|
| Outlook pide verificación en dos pasos o «Compruebe su identidad» | Es esperado: la ventana de Edge queda abierta **esperando al analista**, sin límite de tiempo. Completa el método y la corrida sigue sola |
| La sesión de Outlook está con otra cuenta | La aplicación lo detecta (compara la cuenta con la que se inició sesión) y, al iniciar la corrida, **descarta la sesión y abre Edge** para que inicies sesión con el correo configurado; también puedes forzarlo con **«Iniciar sesión de nuevo con la cuenta configurada»** |
| El correo no abre ninguna ventana de Edge | La comprobación o el envío no pudo abrir el navegador sobre el perfil propio de la aplicación. El mini-log de la tarjeta del correo dice el motivo: **«Hay otra ventana de Edge usando el perfil de la aplicación.»** (ciérrala y vuelve a pulsar «Comprobar conexión»), **«No se encontró Edge en este equipo.»** (instala Microsoft Edge) o **«El perfil de Edge no se pudo abrir.»** (vuelve a intentarlo con «Comprobar conexión» o con «Iniciar sesión de nuevo con la cuenta configurada»); el detalle técnico queda en `errores.log` |
| La aplicación avisa que un archivo está abierto | La fase 1 se pone en pausa con el nombre del archivo: ciérralo en Excel y vuelve a pulsar el play. La aplicación no aborta |
| La aplicación no deja empezar y la leyenda habla de rutas cruzadas | El Consolidado 1 y el Consolidado 2 apuntan al mismo archivo o a la misma hoja. Corrige las rutas en Configuración |
| La leyenda dice que las hojas no son del mismo mes | La hoja de la BASE y la de la PLANILLA deben ser del mismo período. Revisa las hojas elegidas en Configuración |
| El play sigue inactivo con todo configurado | Revisa los avisos de la pantalla de Ejecución: suelen nombrar el archivo, la hoja o la columna exacta que falta |
| La pantalla pide limpiar la PLANILLA antes de empezar | La PLANILLA debe llegar con las celdas de cuota y total vacías: las llena la propia Fase 2. Ese aviso solo aplica a una corrida que empieza de cero |
| Quiero dejar la base en ceros | Cierra la aplicación, borra `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` y vuelve a abrirla: la base se recrea sola desde las migraciones |

## 15. Dónde mirar

- **[docs/README.md](docs/README.md)** — el mapa de la documentación: por dónde empezar, las features, las decisiones (ADR) y los runbooks de operación.
- [`Specs/especificacion-fon-prebel.md`](Specs/especificacion-fon-prebel.md) — la especificación vigente (fuente de la verdad). El archivo `docs/00-mapa-de-la-documentacion.md` quedó reemplazado por el mapa actual.
- [`odd/tasks/fonprebel-app.md`](odd/tasks/fonprebel-app.md) — el registro de tareas y decisiones del trabajo.
- [`docs/guia-instalacion.md`](docs/guia-instalacion.md) — instalación y publicación en otra máquina.
- [`docs/glossary.md`](docs/glossary.md) — el glosario: qué es la BASE, la PLANILLA, un lote, una huella.

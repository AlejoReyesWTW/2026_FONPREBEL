# Guía de instalación y primera puesta en marcha

> Jerarquía documental y punto de entrada: [`docs/00-mapa-de-la-documentacion.md`](00-mapa-de-la-documentacion.md).

Aplicativo de escritorio de Fon Prebel (WPF, .NET 8, win-x64). Esta guía cubre cómo
generar el publicado autocontenido, cómo llevarlo a la máquina del trabajo y qué
hay que configurar la primera vez.

Estado: **borrador en construcción**. Las fases 1 y 2 —leer la BASE y completar la
PLANILLA— se ejecutan desde Ejecución; las fases 3 a 5 (PDF, correo e informe)
todavía no están implementadas (tareas B4 a B7 del documento de tareas).

## 1. Qué necesita la máquina de destino

- Windows 10 u 11, 64 bits.
- Permiso de **lectura** en el archivo de la BASE y en el de la PLANILLA, y permiso
  de **escritura** en el de la PLANILLA, porque la fase 2 lo modifica. Hoy el proceso
  lee la BASE y completa la PLANILLA desde Ejecución; la carpeta de PDFs de salida se
  escribe recién en la fase 3, que todavía no está implementada. Las rutas son
  locales en esta etapa (apartado 1.1 del spec, S42).
- Una cuenta de correo utilizable para los envíos (pendiente de confirmar con TI).
- **No necesita** el SDK de .NET, ni Visual Studio, ni permisos de administrador.

## 2. Generar el publicado (máquina de desarrollo)

Desde la raíz del repositorio, con el SDK de .NET 8 instalado:

```bat
publicar.bat
```

o, si se prefiere PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File tools/publicar.ps1
```

Genera dos cosas:

- `publish\FonPrebel\` — carpeta lista para ejecutar.
- `publish\FonPrebel-win-x64.zip` — el paquete que se copia a la otra máquina.

El script cierra una instancia viva antes de compilar (en Windows una instancia abierta
bloquea el DLL) y verifica que el runtime viaje adentro: si falta `hostfxr.dll`,
`coreclr.dll` o `e_sqlite3.dll`, falla en vez de entregar un paquete incompleto.

`publish/` está ignorado por git: es salida de compilación, no se versiona.

## 3. Instalar en la máquina del trabajo

1. Copiar `FonPrebel-win-x64.zip` (por red, USB o el medio que autorice TI).
2. Descomprimir en una carpeta local, por ejemplo `C:\FonPrebel`.
3. Ejecutar `FonPrebel.exe`.

Notas:

- Es **portátil**: no se instala en `Program Files`, no escribe en el registro y no
  requiere administrador. Desinstalar es borrar la carpeta de la aplicación; los
  datos **no** se borran con eso: quedan en `%LOCALAPPDATA%\FonPrebel` (base,
  configuración y bitácoras). Para dejarla limpia del todo hay que borrar también
  esa carpeta.
- El ejecutable **no está firmado**, así que Windows puede mostrar el aviso de
  SmartScreen la primera vez ("Más información" → "Ejecutar de todas formas"). Si TI
  exige un binario firmado, eso se resuelve con un certificado de firma de código y
  queda fuera de este alcance.
- Todavía **no hay instalador** (`.msi`/`.msix`): la política de TI sobre instaladores
  y permisos es un pendiente del spec (§5.5). El publicado portátil es la alternativa
  mientras eso no esté definido.

## 4. Dónde guarda los datos

Todo queda en el perfil de Windows del usuario que ejecuta la aplicación:

- Base SQLite: `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db`
- Logs: `%LOCALAPPDATA%\FonPrebel\Logs\<fecha>\execution.log`, `errors.log` e `inconsistencias.log`
- Salida del Excel final: carpeta local `Salida/` (ubicación exacta pendiente, §5.7)

**Nada de eso viaja con la aplicación.** Copiar la carpeta a otra máquina no copia la
configuración: se carga una vez en cada máquina.

## 5. Primera puesta en marcha

En la máquina donde están los dos archivos insumo:

1. Abrir **Configuración**.
2. Cargar la ruta de la BASE y la de la PLANILLA, cada una con su hoja. De forma
   opcional: el correo (servidor, puerto, seguridad, remitente, proxy y tiempo de
   espera), la carpeta de PDFs de salida y los datos de acceso de SharePoint. Cada
   campo se habilita con el lápiz; al editar una ruta la aplicación comprueba en
   el acto que exista y que se pueda leer o escribir, con el indicador dentro del campo.
3. La tarjeta **Credenciales** se retiró en la versión 0.17 (S35): no hay contraseña de
   correo que registrar en pantalla. Los datos de acceso son el **Tenant ID** y el
   **Client ID**, dentro de la tarjeta SharePoint, vacíos hasta que TI los entregue.
4. Guardar. El botón está inactivo hasta que cambie algún valor. Si falta algún
   obligatorio, la aplicación avisa con un diálogo que la información se guarda pero no
   alcanza para ejecutar el aplicativo.
5. Ir a **Conexiones** y usar "Comprobar conexión" en la tarjeta *Archivos alojados en:
   local* (o *…: SharePoint* cuando corresponda): debe responder si las rutas
   configuradas —las de los dos insumos y, si está cargada, la de PDFs— existen y se
   pueden leer. El rechequeo automático corre cada 2 minutos por omisión; el intervalo
   se cambia en Configuración.
6. **INICIAR**, en Ejecución, se habilita cuando están las dos rutas de insumo con su
   hoja. Al pulsarlo lee la hoja de la BASE y la de la PLANILLA, cuenta las filas,
   calcula el llenado, pide confirmación y escribe; muestra el avance de las fases 1 y 2.
   Las fases 3 a 5 todavía no están implementadas.

## 6. Si algo falla

- **"No se puede abrir FonPrebel.dll… bloqueado por .NET Host"** al compilar: quedó una
  instancia viva. `run.bat` la cierra solo; si se compila desde Visual Studio, cerrar la
  ventana de la aplicación antes.
- **La comprobación de conexión dice "Sin comprobar"**: falta configurar esa ruta.
  El motivo aparece debajo del estado.
- **La comprobación dice "No responde"**: la ruta existe en la configuración pero no se
  puede abrir con el usuario actual; revisar permisos del recurso compartido.
- Los detalles de una falla de la aplicación quedan en `errors.log` y las
  incongruencias de datos en `inconsistencias.log`; la pantalla **Logs** muestra las
  tres bitácoras sin salir de la aplicación.

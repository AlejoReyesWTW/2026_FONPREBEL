using System.IO;

namespace FonPrebel.Application.Validation;

/// <summary>
/// Reglas de las rutas de archivo y carpeta de la pantalla Configuración (§1.2 y §2.9.1): los dos insumos
/// son archivos obligatorios y la carpeta de salida es una carpeta opcional.
/// </summary>
/// <remarks>
/// <para>
/// A39 y A43 (S32 y S36) retiraron las cuatro rutas del servidor de archivos: la carpeta de los archivos de
/// póliza ya no se lee en esta versión y las demás viven en las claves propias de cada insumo.
/// </para>
/// <para>
/// La comprobación de escritura es real y no una suposición sobre permisos: se abre el archivo para lectura
/// y escritura, y en la carpeta se crea y se borra un archivo de sonda. Nada se modifica de forma permanente.
/// </para>
/// </remarks>
public static class FileRouteValidation
{
    /// <summary>Intentos de la sonda de escritura cuando el rechazo puede ser momentáneo (A61).</summary>
    private const int WriteProbeAttempts = 3;

    /// <summary>Espera entre intentos de la sonda de escritura (A61).</summary>
    private static readonly TimeSpan WriteProbeRetryDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>Nombre del parámetro de la ruta del Consolidado 1, que la pantalla llama BASE (§2.9.1, versión 0.16).</summary>
    public const string ConsolidadoInputParameter = "Ruta de la BASE";

    /// <summary>Nombre del parámetro de la ruta del Consolidado 2, que la pantalla llama PLANILLA (§2.9.1, versión 0.16).</summary>
    public const string PlanillaInputParameter = "Ruta de la PLANILLA";

    /// <summary>Nombre del parámetro de la carpeta de salida de la tarjeta «Salida» (§2.6 y §2.9.1).</summary>
    public const string OutputFolderParameter = "Carpeta de salida";

    /// <summary>Nombre del parámetro de la carpeta de PDFs descartados, junto a la de salida (§2.28 regla 12).</summary>
    public const string DiscardedFolderParameter = "Carpeta de PDFs descartados";

    /// <summary>
    /// Nombre del parámetro de la ruta de reportes (S158, S163 y S164, spec 0.60): el campo «Carpeta donde se
    /// guardan los reportes» de la sección «Carpetas de PDFs y Reportes de salida». Opcional: vacía, la app usa la
    /// carpeta raíz de salida; con valor, dentro se crea la subcarpeta «Reportes» (apartado 2.12.2).
    /// </summary>
    public const string ReportsFolderParameter = "Carpeta donde se guardan los reportes";

    /// <summary>Comprueba que la ruta del Consolidado 1 sea un archivo que existe. No exige permiso de escritura: ese libro sólo se lee.</summary>
    public static ValidationResult ValidateConsolidadoInput(string? path) =>
        ValidateExistingFile(ConsolidadoInputParameter, path);

    /// <summary>
    /// Comprueba que la ruta del Consolidado 2 sea un archivo que existe **y que se pueda abrir para
    /// escribir**: es el archivo que la fase 2 sobrescribe, así que sin permiso de escritura la revisión
    /// posterior no serviría de nada.
    /// </summary>
    public static ValidationResult ValidatePlanillaInput(string? path)
    {
        ValidationResult exists = ValidateExistingFile(PlanillaInputParameter, path);
        if (!exists.IsValid)
        {
            return exists;
        }

        return CanOpenForWriting(path!.Trim())
            ? ValidationResult.Valid
            : ValidationResult.Invalid(PlanillaInputParameter, "no se puede abrir para escribir: ciérrala si está abierta en Excel.");
    }

    /// <summary>
    /// Comprueba la carpeta de salida de la tarjeta «Salida»: es opcional, así que vacía es aceptable; cuando
    /// tiene un valor debe existir y poder escribirse, porque ahí se guardan los informes (§2.6).
    /// </summary>
    public static ValidationResult ValidateOutputFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return ValidationResult.Valid;
        }

        ValidationResult exists = ValidateExistingFolder(OutputFolderParameter, path);
        if (!exists.IsValid)
        {
            return exists;
        }

        return CanCreateFile(path.Trim())
            ? ValidationResult.Valid
            : ValidationResult.Invalid(OutputFolderParameter, "no se puede escribir: revisa los permisos de la carpeta.");
    }

    /// <summary>
    /// Comprueba la carpeta de PDFs descartados (§2.28 regla 12): es opcional igual que la de salida, así que
    /// vacía es aceptable —significa <c>Descartados</c> dentro de la carpeta de salida— y, cuando tiene un valor,
    /// debe existir y poder escribirse, porque ahí se mueven los PDFs de una corrida cancelada.
    /// </summary>
    public static ValidationResult ValidateDiscardedFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return ValidationResult.Valid;
        }

        ValidationResult exists = ValidateExistingFolder(DiscardedFolderParameter, path);
        if (!exists.IsValid)
        {
            return exists;
        }

        return CanCreateFile(path.Trim())
            ? ValidationResult.Valid
            : ValidationResult.Invalid(DiscardedFolderParameter, "no se puede escribir: revisa los permisos de la carpeta.");
    }

    /// <summary>
    /// Comprueba la ruta de reportes (S158, S163 y S164, spec 0.60): es opcional para las fases 1 a 4 —vacía, la
    /// app usa la carpeta raíz de salida y dentro crea la subcarpeta «Reportes»—, así que vacía es aceptable;
    /// cuando tiene un valor debe existir y poder escribirse, con el mismo aviso que las demás rutas, porque ahí
    /// se escribe el Excel de la fase 5. La subcarpeta «Reportes» la crea la app dentro de la carpeta indicada
    /// (apartado 2.12.2).
    /// </summary>
    public static ValidationResult ValidateReportsFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return ValidationResult.Valid;
        }

        ValidationResult exists = ValidateExistingFolder(ReportsFolderParameter, path);
        if (!exists.IsValid)
        {
            return exists;
        }

        return CanCreateFile(path.Trim())
            ? ValidationResult.Valid
            : ValidationResult.Invalid(ReportsFolderParameter, "no se puede escribir: revisa los permisos de la carpeta.");
    }

    private static ValidationResult ValidateExistingFile(string parameterName, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return ValidationResult.Invalid(parameterName, "es obligatoria.");
        }

        string trimmed = path.Trim();
        if (File.Exists(trimmed))
        {
            return ValidationResult.Valid;
        }

        // El error más común del primer uso: pegar la carpeta donde el proceso espera un archivo.
        // Decirlo con esas palabras evita que el analista siga probando la misma ruta.
        return Directory.Exists(trimmed)
            ? ValidationResult.Invalid(parameterName, "esa ruta es una carpeta y esta ruta pide un archivo.")
            : ValidationResult.Invalid(parameterName, "no existe un archivo en esa ruta, o no se puede acceder a ella.");
    }

    private static ValidationResult ValidateExistingFolder(string parameterName, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return ValidationResult.Invalid(parameterName, "es obligatoria.");
        }

        string trimmed = path.Trim();
        if (Directory.Exists(trimmed))
        {
            return ValidationResult.Valid;
        }

        return File.Exists(trimmed)
            ? ValidationResult.Invalid(parameterName, "esa ruta es un archivo y esta ruta pide una carpeta.")
            : ValidationResult.Invalid(parameterName, "no existe una carpeta en esa ruta, o no se puede acceder a ella.");
    }

    private static bool CanOpenForWriting(string path)
    {
        // A61: mientras el aplicativo lee el mismo libro, el archivo queda tomado por unos instantes. Un
        // rechazo transitorio se reintenta antes de declarar el fallo, para no pedirle al analista que cierre
        // un Excel que no está abierto. Un bloqueo real (Excel con el libro abierto) sigue fallando.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using FileStream stream = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

                return stream.CanWrite;
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or NotSupportedException)
            {
                return false;
            }
            catch (IOException) when (attempt < WriteProbeAttempts)
            {
                Thread.Sleep(WriteProbeRetryDelay);
            }
            catch (IOException)
            {
                return false;
            }
        }
    }

    private static bool CanCreateFile(string folder)
    {
        string probe = Path.Combine(folder, $".fonprebel-{Guid.NewGuid():N}.tmp");

        try
        {
            using (FileStream stream = new(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.WriteByte(0);
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(probe))
                {
                    File.Delete(probe);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // La sonda no se pudo borrar: no invalida la validación, y queda dentro de la carpeta elegida.
            }
        }
    }
}

using System.Globalization;
using System.IO;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// Resultado de escribir el PDF de un jubilado. <see cref="Saved"/> distingue el archivo que quedó en disco
/// del que no se pudo escribir, y <see cref="Reason"/> explica el fallo sin secretos.
/// </summary>
/// <param name="Cedula">Cédula del jubilado, normalizada sin puntos.</param>
/// <param name="Path">Ruta del archivo escrito; nula cuando el archivo no se escribió.</param>
/// <param name="Reason">Motivo del fallo; nulo cuando se escribió.</param>
public sealed record PdfReportFileResult(string Cedula, string? Path, string? Reason)
{
    /// <summary>El PDF quedó escrito en la carpeta de salida.</summary>
    public bool Saved => Path is not null;
}

/// <summary>
/// Escribe el PDF de cada jubilado en la carpeta de salida (§3 y §2.11). El generador
/// <see cref="IPdfReportBuilder"/> entrega el archivo ya cifrado con la cédula, así que acá sólo se guarda: la
/// protección ocurre antes de que el archivo toque el disco.
/// </summary>
/// <remarks>
/// <para>
/// El nombre del archivo lo deja abierto la especificación (§3). Se usa <c>{cédula}.pdf</c>, con la cédula sin
/// puntos —la misma forma que tiene como contraseña—, porque es único por jubilado dentro del lote, se
/// reconoce de un vistazo y no depende del nombre del asociado, que puede venir con tildes o repetirse.
/// </para>
/// <para>
/// Un jubilado que falla no detiene a los demás: el resultado vuelve como
/// <see cref="PdfReportFileResult.Reason"/> y el siguiente se procesa igual.
/// </para>
/// </remarks>
public static class PdfReportFiles
{
    /// <summary>Extensión de los documentos de la fase 3.</summary>
    public const string Extension = ".pdf";

    /// <summary>Nombre del archivo del jubilado: la cédula sin puntos y la extensión.</summary>
    public static string FileName(string cedula) => cedula + Extension;

    /// <summary>
    /// §3 Fase 3 paso 4 y §2.28 r15: la carpeta de salida del período, con dos carpetas —año y mes en número de
    /// dos dígitos—, por ejemplo <c>2026\12</c>.
    /// </summary>
    public static string PeriodFolder(string folder, int periodYear, int periodMonth)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        return Path.Combine(
            folder,
            periodYear.ToString("0000", CultureInfo.InvariantCulture),
            periodMonth.ToString("00", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// La carpeta de salida configurada, creada si falta. Lanza <see cref="IOException"/> o
    /// <see cref="UnauthorizedAccessException"/> cuando no se puede crear, y quien llama lo informa.
    /// </summary>
    public static DirectoryInfo EnsureFolder(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        return Directory.CreateDirectory(folder);
    }

    /// <summary>
    /// Genera el PDF cifrado del jubilado y lo guarda en la carpeta. Nunca lanza por el jubilado: un fallo
    /// vuelve en el resultado con su motivo.
    /// </summary>
    /// <exception cref="ArgumentNullException">El generador o el jubilado son nulos.</exception>
    public static PdfReportFileResult Write(
        IPdfReportBuilder builder,
        PdfReportRetiree retiree,
        int periodYear,
        int periodMonth,
        string folder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(retiree);

        string periodFolder = PeriodFolder(folder, periodYear, periodMonth);
        string path = Path.Combine(periodFolder, FileName(retiree.Cedula));

        try
        {
            byte[] pdf = builder.Build(retiree.Document(periodYear, periodMonth));

            if (pdf.Length == 0)
            {
                return new PdfReportFileResult(retiree.Cedula, null, "El generador devolvió un archivo vacío");
            }

            // Las dos carpetas del período se crean si faltan y el archivo se escribe de una sola vez y ya cifrado:
            // no queda un PDF sin contraseña en la carpeta.
            Directory.CreateDirectory(periodFolder);
            File.WriteAllBytes(path, pdf);

            return new PdfReportFileResult(retiree.Cedula, path, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new PdfReportFileResult(retiree.Cedula, null, ReasonOf(exception));
        }
    }

    /// <summary>
    /// Motivo del fallo para la bitácora y para el estado del jubilado, en palabras y <b>sin la ruta</b>: el
    /// nombre del archivo es la cédula, que es la contraseña del PDF, así que un mensaje con la ruta la estaría
    /// escribiendo en `errores.log` y en la base. El tipo de la excepción basta para diagnosticar sin exponerla.
    /// </summary>
    private static string ReasonOf(Exception exception) => exception switch
    {
        UnauthorizedAccessException =>
            "La carpeta de salida no permite escribir el archivo",
        DirectoryNotFoundException =>
            "La carpeta de salida ya no existe",
        IOException =>
            "La carpeta de salida no permitió escribir el archivo: puede estar ocupada, llena o sin permiso",
        _ => $"No se pudo generar el PDF de este jubilado ({exception.GetType().Name})",
    };
}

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
/// S143 (§2.12.2): el archivo se llama como el jubilado —<see cref="PdfFileName"/>, saneado y con contador si el
/// nombre ya existe— y vive en la <b>carpeta del lote</b> que resuelve <see cref="BatchFolderResolver"/>
/// —<c>&lt;raíz&gt;\AAAA\MES\DÍA\&lt;código del lote&gt;\nombre.pdf</c>—, la misma del respaldo y del informe.
/// Acá la carpeta llega ya calculada: no se vuelve a armar ninguna ruta de lote. La contraseña del PDF no cambia:
/// sigue siendo la cédula.
/// </para>
/// <para>
/// Un jubilado que falla no detiene a los demás: el resultado vuelve como
/// <see cref="PdfReportFileResult.Reason"/> y el siguiente se procesa igual.
/// </para>
/// </remarks>
public static class PdfReportFiles
{
    /// <summary>Extensión de los documentos de la fase 3.</summary>
    public const string Extension = PdfFileName.Extension;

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
    /// Genera el PDF cifrado del jubilado y lo guarda en la carpeta del lote que llega resuelta por
    /// <see cref="BatchFolderResolver"/>. Nunca lanza por el jubilado: un fallo vuelve en el resultado con su motivo.
    /// </summary>
    /// <param name="builder">Generador del documento ya cifrado.</param>
    /// <param name="retiree">Jubilado al que pertenece el PDF.</param>
    /// <param name="periodYear">Año del período que se imprime en el documento.</param>
    /// <param name="periodMonth">Mes del período que se imprime en el documento.</param>
    /// <param name="batchFolder">Carpeta del lote ya resuelta, donde se guarda el archivo.</param>
    /// <exception cref="ArgumentNullException">El generador o el jubilado son nulos.</exception>
    public static PdfReportFileResult Write(
        IPdfReportBuilder builder,
        PdfReportRetiree retiree,
        int periodYear,
        int periodMonth,
        string batchFolder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(retiree);
        ArgumentException.ThrowIfNullOrWhiteSpace(batchFolder);

        try
        {
            byte[] pdf = builder.Build(retiree.Document(periodYear, periodMonth));

            if (pdf.Length == 0)
            {
                return new PdfReportFileResult(retiree.Cedula, null, "El generador devolvió un archivo vacío");
            }

            // Las carpetas se crean si faltan y el nombre libre se resuelve justo antes de escribir: el archivo
            // se escribe de una sola vez y ya cifrado, y nunca pisa el PDF de otro jubilado con el mismo nombre.
            Directory.CreateDirectory(batchFolder);
            string path = PdfFileName.UniquePath(batchFolder, retiree.FullName, retiree.Cedula);
            File.WriteAllBytes(path, pdf);

            return new PdfReportFileResult(retiree.Cedula, path, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new PdfReportFileResult(retiree.Cedula, null, ReasonOf(exception));
        }
    }

    /// <summary>
    /// Motivo del fallo para la bitácora y para el estado del jubilado, en palabras y <b>sin la ruta</b>: la ruta
    /// lleva el nombre del jubilado, así que un mensaje con la ruta lo estaría escribiendo en `errores.log` y en
    /// la base. El tipo de la excepción basta para diagnosticar sin exponerla.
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

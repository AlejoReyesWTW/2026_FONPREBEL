using System.Globalization;
using System.IO;
using System.Text;
using FonPrebel.Infrastructure.Logging;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S160 (spec 0.57, §2.29 regla 3): la línea que el propio log deja cuando el analista pide vaciarlo. Dice la hora
/// de la solicitud y el archivo, sin datos del negocio, y se escribe <b>antes</b> de copiar, para que la copia de
/// respaldo contenga el rastro de la operación.
/// </summary>
/// <remarks>
/// La línea lleva el mismo formato que el resto de la bitácora —fecha y hora, nivel y mensaje, separados por
/// <see cref="FonPrebelLogLineFormatter.Separator"/>— y se añade al final del archivo sin reescribir lo que ya está
/// escrito. Se abre compartida, como la lee la pantalla, para no pelear con el destino que tiene el archivo abierto.
/// </remarks>
internal static class LogClearTrace
{
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>El texto de la línea: el archivo pedido y la hora de la solicitud, sin datos del negocio.</summary>
    internal static string Message(string fileName, DateTime requestedAtLocal) =>
        $"Bitácora: se pidió vaciar {fileName} a las " +
        $"{requestedAtLocal.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}.";

    /// <summary>La línea completa que se escribe en el archivo.</summary>
    internal static string Line(string fileName, DateTime requestedAtLocal) =>
        requestedAtLocal.ToString(TimestampFormat, CultureInfo.InvariantCulture)
        + FonPrebelLogLineFormatter.Separator + "INFO"
        + FonPrebelLogLineFormatter.Separator + Message(fileName, requestedAtLocal);

    /// <summary>Añade la línea al final del archivo indicado, con el formato de la bitácora.</summary>
    internal static void Write(string path, string fileName, DateTime requestedAtLocal)
    {
        using FileStream stream = new(
            path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete);
        using StreamWriter writer = new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        writer.WriteLine(Line(fileName, requestedAtLocal));
    }
}

using System.Diagnostics;
using System.IO;

namespace FonPrebel.Infrastructure.FileStorage;

/// <summary>
/// S121 (T69): abrir en el explorador de Windows la carpeta donde quedó el informe de un lote. Existe como
/// contrato para que la pantalla decida <b>qué</b> carpeta abrir y las pruebas usen un doble sin abrir ventanas.
/// </summary>
public interface IFolderOpener
{
    /// <summary>Abre la carpeta indicada. Devuelve falso, sin lanzar, cuando no existe o no se pudo abrir.</summary>
    /// <param name="folderPath">Ruta completa de la carpeta que se quiere mostrar.</param>
    bool Open(string folderPath);
}

/// <summary>
/// Abre una carpeta con el explorador de Windows. Un fallo al abrir —ruta inexistente, permisos o el propio
/// explorador— se informa con <c>false</c> y nunca tumba la aplicación: descargar el informe ya quedó hecho.
/// </summary>
public sealed class FolderOpener : IFolderOpener
{
    /// <inheritdoc />
    public bool Open(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        string folder = folderPath.Trim();

        try
        {
            if (!Directory.Exists(folder))
            {
                return false;
            }

            using Process? process = Process.Start(BuildStartInfo(folder));

            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// Arma el arranque del explorador para la carpeta indicada. Separado de <see cref="Open"/> para que las
    /// pruebas puedan ver cómo se pasa la ruta sin abrir ninguna ventana.
    /// </summary>
    /// <param name="folder">Ruta completa de la carpeta que se quiere mostrar.</param>
    /// <remarks>
    /// R1-FolderArgumentInjection: la ruta va como un argumento aparte en <see cref="ProcessStartInfo.ArgumentList"/>
    /// y no interpolada dentro de la línea de comandos, así una ruta con comillas no rompe el argumento. Por eso
    /// el arranque no usa el shell: <c>ArgumentList</c> sólo se respeta cuando <c>UseShellExecute</c> es falso.
    /// </remarks>
    internal static ProcessStartInfo BuildStartInfo(string folder)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = "explorer.exe",
            UseShellExecute = false,
        };

        startInfo.ArgumentList.Add(folder);

        return startInfo;
    }
}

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

            ProcessStartInfo startInfo = new()
            {
                FileName = "explorer.exe",
                Arguments = $"\"{folder}\"",
                UseShellExecute = true,
            };

            using Process? process = Process.Start(startInfo);

            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }
}

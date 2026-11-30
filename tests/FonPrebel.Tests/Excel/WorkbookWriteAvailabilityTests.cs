using System.IO;
using FonPrebel.Infrastructure.Excel;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// A77 (F1-4, §3 fase 1 paso 4): antes de respaldar y de escribir se pregunta una sola cosa —¿se puede abrir
/// el Consolidado 2 para escribir ahora mismo?—. La comprobación vive junto al reemplazo atómico (A32) y no
/// reintenta: los reintentos son del reemplazo.
/// </summary>
public sealed class WorkbookWriteAvailabilityTests : IDisposable
{
    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "fonprebel-disponible-" + Guid.NewGuid().ToString("N"));

    public WorkbookWriteAvailabilityTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>Un archivo tomado por otro programa no se puede abrir para escribir: está bloqueado.</summary>
    [Fact]
    public void A_file_held_by_another_handle_without_sharing_is_locked()
    {
        string path = FileWithContent("PLANILLA DE COBROS 2026.xlsx");

        using FileStream held = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.False(WorkbookWriteAvailability.CanOpenForWriting(path));
    }

    /// <summary>Nadie lo tiene tomado: se puede escribir.</summary>
    [Fact]
    public void A_closed_file_is_free()
    {
        string path = FileWithContent("PLANILLA DE COBROS 2026.xlsx");

        Assert.True(WorkbookWriteAvailability.CanOpenForWriting(path));
    }

    /// <summary>Un archivo que todavía no existe no está tomado por nadie.</summary>
    [Fact]
    public void A_file_that_does_not_exist_yet_is_free()
    {
        Assert.True(WorkbookWriteAvailability.CanOpenForWriting(Path.Combine(_folder, "todavía no existe.xlsx")));
    }

    /// <summary>
    /// La comprobación abre y cierra: después de correr, el archivo queda libre para la escritura de la fase 2.
    /// </summary>
    [Fact]
    public void The_check_does_not_leave_the_file_open()
    {
        string path = FileWithContent("PLANILLA DE COBROS 2026.xlsx");

        Assert.True(WorkbookWriteAvailability.CanOpenForWriting(path));

        using FileStream write = new(path, FileMode.Open, FileAccess.Write, FileShare.None);
        write.WriteByte(0x20);
    }

    private string FileWithContent(string name)
    {
        string path = Path.Combine(_folder, name);

        File.WriteAllBytes(path, [0x50, 0x4B, 0x03, 0x04]);

        return path;
    }
}

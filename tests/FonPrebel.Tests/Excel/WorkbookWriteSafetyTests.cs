using System.IO;
using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// Las dos reglas de la unidad de escritura segura: no se escribe nada sin un respaldo verificado, y el
/// original nunca queda a medio escribir. Los dos casos de falla se prueban comparando el archivo antes y
/// después byte por byte y por sha256.
/// </summary>
public sealed class WorkbookWriteSafetyTests : IDisposable
{
    private readonly string _folder;

    /// <summary>Fecha de creación del lote de la prueba: la que resuelve su carpeta del día (S143).</summary>
    private static readonly DateTime Created = new(2026, 8, 8, 10, 0, 0);

    /// <summary>Carpeta del lote de la prueba, resuelta por el resolvedor del producto (S143).</summary>
    private string BatchFolder => BatchFolderResolver.BatchFolder(_folder, Created, "LOT-001");

    /// <summary>
    /// S164: ruta exacta del respaldo del lote de la prueba —el nombre del archivo original con el código del
    /// lote al final—, resuelta por el resolvedor del producto. Es lo que la corrida le pasa al escritor.
    /// </summary>
    private string BackupPath => BatchFolderResolver.BackupPath(_folder, Created, "LOT-001", PlanillaSample.FileName);
    private readonly OpenXmlWorkbookReader _reader = new();
    private readonly OpenXmlWorkbookWriter _writer = new();

    public WorkbookWriteSafetyTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-seguro-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>
    /// Regla 1, S143, S158 y S164 (§2.12.1 y §2.12.2): antes de escribir queda una copia del original, verificada,
    /// en la subcarpeta «Respaldo» de la raíz de salida, llamada como el archivo original con el código del lote
    /// al final; la carpeta de los PDFs no recibe respaldos.
    /// </summary>
    [Fact]
    public void The_writer_creates_a_verified_backup_named_like_the_original_file_in_the_days_Respaldo_folder_before_writing()
    {
        string path = PlanillaSample.Create(_folder);
        string hashBefore = WorkbookSnapshot.Sha256(path);
        byte[] bytesBefore = File.ReadAllBytes(path);

        WorkbookWriteResult result = _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BackupPath);

        Assert.True(File.Exists(BackupPath), $"No se creó el respaldo del lote: {BackupPath}");
        Assert.Equal("PLANILLA DE COBROS 2026 LOT-001.xlsx", Path.GetFileName(BackupPath));
        Assert.Equal(Path.Combine(_folder, "Respaldo", "2026", "AGOSTO", "8"), Path.GetDirectoryName(BackupPath));
        Assert.False(Directory.Exists(BatchFolder), "La carpeta de los PDFs no recibe el respaldo.");

        // El respaldo no queda suelto junto al original: sólo la PLANILLA está en la carpeta de trabajo.
        Assert.Equal([path], FilesWrittenNextTo());

        string backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(BackupPath)!));

        Assert.Equal(BackupPath, backup);
        Assert.Equal(bytesBefore, File.ReadAllBytes(backup));
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(backup));

        Assert.NotNull(result.Backup);
        Assert.Equal(hashBefore, result.Backup!.Sha256);
        Assert.Equal(Path.GetFileName(backup), result.Backup.FileName);

        // La escritura sí ocurrió: el respaldo prueba el estado anterior, no reemplaza la escritura.
        Assert.NotEqual(hashBefore, WorkbookSnapshot.Sha256(path));
    }

    /// <summary>
    /// Regla 1, S158 y S164: dos escrituras del mismo lote no pisan el respaldo anterior; se agrega un contador
    /// <c> (2)</c>, <c> (3)</c>… después del código del lote y antes de la extensión.
    /// </summary>
    [Fact]
    public void A_backup_that_already_exists_is_never_overwritten()
    {
        string path = PlanillaSample.Create(_folder);
        _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BackupPath);
        _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BackupPath);

        string[] backups = Directory.GetFiles(Path.GetDirectoryName(BackupPath)!);

        Assert.Equal(2, backups.Length);
        Assert.Contains(backups, backup => Path.GetFileName(backup) == "PLANILLA DE COBROS 2026 LOT-001.xlsx");
        Assert.Contains(backups, backup => Path.GetFileName(backup) == "PLANILLA DE COBROS 2026 LOT-001 (2).xlsx");
    }

    /// <summary>
    /// Regla 1: si el respaldo no se puede crear, la corrida se detiene y el original queda igual. Se impide
    /// crear la carpeta con un archivo que ocupa su nombre.
    /// </summary>
    [Fact]
    public void The_writer_does_not_touch_the_original_when_the_backup_cannot_be_created()
    {
        string path = PlanillaSample.Create(_folder);

        // La carpeta «Respaldo» no se puede crear: hay un archivo ocupando su nombre.
        string blocked = Path.GetDirectoryName(BackupPath)!;
        Directory.CreateDirectory(Path.GetDirectoryName(blocked)!);
        File.WriteAllText(blocked, "esto impide crear la carpeta de respaldo");

        string hashBefore = WorkbookSnapshot.Sha256(path);
        byte[] bytesBefore = File.ReadAllBytes(path);

        WorkbookBackupException error = Assert.Throws<WorkbookBackupException>(
            () => _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BackupPath));

        Assert.Contains("respaldo", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no se escribió nada", error.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(bytesBefore, File.ReadAllBytes(path));
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(path));

        // Ni archivos temporales ni escritura parcial: el único archivo del escritor es el original.
        Assert.Equal([path], FilesWrittenNextTo());
    }

    /// <summary>
    /// Regla 2 y A31: si la verificación posterior no coincide con el plan, el original no se reemplaza. La
    /// combinación ya existente abarca dos columnas sobre las filas del grupo, así que el escritor no puede
    /// ajustarla a una sola columna sin destruir lo que el analista armó a mano: informa, no la toca y la
    /// verificación rechaza el reemplazo.
    /// </summary>
    [Fact]
    public void The_original_is_byte_identical_when_the_verification_does_not_pass()
    {
        string path = PlanillaSample.Create(_folder, existingMerge: "H5:I6");
        string hashBefore = WorkbookSnapshot.Sha256(path);
        byte[] bytesBefore = File.ReadAllBytes(path);

        WorkbookWriteException error = Assert.Throws<WorkbookWriteException>(
            () => _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BackupPath));

        Assert.Contains("I5:I7", error.Message, StringComparison.Ordinal);
        Assert.Contains("combinación", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No se reemplazó", error.Message, StringComparison.Ordinal);

        Assert.Equal(bytesBefore, File.ReadAllBytes(path));
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(path));

        // El respaldo se había creado antes de escribir, así que la prueba de la falla también lo deja: es la
        // copia del estado intacto del original.
        string backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(BackupPath)!));
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(backup));

        // El temporal no queda en la carpeta del analista.
        Assert.Equal([path], FilesWrittenNextTo());
    }

    /// <summary>A31: la verificación informa los tres conteos en una sola línea.</summary>
    [Fact]
    public void The_verification_reports_the_counts_it_checked_in_one_line()
    {
        string path = PlanillaSample.Create(_folder);

        WorkbookWriteResult result = _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BackupPath);

        Assert.NotNull(result.Verification);
        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.Equal(3, result.Verification.Cells);
        Assert.Equal(1, result.Verification.Formulae);
        Assert.Equal(1, result.Verification.Merges);
        Assert.Equal(
            "Verificado: 3 celdas, 1 fórmulas y 1 combinaciones coinciden con lo planeado.",
            result.Verification.Summary);
    }

    /// <summary>A73: nunca se escribe sobre una celda que guarda una fórmula como texto.</summary>
    [Fact]
    public void The_writer_never_writes_into_a_cell_that_holds_a_text_formula()
    {
        string path = PlanillaSample.CreateWithTextFormula(_folder);
        string hashBefore = WorkbookSnapshot.Sha256(path);

        PlanillaFillPlan plan = new(
            [new PlanillaFillValue(5, "CUOTA MENSUAL", "48699.20")],
            [],
            [],
            [],
            [],
            []);

        WorkbookWriteException error = Assert.Throws<WorkbookWriteException>(
            () => _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), plan, BackupPath));

        Assert.Contains("fórmula guardada como texto", error.Message, StringComparison.Ordinal);
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(path));
    }

    /// <summary>
    /// El contenedor de la aplicación tiene que poder construir el escritor tal como está registrado, sin un
    /// respaldo ni una verificación registrados aparte: si no, la escritura segura no llega nunca a la pantalla.
    /// </summary>
    [Fact]
    public void The_application_container_can_build_the_writer()
    {
        ServiceCollection services = new();
        services.AddSingleton<IWorkbookWriter, OpenXmlWorkbookWriter>();

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<OpenXmlWorkbookWriter>(provider.GetRequiredService<IWorkbookWriter>());
    }

    /// <summary>Archivos de la carpeta de trabajo: los libros de la prueba, sin lo que queda en la carpeta del lote.</summary>
    private string[] FilesWrittenNextTo() =>
        [.. Directory.GetFiles(_folder)
            .Where(file => string.Equals(Path.GetExtension(file), ".xlsx", StringComparison.OrdinalIgnoreCase))
            .Where(file => !Path.GetFileName(file).Equals("Respaldo", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
}

using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// A88 y S62: la verificación posterior a la escritura valida el paquete, no sólo los valores. Un libro con los
/// valores y las combinaciones correctos pero fuera del esquema de Excel se ve bien en la comparación y Excel lo
/// abre como «contenido dañado»; por eso el temporal se pasa por <c>OpenXmlValidator</c> antes del reemplazo, y
/// un aviso del esquema rechaza la escritura igual que una diferencia de valores.
/// </summary>
/// <remarks>
/// La prueba arma un paquete fuera de esquema que la escritura no corrige —los vínculos antes del formato
/// condicional— para que el rechazo tenga una sola causa. También cubre el otro extremo: el temporal que deja
/// una corrida que murió con el proceso cerrado a mitad de la escritura, que la escritura siguiente recoge.
/// </remarks>
public sealed class WrittenPackageValidationTests : IDisposable
{
    private const string StaleName =
        "PLANILLA DE COBROS 2026.escribiendo-a0d41c151b7241c38d11b5a3f7052733.xlsx";

    private readonly string _folder;

    /// <summary>Carpeta del lote de la prueba, resuelta por el resolvedor del producto (S143).</summary>
    private string BatchFolder => BatchFolderResolver.BatchFolder(_folder, new DateTime(2026, 8, 8, 10, 0, 0), "LOT-001");
    private readonly string _base;
    private readonly OpenXmlWorkbookReader _reader = new();
    private readonly OpenXmlWorkbookWriter _writer = new();
    private readonly PlanillaFillCalculator _calculator = new();

    public WrittenPackageValidationTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-paquete-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        _base = SchemaFixtures.CreateBase(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>
    /// Un libro escrito desde un archivo sin combinaciones y con varios grupos queda con el paquete limpio: el
    /// validador del esquema no tiene nada que informar.
    /// </summary>
    [Fact]
    public void A_workbook_written_with_several_groups_has_no_package_errors()
    {
        string path = SchemaFixtures.CreatePlanilla(_folder, decorate: null);

        WorkbookWriteResult result = Write(path);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.Equal(["I5:I8", "I9:I10"], WorkbookSnapshot.Merges(path, SchemaFixtures.PlanillaSheet));
        Assert.Empty(PackageErrors.All(path));
    }

    /// <summary>El caso contrario, para probar que el validador de verdad detecta el desorden: da al menos un aviso.</summary>
    [Fact]
    public void A_package_out_of_schema_reports_at_least_one_error()
    {
        string path = CreateOutOfSchemaPlanilla();

        Assert.NotEmpty(PackageErrors.All(path));
    }

    /// <summary>
    /// El aviso del esquema rechaza la escritura como cualquier otra falla de la verificación: el mensaje dice
    /// qué pasó y el original queda byte a byte como estaba.
    /// </summary>
    [Fact]
    public void The_write_is_refused_when_the_written_package_does_not_pass_the_schema()
    {
        string path = CreateOutOfSchemaPlanilla();
        byte[] before = File.ReadAllBytes(path);
        string hashBefore = WorkbookSnapshot.Sha256(path);

        WorkbookWriteException error = Assert.Throws<WorkbookWriteException>(() => Write(path));

        Assert.Contains("esquema", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No se reemplazó", error.Message, StringComparison.Ordinal);
        Assert.Contains("original quedó como estaba", error.Message, StringComparison.Ordinal);

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(path));
    }

    /// <summary>La escritura rechazada no deja el temporal junto al archivo del analista.</summary>
    [Fact]
    public void A_refused_write_does_not_leave_the_temporary_file_behind()
    {
        string path = CreateOutOfSchemaPlanilla();

        Assert.Throws<WorkbookWriteException>(() => Write(path));

        Assert.DoesNotContain(Temporaries(), name => name.Contains(".escribiendo-", StringComparison.Ordinal));
    }

    /// <summary>
    /// El temporal que sobrevive es el de una corrida que murió con el proceso cerrado a mitad de la escritura:
    /// ahí ningún <c>finally</c> corre. La escritura siguiente recoge ese resto antes de empezar, así que no se
    /// acumula junto al archivo del analista.
    /// </summary>
    [Fact]
    public void The_temporary_left_by_a_run_that_died_is_cleared_by_the_next_write()
    {
        string path = SchemaFixtures.CreatePlanilla(_folder, decorate: null);
        string stale = Path.Combine(_folder, StaleName);
        File.WriteAllText(stale, "resto de una corrida anterior");

        WorkbookWriteResult result = Write(path);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.False(File.Exists(stale), "El temporal de la corrida anterior quedó junto al archivo del analista.");
        Assert.DoesNotContain(Temporaries(), name => name.Contains(".escribiendo-", StringComparison.Ordinal));
    }

    /// <summary>
    /// La PLANILLA con los grupos de varios filas ya combinados y con los vínculos antes del formato condicional:
    /// fuera del esquema, y ninguna otra comprobación de la verificación tiene nada que informar.
    /// </summary>
    private string CreateOutOfSchemaPlanilla() => SchemaFixtures.CreatePlanilla(
        _folder,
        (workbookPart, sheetName, worksheet) => SchemaFixtures.AppendSchemaSiblingsOutOfOrder(worksheet),
        "I5:I8",
        "I9:I10");

    /// <summary>Aplica el plan sobre la PLANILLA y devuelve lo que hizo el escritor.</summary>
    private WorkbookWriteResult Write(string path)
    {
        WorkbookSheet target = _reader.ReadSheet(path, SchemaFixtures.PlanillaSheet);
        PlanillaFillPlan plan = _calculator.Build(_reader.ReadSheet(_base, SchemaFixtures.BaseSheet), target);

        return _writer.Apply(path, target, plan, BatchFolder);
    }

    /// <summary>Nombre de los libros de la carpeta de trabajo, para probar que no quedan temporales.</summary>
    private string[] Temporaries() =>
        [.. Directory.GetFiles(_folder)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)];
}

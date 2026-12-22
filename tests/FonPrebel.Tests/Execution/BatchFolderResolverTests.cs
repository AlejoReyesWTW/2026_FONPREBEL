using System.IO;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S143 y S158 (spec 0.57; §2.12.2 y §2.28 r9/r15): la carpeta de cada pieza la calcula un solo resolvedor y usa
/// la estructura <c>&lt;AAAA&gt;\MES EN LETRAS\DÍA\CÓDIGO DEL LOTE</c>, con el año, el mes y el día de la fecha de
/// creación del lote, el mes en español y en mayúsculas y el día sin ceros. Bajo la raíz de salida, los PDFs van en
/// la subcarpeta <c>PDFs</c>, el respaldo en <c>Respaldo</c> (con el código del lote en el nombre) y los descartados
/// en <c>Descartados</c>; el informe va en la ruta de informes con esa misma estructura.
/// </summary>
public sealed class BatchFolderResolverTests
{
    private static readonly string Root = Path.Combine("C:", "Salida");

    /// <summary>El ejemplo real de la regla: lote 48 creado el 22/11/2026 → <c>PDFs\2026\NOVIEMBRE\22\LOT-048</c>.</summary>
    [Fact]
    public void The_batch_folder_is_the_pdfs_subfolder_of_the_creation_day_with_the_batch_code()
    {
        string folder = BatchFolderResolver.BatchFolder(Root, new DateTime(2026, 11, 22, 9, 30, 0), "LOT-048");

        Assert.Equal(Path.Combine(Root, "PDFs", "2026", "NOVIEMBRE", "22", "LOT-048"), folder);
    }

    /// <summary>El día va sin ceros: el 7 de enero es <c>2026\ENERO\7</c> y no <c>07</c>.</summary>
    [Fact]
    public void The_day_folder_has_no_leading_zeros()
    {
        Assert.Equal(
            Path.Combine(Root, "2026", "ENERO", "7"),
            BatchFolderResolver.DayFolder(Root, new DateTime(2026, 1, 7, 0, 5, 0)));
    }

    /// <summary>Los doce meses, en español y en mayúsculas, en el orden del calendario.</summary>
    [Fact]
    public void The_twelve_month_folders_are_spanish_names_in_uppercase()
    {
        string[] expected =
        [
            "ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO",
            "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE",
        ];

        Assert.Equal(expected, BatchFolderResolver.MonthFolders);
        Assert.Equal(expected, Enumerable.Range(1, 12).Select(BatchFolderResolver.MonthFolder));
        Assert.Equal(expected, Enumerable.Range(1, 12).Select(month =>
            BatchFolderResolver.DayFolder(Root, new DateTime(2026, month, 15)).Split(Path.DirectorySeparatorChar)[^2]));
    }

    [Fact]
    public void The_month_folder_rejects_a_month_out_of_range()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BatchFolderResolver.MonthFolder(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BatchFolderResolver.MonthFolder(13));
    }

    /// <summary>El nombre de la carpeta vuelve a su número de mes; un nombre que no es un mes da cero.</summary>
    [Fact]
    public void The_month_number_comes_back_from_the_folder_name()
    {
        Assert.Equal(11, BatchFolderResolver.MonthNumber("NOVIEMBRE"));
        Assert.Equal(11, BatchFolderResolver.MonthNumber("noviembre"));
        Assert.Equal(0, BatchFolderResolver.MonthNumber("MES"));
        Assert.Equal(0, BatchFolderResolver.MonthNumber(null));
    }

    /// <summary>
    /// §2.28 r9 y S158: los descartados usan la misma estructura —año, mes en letras, día y código del lote— bajo su
    /// propia raíz, que es la subcarpeta <c>Descartados</c> de la raíz de salida.
    /// </summary>
    [Fact]
    public void The_discarded_batch_folder_uses_the_same_structure_under_its_own_root()
    {
        string discarded = Path.Combine(Root, DiscardedFolderPolicy.DefaultFolderName);

        Assert.Equal(
            Path.Combine(discarded, "2026", "NOVIEMBRE", "22", "LOT-048"),
            BatchFolderResolver.DiscardedBatchFolder(discarded, new DateTime(2026, 11, 22, 9, 30, 0), "LOT-048"));
    }

    /// <summary>
    /// El día de la carpeta es el de la fecha de creación del lote: un lote creado el 31 de diciembre sigue en
    /// <c>2026\DICIEMBRE\31</c> aunque sus archivos se escriban en enero.
    /// </summary>
    [Fact]
    public void A_batch_created_on_december_31_stays_in_december_when_its_files_are_written_in_january()
    {
        string folder = BatchFolderResolver.BatchFolder(Root, new DateTime(2026, 12, 31, 23, 50, 0), "LOT-007");

        Assert.Equal(Path.Combine(Root, "PDFs", "2026", "DICIEMBRE", "31", "LOT-007"), folder);
        Assert.DoesNotContain("ENERO", folder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>La misma fecha de creación y el mismo código dan siempre la misma carpeta.</summary>
    [Fact]
    public void The_same_batch_and_the_same_creation_date_always_give_the_same_folder()
    {
        DateTime created = new(2026, 11, 22, 9, 30, 0);

        string first = BatchFolderResolver.BatchFolder(Root, created, "LOT-048");
        string second = BatchFolderResolver.BatchFolder($"  {Root}  ", created, "  LOT-048  ");
        string report = Path.GetDirectoryName(Path.Combine(
            BatchFolderResolver.ReportBatchFolder(Root, created, "LOT-048"),
            "Informe de notificaciones LOT-048.xlsx"))!;
        string pdf = Path.GetDirectoryName(Path.Combine(first, "JUBILADO COMPLETO.pdf"))!;
        string backup = BatchFolderResolver.BackupPath(Root, created, "LOT-048");
        string discarded = BatchFolderResolver.DiscardedBatchFolder(
            Path.Combine(Root, DiscardedFolderPolicy.DefaultFolderName),
            created,
            "LOT-048");

        Assert.Equal(first, second);
        Assert.Equal(Path.Combine(Root, "2026", "NOVIEMBRE", "22", "LOT-048"), report);
        Assert.Equal(first, pdf);
        Assert.Equal(Path.Combine(Root, "Respaldo", "2026", "NOVIEMBRE", "22", "Respaldos LOT-048.xlsx"), backup);
        Assert.Equal(Path.Combine(Root, DiscardedFolderPolicy.DefaultFolderName, "2026", "NOVIEMBRE", "22", "LOT-048"), discarded);
    }

    /// <summary>
    /// S158 (§2.12.2): el respaldo de un lote va en la subcarpeta <c>Respaldo</c> de la <b>raíz de salida</b> y se
    /// llama con el código del lote, <c>Respaldos LOT-048.xlsx</c>; la carpeta del lote de los PDFs no recibe
    /// respaldos.
    /// </summary>
    [Fact]
    public void The_backup_of_a_batch_lives_in_the_Roots_Respaldo_folder_with_its_code_in_the_name()
    {
        DateTime created = new(2026, 11, 22, 9, 30, 0);

        Assert.Equal("PDFs", BatchFolderResolver.PdfFolderName);
        Assert.Equal("Respaldo", BatchFolderResolver.BackupFolderName);
        Assert.Equal(
            Path.Combine(Root, "Respaldo", "2026", "NOVIEMBRE", "22"),
            BatchFolderResolver.BackupFolder(Root, created));
        Assert.Equal("Respaldos LOT-048.xlsx", BatchFolderResolver.BackupFileName("LOT-048"));
        Assert.Equal(
            Path.Combine(Root, "Respaldo", "2026", "NOVIEMBRE", "22", "Respaldos LOT-048.xlsx"),
            BatchFolderResolver.BackupPath(Root, created, "LOT-048"));
    }

    /// <summary>
    /// S158: dos lotes del mismo día comparten la carpeta «Respaldo» pero no el archivo: cada uno tiene el suyo,
    /// así «Cancelar y deshacer» restaura el de su propia ejecución.
    /// </summary>
    [Fact]
    public void Two_batches_of_the_same_day_have_their_own_backup_file_in_the_same_Respaldo_folder()
    {
        DateTime created = new(2026, 11, 22, 9, 30, 0);

        string first = BatchFolderResolver.BackupPath(Root, created, "LOT-048");
        string second = BatchFolderResolver.BackupPath(Root, created, "LOT-049");

        Assert.NotEqual(first, second);
        Assert.Equal(Path.GetDirectoryName(first), Path.GetDirectoryName(second));
        Assert.Equal("Respaldos LOT-048.xlsx", Path.GetFileName(first));
        Assert.Equal("Respaldos LOT-049.xlsx", Path.GetFileName(second));
    }

    /// <summary>
    /// S158: sin carpeta de salida configurada —las fases 1 y 2 corren igual— la raíz del respaldo es la salida
    /// local de la aplicación; con carpeta configurada, manda la del analista. El lugar viejo junto a la PLANILLA
    /// ya no existe en el resolvedor.
    /// </summary>
    [Fact]
    public void The_backup_root_is_the_configured_output_folder_or_the_local_salida_folder()
    {
        string local = Path.Combine("C:", "Local", "FonPrebel", "Salida");

        Assert.Equal(Root, BatchFolderResolver.BackupRoot(Root, local));
        Assert.Equal(local, BatchFolderResolver.BackupRoot(null, local));
        Assert.Equal(local, BatchFolderResolver.BackupRoot("   ", local));
        Assert.Throws<ArgumentException>(() => BatchFolderResolver.BackupRoot(null, null));
        Assert.DoesNotContain(
            typeof(BatchFolderResolver).GetMembers().Select(member => member.Name),
            name => name.Contains("Legacy", StringComparison.OrdinalIgnoreCase));
    }
}

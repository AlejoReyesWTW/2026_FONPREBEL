using System.IO;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S143, S158 y S163 (specs 0.57-0.59; §2.12.2 y §2.28 r9/r15): la carpeta de cada pieza la calcula un solo
/// resolvedor y usa la estructura <c>&lt;AAAA&gt;\MES EN LETRAS\DÍA\CÓDIGO DEL LOTE</c>, con el año, el mes y el día
/// de la fecha de creación del lote, el mes en español y en mayúsculas y el día sin ceros. Bajo la raíz de salida,
/// los PDFs van en la subcarpeta <c>PDFs</c>, el respaldo en <c>Respaldo</c> (con el código del lote en el nombre),
/// los descartados en la subcarpeta <c>Descartados</c> dentro de la carpeta de los PDFs y el informe en la
/// subcarpeta <c>Reportes</c> —o en la ruta de reportes configurada, con esa misma estructura.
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
    /// S163 (estructura corregida del analista): los descartados usan la misma estructura —año, mes en letras, día
    /// y código del lote— bajo la subcarpeta de descartados <b>dentro de la carpeta de los PDFs</b>; la carpeta de
    /// descartados de primer nivel, al lado de <c>PDFs</c>, ya no existe.
    /// </summary>
    [Fact]
    public void The_discarded_batch_folder_lives_inside_the_pdfs_folder_of_the_output_root()
    {
        DateTime created = new(2026, 11, 22, 9, 30, 0);

        Assert.Equal("PDFs", BatchFolderResolver.PdfFolderName);
        Assert.Equal("Descartados", BatchFolderResolver.DiscardedFolderName);
        string discardedRoot = BatchFolderResolver.DiscardRoot(Root, null)!;

        Assert.Equal(Path.Combine(Root, "PDFs", "Descartados"), discardedRoot);
        Assert.Equal(
            Path.Combine(Root, "PDFs", "Descartados", "2026", "NOVIEMBRE", "22", "LOT-048"),
            BatchFolderResolver.DiscardedBatchFolder(discardedRoot, created, "LOT-048"));
        Assert.NotEqual(
            Path.Combine(Root, "Descartados", "2026", "NOVIEMBRE", "22", "LOT-048"),
            BatchFolderResolver.DiscardedBatchFolder(Root, created, "LOT-048"));
    }

    /// <summary>
    /// S163: la raíz de los descartados por omisión es la subcarpeta <c>Descartados</c> dentro de la carpeta de los
    /// PDFs de la raíz de salida —o de la salida local si no hay carpeta de salida—; con una carpeta configurada
    /// ese lugar no se consulta.
    /// </summary>
    [Fact]
    public void The_discard_root_is_the_Discarded_subfolder_inside_the_pdfs_folder()
    {
        string local = Path.Combine("C:", "Local", "FonPrebel", "Salida");

        Assert.Equal(Path.Combine(Root, "PDFs", "Descartados"), BatchFolderResolver.DiscardRoot(Root, local));
        Assert.Equal(Path.Combine(local, "PDFs", "Descartados"), BatchFolderResolver.DiscardRoot(null, local));
        Assert.Equal(
            Path.Combine(local, "PDFs", "Descartados"),
            BatchFolderResolver.DiscardRoot("   ", $"  {local}  "));
        Assert.Null(BatchFolderResolver.DiscardRoot(null, null));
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
            Path.Combine(Path.Combine(Root, BatchFolderResolver.PdfFolderName), BatchFolderResolver.DiscardedFolderName),
            created,
            "LOT-048");

        Assert.Equal(first, second);
        Assert.Equal(Path.Combine(Root, "2026", "NOVIEMBRE", "22", "LOT-048"), report);
        Assert.Equal(first, pdf);
        Assert.Equal(Path.Combine(Root, "Respaldo", "2026", "NOVIEMBRE", "22", "Respaldos LOT-048.xlsx"), backup);
        Assert.Equal(Path.Combine(Root, "PDFs", "Descartados", "2026", "NOVIEMBRE", "22", "LOT-048"), discarded);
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

    /// <summary>
    /// S163 (spec 0.59, reglas 1-3): la ruta de reportes configurada manda; sin ella el informe va en la
    /// subcarpeta <c>Reportes</c> de la raíz de salida —o de la salida local si no hay carpeta de salida—, y la
    /// raíz sólo vuelve nula cuando no hay ningún lugar donde resolverla.
    /// </summary>
    [Fact]
    public void The_reports_root_is_the_configured_reports_folder_or_the_outputs_Reportes_subfolder()
    {
        string local = Path.Combine("C:", "Local", "FonPrebel", "Salida");

        Assert.Equal("Reportes", BatchFolderResolver.ReportsFolderName);
        Assert.Equal(Path.Combine("C:", "Informes"), BatchFolderResolver.ReportsRoot(@"C:\Informes", Root, local));
        Assert.Equal(Path.Combine(Root, "Reportes"), BatchFolderResolver.ReportsRoot(null, Root, local));
        Assert.Equal(Path.Combine(Root, "Reportes"), BatchFolderResolver.ReportsRoot("   ", $"  {Root}  ", local));
        Assert.Equal(Path.Combine(local, "Reportes"), BatchFolderResolver.ReportsRoot(null, null, local));
        Assert.Null(BatchFolderResolver.ReportsRoot(null, null, null));
        Assert.Null(BatchFolderResolver.ReportsRoot("  ", "  ", " "));
    }

    /// <summary>
    /// S163: con la raíz de salida como raíz, el informe sin ruta configurada queda en
    /// <c>&lt;raíz&gt;\Reportes\AAAA\MES EN LETRAS\DÍA\CÓDIGO\</c>, al lado de <c>PDFs</c>, <c>Respaldo</c>,
    /// <c>Logs</c> y <c>Descartados</c>, y nunca dentro de la carpeta de los PDFs.
    /// </summary>
    [Fact]
    public void The_report_without_a_configured_route_lives_in_the_outputs_Reportes_subfolder()
    {
        DateTime created = new(2026, 12, 22, 9, 30, 0);
        string reportsRoot = BatchFolderResolver.ReportsRoot(null, Root, null)!;

        Assert.Equal(
            Path.Combine(Root, "Reportes", "2026", "DICIEMBRE", "22", "LOT-001", "Informe de notificaciones LOT-001.xlsx"),
            Path.Combine(
                BatchFolderResolver.ReportBatchFolder(reportsRoot, created, "LOT-001"),
                "Informe de notificaciones LOT-001.xlsx"));
    }
}

using System.IO;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S143 (§2.12.2 y §2.28 r9/r15): la carpeta del lote la calcula un solo resolvedor y es siempre
/// <c>&lt;raíz&gt;\AAAA\MES EN LETRAS\DÍA\CÓDIGO DEL LOTE</c>, con el año, el mes y el día de la fecha de creación
/// del lote, el mes en español y en mayúsculas y el día sin ceros. Los descartados usan la misma estructura bajo su
/// propia raíz.
/// </summary>
public sealed class BatchFolderResolverTests
{
    private static readonly string Root = Path.Combine("C:", "Salida");

    /// <summary>El ejemplo real de la regla: lote 48 creado el 22/11/2026 → <c>2026\NOVIEMBRE\22\LOT-048</c>.</summary>
    [Fact]
    public void The_batch_folder_is_the_creation_year_month_in_letters_and_day_with_the_batch_code()
    {
        string folder = BatchFolderResolver.BatchFolder(Root, new DateTime(2026, 11, 22, 9, 30, 0), "LOT-048");

        Assert.Equal(Path.Combine(Root, "2026", "NOVIEMBRE", "22", "LOT-048"), folder);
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
    /// §2.28 r9: los descartados usan la misma estructura —año, mes en letras, día y código del lote— bajo su
    /// propia raíz.
    /// </summary>
    [Fact]
    public void The_discarded_batch_folder_uses_the_same_structure_under_its_own_root()
    {
        string discarded = Path.Combine("C:", "Descartados");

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

        Assert.Equal(Path.Combine(Root, "2026", "DICIEMBRE", "31", "LOT-007"), folder);
        Assert.DoesNotContain("ENERO", folder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>La misma fecha de creación y el mismo código dan siempre la misma carpeta.</summary>
    [Fact]
    public void The_same_batch_and_the_same_creation_date_always_give_the_same_folder()
    {
        DateTime created = new(2026, 11, 22, 9, 30, 0);

        string first = BatchFolderResolver.BatchFolder(Root, created, "LOT-048");
        string second = BatchFolderResolver.BatchFolder($"  {Root}  ", created, "  LOT-048  ");
        string report = Path.GetDirectoryName(Path.Combine(first, "Informe de notificaciones LOT-048.xlsx"))!;
        string pdf = Path.GetDirectoryName(Path.Combine(first, "JUBILADO COMPLETO.pdf"))!;
        string backup = Path.GetDirectoryName(Path.Combine(first, "PLANILLA DE COBROS 2026 - 2026-11-22 09-30-00.xlsx"))!;
        string discarded = BatchFolderResolver.DiscardedBatchFolder(
            Path.Combine(Root, DiscardedFolderPolicy.DefaultFolderName),
            created,
            "LOT-048");

        Assert.Equal(first, second);
        Assert.Equal(first, report);
        Assert.Equal(first, pdf);
        Assert.Equal(first, backup);
        Assert.Equal(Path.Combine(Root, DiscardedFolderPolicy.DefaultFolderName, "2026", "NOVIEMBRE", "22", "LOT-048"), discarded);
    }

    /// <summary>
    /// §2.12.1: con carpeta de salida configurada el respaldo va en la carpeta del lote, junto a los PDFs y al
    /// informe.
    /// </summary>
    [Fact]
    public void The_backup_folder_is_the_batch_folder_when_the_output_folder_is_configured()
    {
        string folder = BatchFolderResolver.BackupFolder(
            Root,
            "LOT-048",
            new DateTime(2026, 11, 22, 9, 30, 0),
            Path.Combine("C:", "datos", "PLANILLA DE COBROS 2026.xlsx"),
            2026,
            11);

        Assert.Equal(Path.Combine(Root, "2026", "NOVIEMBRE", "22", "LOT-048"), folder);
        Assert.True(BatchFolderResolver.UsesBatchFolder(Root, "LOT-048", new DateTime(2026, 11, 22)));
    }

    /// <summary>
    /// Sin carpeta de salida configurada —la fase 2 escribe igual— el respaldo se queda donde ha ido siempre:
    /// <c>Respaldo\AAAA\MM</c> junto a la PLANILLA, con el período de su hoja.
    /// </summary>
    [Fact]
    public void The_backup_folder_without_an_output_folder_keeps_the_former_place_next_to_the_planilla()
    {
        string planilla = Path.Combine("C:", "datos", "PLANILLA DE COBROS 2026.xlsx");

        string folder = BatchFolderResolver.BackupFolder(
            outputFolder: null,
            "LOT-048",
            new DateTime(2026, 11, 22, 9, 30, 0),
            planilla,
            2026,
            8);

        Assert.Equal(Path.Combine("C:", "datos", "Respaldo", "2026", "08"), folder);
        Assert.False(BatchFolderResolver.UsesBatchFolder(null, "LOT-048", new DateTime(2026, 11, 22)));
    }
}

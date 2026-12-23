using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S158 y S164 (specs 0.56 y 0.60, §2.12.1 y §2.12.2): la copia de respaldo del Excel de insumos vive en la
/// subcarpeta «Respaldo» de la raíz de salida —<c>&lt;raíz&gt;\Respaldo\AAAA\MES EN LETRAS\DÍA\&lt;nombre original&gt; &lt;CÓDIGO&gt;.xlsx</c>—,
/// no dentro de la carpeta del lote ni junto a la PLANILLA, se llama como el archivo original con el código del
/// lote al final, y cada lote tiene el suyo para que «Cancelar y deshacer» restaure el de esa ejecución.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class BackupFileTests
{
    /// <summary>
    /// S158 y S164: el respaldo de la corrida queda verificado en <c>…\Respaldo\…\&lt;nombre original&gt; &lt;CÓDIGO&gt;.xlsx</c>,
    /// con la carpeta del día y no la del lote, y el lugar viejo junto a la PLANILLA no se crea.
    /// </summary>
    [Fact]
    public async Task S158_the_backup_goes_in_the_Respaldo_folder_of_the_day_named_like_the_original_file()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();

        (string code, string backup) = LatestBackup(fixture);

        Assert.True(File.Exists(backup), $"El respaldo de la PLANILLA tenía que quedar en {backup}.");
        Assert.Equal(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(backup));

        // La carpeta de los PDFs no lleva respaldos: sólo el PDF de su jubilado.
        Assert.Equal(
            new[] { ExecutionPdfFixture.PdfFileNameFor(ExecutionPdfFixture.CompleteCedula) },
            Directory.GetFiles(fixture.BatchFolder).Select(file => Path.GetFileName(file) ?? string.Empty).ToArray());

        // El respaldo vive en la subcarpeta «Respaldo» de la raíz de salida, no en la carpeta de los PDFs ni junto
        // a la PLANILLA, y se llama como el archivo original con el código del lote al final (S164).
        Assert.StartsWith(
            Path.Combine(fixture.OutputFolder, "Respaldo"),
            backup,
            StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith($"{fixture.OriginalPlanillaFileNameWithoutExtension} {code}.xlsx", backup, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(fixture.PlanillaPath)!, "Respaldo")));
    }

    /// <summary>
    /// S158: dos lotes del mismo día tienen cada uno su archivo en la misma carpeta «Respaldos», así que
    /// «Cancelar y deshacer» restaura el respaldo de su propia ejecución y no el de otra.
    /// </summary>
    [Fact]
    public async Task S158_each_batch_keeps_and_restores_the_backup_of_its_own_lot()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports, withIncompleteRetiree: false);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);
        await fixture.RunAsync();

        (string firstCode, string firstBackup) = LatestBackup(fixture);
        int firstExecution = LatestExecutionId(fixture);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);
        await fixture.RunAsync();

        (string secondCode, string secondBackup) = LatestBackup(fixture);
        int secondExecution = LatestExecutionId(fixture);

        Assert.NotEqual(firstCode, secondCode);
        Assert.NotEqual(firstBackup, secondBackup);
        Assert.Equal(Path.GetDirectoryName(firstBackup), Path.GetDirectoryName(secondBackup));
        Assert.True(File.Exists(firstBackup), "El respaldo del primer lote no se toca con el segundo.");
        Assert.True(File.Exists(secondBackup));

        // El punto de restauración que usa «Cancelar y deshacer» es el del respaldo de ESA ejecución.
        PlanillaRestorePoint? firstPoint = await fixture.State.FindPlanillaRestoreAsync(firstExecution);
        PlanillaRestorePoint? secondPoint = await fixture.State.FindPlanillaRestoreAsync(secondExecution);

        Assert.Equal(firstBackup, firstPoint?.BackupPath);
        Assert.Equal(secondBackup, secondPoint?.BackupPath);
    }

    /// <summary>
    /// S158: sin carpeta de salida configurada —las fases 1 y 2 corren igual— el respaldo usa la misma estructura
    /// bajo la salida local de la aplicación y no vuelve al lugar viejo junto a la PLANILLA.
    /// </summary>
    [Fact]
    public async Task S158_without_an_output_folder_the_backup_goes_under_the_local_salida_folder()
    {
        using ExecutionPdfFixture fixture = new(withOutputFolder: false, withIncompleteRetiree: false);

        await fixture.RunAsync();

        (string code, string backup) = LatestBackup(fixture);

        Assert.StartsWith(
            Path.Combine(fixture.Paths.Root, "Salida", "Respaldo"),
            backup,
            StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(backup), $"El respaldo de la PLANILLA tenía que quedar en {backup}.");
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(fixture.PlanillaPath)!, "Respaldo")));
    }

    /// <summary>
    /// S158 y S164: el respaldo del lote más reciente —su código y la ruta exacta
    /// <c>&lt;carpeta del día&gt;\&lt;nombre original&gt; &lt;CÓDIGO&gt;.xlsx</c>, calculada desde la fecha de creación
    /// del lote y el nombre del archivo de insumos.
    /// </summary>
    private static (string Code, string BackupPath) LatestBackup(ExecutionPdfFixture fixture)
    {
        string code = fixture.BatchCode;

        using AppDbContext context = fixture.Context();
        Batch batch = context.Batches.Single(row => row.Code == code);
        string root = string.IsNullOrWhiteSpace(RootOf(fixture, batch))
            ? Path.Combine(fixture.Paths.Root, "Salida")
            : RootOf(fixture, batch)!;
        string backup = FonPrebel.Application.Services.BatchFolderResolver.BackupPath(
            root,
            batch.CreatedAtUtc.ToLocalTime(),
            batch.Code,
            fixture.OriginalPlanillaFileName);

        return (code, backup);
    }

    private static string? RootOf(ExecutionPdfFixture fixture, Batch batch) =>
        fixture.WithOutputFolder ? fixture.OutputFolder : null;

    private static int LatestExecutionId(ExecutionPdfFixture fixture)
    {
        using AppDbContext context = fixture.Context();

        return context.BatchExecutions.OrderBy(row => row.Id).Last().Id;
    }
}

using FonPrebel.Application.Execution;

namespace FonPrebel.Tests.Presentation.Execution;

/// <summary>
/// S64: el catálogo de los 25 subprocesos es la única fuente de verdad de cuántas partes tiene el anillo de
/// cada fase (5/8/5/4/3) y del orden en que se cierran.
/// </summary>
public sealed class SubprocessCatalogTests
{
    /// <summary>Los subprocesos que la corrida de las fases 1 y 2 cierra de verdad (A74).</summary>
    private static readonly PhaseSubprocess[] ClosedByTheRun =
    [
        PhaseSubprocess.Phase1ReadsBase,
        PhaseSubprocess.Phase1ReadsPlanilla,
        PhaseSubprocess.Phase1CountsRows,
        PhaseSubprocess.Phase2BuildsIndex,
        PhaseSubprocess.Phase2SetsAsideInconsistencies,
        PhaseSubprocess.Phase2ConfirmsWrite,
        PhaseSubprocess.Phase2BacksUpWorkbook,
        PhaseSubprocess.Phase2WritesValues,
        PhaseSubprocess.Phase2VerifiesWrite,
        PhaseSubprocess.Phase2ReplacesWorkbook,
    ];

    /// <summary>Los tres que la aplicación todavía no hace: quedan en A77.</summary>
    private static readonly PhaseSubprocess[] NotBuiltYet =
    [
        PhaseSubprocess.Phase1ChecksDestinationNotLocked,
        PhaseSubprocess.Phase1RecordsBatch,
        PhaseSubprocess.Phase2RecordsBatch,
    ];

    [Fact]
    public void The_catalog_has_the_twenty_five_subprocesses_of_the_five_phases()
    {
        Assert.Equal(25, SubprocessCatalog.All.Count);
        Assert.Equal(25, SubprocessCatalog.Total);
        Assert.Equal(25, Enum.GetValues<PhaseSubprocess>().Length);
    }

    [Fact]
    public void Each_phase_has_the_counts_the_ring_draws()
    {
        Assert.Equal(5, SubprocessCatalog.CountForPhase(1));
        Assert.Equal(8, SubprocessCatalog.CountForPhase(2));
        Assert.Equal(5, SubprocessCatalog.CountForPhase(3));
        Assert.Equal(4, SubprocessCatalog.CountForPhase(4));
        Assert.Equal(3, SubprocessCatalog.CountForPhase(5));

        Assert.Equal(25, new[] { 1, 2, 3, 4, 5 }.Sum(SubprocessCatalog.CountForPhase));
    }

    [Fact]
    public void The_catalog_is_in_phase_order_and_inside_each_phase_in_execution_order()
    {
        Assert.Equal(
            [
                PhaseSubprocess.Phase1ReadsBase,
                PhaseSubprocess.Phase1ReadsPlanilla,
                PhaseSubprocess.Phase1CountsRows,
                PhaseSubprocess.Phase1ChecksDestinationNotLocked,
                PhaseSubprocess.Phase1RecordsBatch,
            ],
            SubprocessCatalog.ForPhase(1).Select(step => step.Id));

        Assert.Equal(
            [
                PhaseSubprocess.Phase2BuildsIndex,
                PhaseSubprocess.Phase2SetsAsideInconsistencies,
                PhaseSubprocess.Phase2ConfirmsWrite,
                PhaseSubprocess.Phase2BacksUpWorkbook,
                PhaseSubprocess.Phase2WritesValues,
                PhaseSubprocess.Phase2VerifiesWrite,
                PhaseSubprocess.Phase2ReplacesWorkbook,
                PhaseSubprocess.Phase2RecordsBatch,
            ],
            SubprocessCatalog.ForPhase(2).Select(step => step.Id));

        Assert.Equal(
            [
                PhaseSubprocess.Phase3ChecksOutputFolder,
                PhaseSubprocess.Phase3GeneratesPdfs,
                PhaseSubprocess.Phase3ProtectsPdfs,
                PhaseSubprocess.Phase3SavesPdfs,
                PhaseSubprocess.Phase3RecordsRecipients,
            ],
            SubprocessCatalog.ForPhase(3).Select(step => step.Id));

        Assert.Equal(
            [
                PhaseSubprocess.Phase4PreparesMailingList,
                PhaseSubprocess.Phase4SendsEmails,
                PhaseSubprocess.Phase4RecordsDeliveries,
                PhaseSubprocess.Phase4SkipsConfirmedOnResume,
            ],
            SubprocessCatalog.ForPhase(4).Select(step => step.Id));

        Assert.Equal(
            [
                PhaseSubprocess.Phase5BuildsReportTables,
                PhaseSubprocess.Phase5WritesReport,
                PhaseSubprocess.Phase5ClosesBatch,
            ],
            SubprocessCatalog.ForPhase(5).Select(step => step.Id));

        Assert.Equal(
            new[] { 1, 2, 3, 4, 5 }.SelectMany(SubprocessCatalog.ForPhase).Select(step => step.Id),
            SubprocessCatalog.All.Select(step => step.Id));
    }

    [Fact]
    public void Every_subprocess_knows_its_phase_and_its_spanish_label()
    {
        Assert.All(SubprocessCatalog.All, step => Assert.Equal(step.Id.ToString()[5] - '0', step.Phase));

        Assert.Equal("Revisa la BASE", SubprocessCatalog.ForPhase(1)[0].Name);
        Assert.Equal("Cruza los dos archivos y arma el llenado", SubprocessCatalog.ForPhase(2)[0].Name);
        Assert.Equal("Prepara la lista de correos disponibles", SubprocessCatalog.ForPhase(4)[0].Name);
        Assert.Equal("Cierra el lote", SubprocessCatalog.ForPhase(5)[2].Name);
    }

    [Fact]
    public void Every_subprocess_has_a_label_and_no_id_repeats()
    {
        Assert.All(SubprocessCatalog.All, step => Assert.False(string.IsNullOrWhiteSpace(step.Name)));
        Assert.Equal(25, SubprocessCatalog.All.Select(step => step.Id).Distinct().Count());

        // Las fases 1 y 2 comparten el rótulo del registro del lote: son dos subprocesos distintos.
        Assert.Equal(
            "Deja registrado el lote y las horas",
            SubprocessCatalog.ForPhase(1)[4].Name);
        Assert.Equal(
            "Deja registrado el lote y las horas",
            SubprocessCatalog.ForPhase(2)[7].Name);
    }

    [Fact]
    public void The_subprocesses_the_run_closes_exist_in_the_catalog()
    {
        Assert.All(ClosedByTheRun, id => Assert.Contains(id, SubprocessCatalog.All.Select(step => step.Id)));
        Assert.All(NotBuiltYet, id => Assert.Contains(id, SubprocessCatalog.All.Select(step => step.Id)));
    }
}

using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A77 (F1-4, §3 fase 1 paso 4): antes de respaldar y de escribir, la corrida comprueba que la PLANILLA no esté
/// abierta en otro programa. Si está tomada se detiene sin tocar el archivo, dice cuál es y deja sin cerrar el
/// paso que comprueba el archivo; si está libre, ese paso se cierra y la fase 1 avanza a 4 de 5.
/// </summary>
public sealed class ExecutionDestinationLockedTests : IDisposable
{
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";

    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "fonprebel-destino-" + Guid.NewGuid().ToString("N"));

    private readonly string _planilla;

    public ExecutionDestinationLockedTests()
    {
        Directory.CreateDirectory(_folder);
        _planilla = Path.Combine(_folder, PlanillaFileName);
        File.WriteAllBytes(_planilla, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>
    /// Con la PLANILLA tomada por otro programa la corrida se detiene antes del respaldo: no se escribe, no se
    /// pregunta y el original queda byte a byte como estaba.
    /// </summary>
    [Fact]
    public async Task A_locked_planilla_stops_the_run_before_the_backup_and_leaves_the_file_untouched()
    {
        using RunFixture fixture = Fixture();

        byte[] before = File.ReadAllBytes(_planilla);

        using (FileStream held = new(_planilla, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await fixture.Execution.StartCommand.ExecuteAsync(null);
        }

        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(0, fixture.Dialog.RequestCount);
        Assert.Equal(before, File.ReadAllBytes(_planilla));
        // Nada más apareció en la carpeta: ni respaldo, ni temporal, ni archivo nuevo.
        Assert.Equal([PlanillaFileName], Files());
    }

    /// <summary>El aviso nombra el archivo, dice qué hacer y deja la fase 1 con error.</summary>
    [Fact]
    public async Task A_locked_planilla_is_reported_with_its_name_and_what_to_do()
    {
        using RunFixture fixture = Fixture();

        using (FileStream held = new(_planilla, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await fixture.Execution.StartCommand.ExecuteAsync(null);
        }

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Equal(RunPhaseItem.PendingState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains(PlanillaFileName, fixture.Execution.ReadPhase.Detail, StringComparison.Ordinal);
        Assert.Contains(PlanillaFileName, fixture.Execution.RunResultText, StringComparison.Ordinal);
        Assert.Contains("Ciérrala", fixture.Execution.RunResultText, StringComparison.Ordinal);
        Assert.Contains("play", fixture.Execution.RunResultText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>La corrida detenida por el archivo tomado conserva el avance alcanzado (S91).</summary>
    [Fact]
    public async Task A_locked_planilla_keeps_the_progress_achieved_instead_of_resetting_the_rings()
    {
        using RunFixture fixture = Fixture();

        using (FileStream held = new(_planilla, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await fixture.Execution.StartCommand.ExecuteAsync(null);
        }

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Equal(3, fixture.Execution.RunProgress.For(1).ClosedCount);
        Assert.Equal(3, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(12, fixture.Execution.RunProgress.Percent);
        Assert.Equal(3, fixture.Execution.Phases[0].ClosedCount);
        Assert.All(
            fixture.Execution.Phases.Where(phase => phase.Number > 1),
            phase => Assert.Equal(0, phase.ClosedCount));
    }

    /// <summary>Con la PLANILLA libre, el paso se cierra y el resto del flujo sigue igual.</summary>
    [Fact]
    public async Task A_free_planilla_closes_the_lock_check_subprocess_and_the_run_keeps_working()
    {
        using RunFixture fixture = Fixture();

        SubprocessState? lockStateWhileWriting = null;
        SubprocessState? recordsStateWhileWriting = null;
        int closedWhileWriting = 0;
        int totalWhileWriting = 0;

        fixture.Writer.WhileWriting = () =>
        {
            PhaseProgress writing = fixture.Execution.RunProgress.For(1);

            lockStateWhileWriting = writing.StateOf(PhaseSubprocess.Phase1ChecksDestinationNotLocked);
            recordsStateWhileWriting = writing.StateOf(PhaseSubprocess.Phase1RecordsBatch);
            closedWhileWriting = writing.ClosedCount;
            totalWhileWriting = writing.Total;
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(SubprocessState.Closed, lockStateWhileWriting);
        Assert.Equal(4, closedWhileWriting);
        Assert.Equal(5, totalWhileWriting);
        // El registro del lote es la quinta parte y llega con la segunda parte de A77: queda sin cerrar.
        Assert.NotEqual(SubprocessState.Closed, recordsStateWhileWriting);
        Assert.Equal(1, fixture.Writer.ApplyCalls);
        Assert.Equal(_planilla, fixture.Writer.LastPath);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);

        // S91: terminada la corrida, los anillos conservan el avance logrado.
        Assert.Equal(16, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(4, fixture.Execution.RunProgress.For(1).ClosedCount);
        Assert.Equal(7, fixture.Execution.RunProgress.For(2).ClosedCount);
        Assert.Equal(5, fixture.Execution.RunProgress.For(3).ClosedCount);
    }

    /// <summary>El aviso está en tuteo colombiano —nunca voseo— y nombra el archivo.</summary>
    [Fact]
    public void The_spanish_notice_names_the_file_and_has_no_voseo()
    {
        string detail = ExecutionNotices.DestinationLockedDetail(PlanillaFileName);
        string outcome = ExecutionNotices.DestinationLockedOutcome(PlanillaFileName);

        Assert.Contains(PlanillaFileName, detail, StringComparison.Ordinal);
        Assert.Contains(PlanillaFileName, outcome, StringComparison.Ordinal);

        string[] voseo =
        [
            "cerrá", "volvé", "presioná", "revisá", "fijate", "tenés", "podés", "hacé", "esperá", "intentá",
        ];

        Assert.All(voseo, form => Assert.DoesNotContain(form, detail, StringComparison.OrdinalIgnoreCase));
        Assert.All(voseo, form => Assert.DoesNotContain(form, outcome, StringComparison.OrdinalIgnoreCase));
    }

    private RunFixture Fixture()
    {
        RunFixture fixture = new();
        fixture.Store[AppConfigurationKeys.PlanillaPath] = _planilla;
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        return fixture;
    }

    private string[] Files() =>
        [.. Directory.EnumerateFiles(_folder).Select(Path.GetFileName).OfType<string>().Order()];
}

using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Serilog;
using Wpf.Ui.Controls;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A79 y §2.17: cuando la verificación posterior rechaza la escritura de la PLANILLA, el analista ve una alerta
/// en español que nombra el archivo y el motivo y dice que el original quedó intacto, y la falla queda en
/// <c>errores.log</c>, que es donde van las fallas de la aplicación. Antes llegaba como excepción sin controlar
/// al depurador.
/// </summary>
/// <remarks>
/// La corrida escribe por la bitácora global de la aplicación, así que la prueba la redirige a su carpeta
/// temporal mientras dura y vive en la colección sin paralelismo para no pisar a las demás. El escritor es un
/// doble: ningún libro real se abre ni se escribe.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class ExecutionWriteRefusalTests : IDisposable
{
    private const string FileName = "PLANILLA DE COBROS 2026.xlsx";

    /// <summary>El rechazo tal como lo arma el escritor cuando la verificación no coincide.</summary>
    private const string RefusalReason =
        "No se reemplazó " + FileName + ": la verificación posterior a la escritura no coincidió con el plan. " +
        "La combinación I5:I8 de la hoja «AGOSTO 2026» no abarca exactamente las filas 5 a 8 en el archivo " +
        "escrito. El archivo original quedó como estaba.";

    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    private readonly ILogger _previous;

    public ExecutionWriteRefusalTests()
    {
        _paths = new AppPaths(_temp.Path);
        _previous = Log.Logger;
        Log.Logger = FonPrebelLogging.CreateConfiguration(_paths).CreateLogger();
    }

    public void Dispose()
    {
        Log.CloseAndFlush();
        Log.Logger = _previous;
        _temp.Dispose();
    }

    /// <summary>
    /// El rechazo no escapa como excepción: queda la fase 2 con error, la alerta dice el archivo y el motivo, y
    /// el archivo no se toca.
    /// </summary>
    [Fact]
    public async Task A_refused_write_reaches_the_screen_as_an_alert_with_the_file_and_the_reason()
    {
        using RunFixture fixture = Fixture(out string planilla);
        byte[] before = File.ReadAllBytes(planilla);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(before, File.ReadAllBytes(planilla));
        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);
        Assert.True(fixture.Execution.HasNotice);
        Assert.Equal(InfoBarSeverity.Error, fixture.Execution.NoticeSeverity);
        Assert.Contains(FileName, fixture.Execution.NoticeText, StringComparison.Ordinal);
        Assert.Contains("I5:I8", fixture.Execution.NoticeText, StringComparison.Ordinal);
        Assert.Contains("no abarca exactamente las filas 5 a 8", fixture.Execution.NoticeText, StringComparison.Ordinal);
        Assert.Contains("original quedó intacto", fixture.Execution.NoticeText, StringComparison.Ordinal);
    }

    /// <summary>El aviso del rechazo está en tuteo colombiano —nunca voseo— y nombra el archivo y el motivo.</summary>
    [Fact]
    public void The_refusal_notice_names_the_file_and_has_no_voseo()
    {
        string notice = ExecutionNotices.WriteRefusedNotice(
            FileName,
            "la combinación I5:I8 no abarca exactamente las filas 5 a 8");

        Assert.Contains(FileName, notice, StringComparison.Ordinal);
        Assert.Contains("la combinación I5:I8 no abarca exactamente las filas 5 a 8", notice, StringComparison.Ordinal);
        Assert.Contains("original quedó intacto", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("..", notice, StringComparison.Ordinal);

        string[] voseo =
        [
            "cerrá", "volvé", "presioná", "revisá", "fijate", "tenés", "podés", "hacé", "esperá", "intentá",
        ];

        Assert.All(voseo, form => Assert.DoesNotContain(form, notice, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// La falla de la aplicación va a <c>errores.log</c> con su nivel de error, la misma línea queda en
    /// <c>ejecucion.log</c> para no perder el orden del día, y §2.29 regla 5 suma la excepción de verdad: su
    /// tipo, su mensaje y el lugar donde ocurrió.
    /// </summary>
    [Fact]
    public async Task A_refused_write_is_an_error_in_errors_log_and_stays_in_execution_log()
    {
        using RunFixture fixture = Fixture(out _);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string[] errors = [.. LogFileReader.ReadLastLines(_paths.ErrorLogPath(_today), 50)];

        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \| ERROR \| ", errors[0]);
        Assert.Contains(FileName, errors[0], StringComparison.Ordinal);
        Assert.Contains("I5:I8", errors[0], StringComparison.Ordinal);

        // La excepción de verdad: el tipo y la traza de dónde ocurrió, no sólo el texto del motivo.
        Assert.Contains(errors, line => line.Contains(nameof(WorkbookWriteException), StringComparison.Ordinal));
        Assert.Contains(errors, line => line.TrimStart().StartsWith("at ", StringComparison.Ordinal));

        string[] execution = [.. LogFileReader.ReadLastLines(_paths.ExecutionLogPath(_today), 50)];

        Assert.Contains(execution, line => line.Contains("I5:I8", StringComparison.Ordinal));
    }

    /// <summary>La corrida que va a escribirse y el escritor que rechaza la escritura.</summary>
    /// <summary>
    /// Decir «no» en el modal de la escritura no completa la fase: el archivo no se toca y la fase queda
    /// cancelada. Antes se marcaba como completada y el anillo se pintaba al 100 % con todos los subprocesos
    /// llenos, sobre un archivo que nadie escribió.
    /// </summary>
    [Fact]
    public async Task Declining_the_write_leaves_the_phase_cancelled_and_nothing_written()
    {
        using RunFixture fixture = Fixture(out string planilla);
        byte[] before = File.ReadAllBytes(planilla);
        fixture.Dialog.Response = false;

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(before, File.ReadAllBytes(planilla));
        Assert.Equal(RunPhaseItem.CancelledState, fixture.Execution.CompletePhase.StateLabel);
        Assert.NotEqual(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
    }

    private RunFixture Fixture(out string planillaPath)
    {
        planillaPath = Path.Combine(_temp.Path, FileName);
        File.WriteAllBytes(planillaPath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);

        RunFixture fixture = new();
        fixture.Store[AppConfigurationKeys.PlanillaPath] = planillaPath;
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(5, "CUOTA MENSUAL", "10")],
            [],
            [new PlanillaFillMerge(5, 8, "TOTAL MENSUAL POLIZA")],
            [],
            [],
            []);
        fixture.Writer.Failure = new WorkbookWriteException(RefusalReason);

        return fixture;
    }
}

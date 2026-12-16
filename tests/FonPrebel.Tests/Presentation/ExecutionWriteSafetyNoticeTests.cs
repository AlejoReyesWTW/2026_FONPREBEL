using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Execution;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// La pantalla Ejecución informa la escritura segura: la línea de la verificación posterior, el nombre del
/// respaldo y, antes de escribir, el aviso de que la copia se hace igual. Todo en español llano.
/// </summary>
public sealed class ExecutionWriteSafetyNoticeTests
{
    /// <summary>La fase 2 muestra la verificación y el respaldo cuando el escritor los informó.</summary>
    [Fact]
    public void The_phase_two_detail_shows_the_verification_line_and_the_backup_name()
    {
        WorkbookWriteResult result = new(
            3,
            1,
            1,
            [],
            new WorkbookBackupResult(
                @"C:\datos\Respaldo\2026\08\PLANILLA DE COBROS 2026 - 2026-08-31 14-05-09.xlsx",
                20480,
                "A1B2C3"),
            new WorkbookVerification(3, 1, 1, []));

        string detail = ExecutionNotices.Written(result);

        Assert.Contains(
            "Verificado: 3 celdas, 1 fórmulas y 1 combinaciones coinciden con lo planeado.",
            detail,
            StringComparison.Ordinal);
        Assert.Contains("Respaldo verificado: PLANILLA DE COBROS 2026 - 2026-08-31 14-05-09.xlsx", detail, StringComparison.Ordinal);
    }

    /// <summary>Sin verificación ni respaldo no se inventa ninguno de los dos.</summary>
    [Fact]
    public void The_phase_two_detail_does_not_invent_a_verification_that_was_not_reported()
    {
        string detail = ExecutionNotices.Written(new WorkbookWriteResult(3, 1, 1, []));

        Assert.DoesNotContain("Verificado:", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Respaldo", detail, StringComparison.Ordinal);
        Assert.Contains("Escribe la PLANILLA", detail, StringComparison.Ordinal);
    }

    /// <summary>Antes de escribir, la confirmación avisa del respaldo y de que el original no se toca si falla.</summary>
    [Fact]
    public async Task The_confirmation_announces_the_backup_before_writing()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [new PlanillaFillValue(3, "TOTAL MENSUAL POLIZA", "10")],
            [],
            [],
            [],
            []);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string message = fixture.Dialog.LastMessage;

        Assert.Contains("copia de respaldo", message, StringComparison.Ordinal);
        Assert.Contains("carpeta Respaldo", message, StringComparison.Ordinal);
        Assert.Contains($"Respaldo\\{DateTime.Now.Year:0000}\\08", message, StringComparison.Ordinal);
        Assert.Contains("no se toca", message, StringComparison.Ordinal);
    }
}

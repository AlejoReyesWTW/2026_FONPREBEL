using System.IO;
using System.Windows.Controls;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Excel;
using FonPrebel.Tests.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.24 (spec 0.25): los dos avisos previos al arranque. «Si un archivo está abierto, el play no se habilita»: la
/// BASE o la PLANILLA tomada por otro programa deja el play inactivo y la alerta dice cuál cerrar. «La PLANILLA
/// tiene que llegar vacía en las dos columnas que se llenan»: si las celdas de póliza ya traen importes, se avisa
/// antes de empezar.
/// </summary>
/// <remarks>
/// Todo pasa por archivos reales en disco —una BASE que otro flujo tiene tomada y una PLANILLA de Excel armada con
/// OpenXml— y por la superficie que la pantalla expone: el habilitado del play y el texto de la alerta.
/// </remarks>
public sealed class ExecutionStartGuardsTests : IDisposable
{
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string SheetName = "AGOSTO";

    private readonly TempDirectory _folder = new();
    private readonly string _basePath;
    private readonly string _planillaPath;

    /// <summary>El gate de la configuración mínima: lo que decide si la configuración alcanza para empezar.</summary>
    private readonly ConfigurationReadinessGate _gate = new();

    public ExecutionStartGuardsTests()
    {
        _basePath = Path.Combine(_folder.Path, BaseFileName);
        _planillaPath = Path.Combine(_folder.Path, PlanillaFileName);

        // La BASE es un archivo cualquiera: para habilitar el play sólo importa que se pueda abrir para escribir.
        File.WriteAllBytes(_basePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_locked_input_leaves_the_play_inactive_and_the_alert_names_that_file()
    {
        Planilla(filledCuota: false);
        ExecutionViewModel screen = Screen();

        using (FileStream held = new(_basePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await screen.RefreshCommand.ExecuteAsync(null);

            Assert.True(screen.HasLockedInput);
            Assert.False(screen.CanStart, "con la BASE tomada por otro programa el play no se habilita.");
            Assert.False(screen.StartCommand.CanExecute(null));

            // La alerta nombra cuál de las dos es, el archivo y qué hacer.
            Assert.Contains("la BASE", screen.LockedInputText, StringComparison.Ordinal);
            Assert.Contains(BaseFileName, screen.LockedInputText, StringComparison.Ordinal);
            Assert.Contains("Ciérrala", screen.LockedInputText, StringComparison.Ordinal);
            Assert.Contains("otro programa", screen.LockedInputText, StringComparison.Ordinal);
            Assert.DoesNotContain(PlanillaFileName, screen.LockedInputText, StringComparison.Ordinal);

            // El tooltip del play dice lo mismo que la alerta: no hay dos explicaciones distintas.
            Assert.Equal(screen.LockedInputText, screen.StartToolTip);
        }

        // Cerrado el archivo, el play vuelve solo: no hay nada que reiniciar a mano.
        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.False(screen.HasLockedInput);
        Assert.True(screen.CanStart);
    }

    [Fact]
    public async Task A_locked_planilla_names_the_planilla_and_not_the_base()
    {
        Planilla(filledCuota: false);
        ExecutionViewModel screen = Screen();

        using (FileStream held = new(_planillaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await screen.RefreshCommand.ExecuteAsync(null);
        }

        Assert.True(screen.HasLockedInput);
        Assert.False(screen.CanStart);
        Assert.Contains("la PLANILLA", screen.LockedInputText, StringComparison.Ordinal);
        Assert.Contains(PlanillaFileName, screen.LockedInputText, StringComparison.Ordinal);
        Assert.DoesNotContain(BaseFileName, screen.LockedInputText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_both_inputs_free_the_play_is_enabled_and_there_is_no_alert()
    {
        Planilla(filledCuota: false);
        ExecutionViewModel screen = Screen();

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.False(screen.HasLockedInput);
        Assert.Equal(string.Empty, screen.LockedInputText);
        Assert.False(screen.HasFilledPolicyCells);
        Assert.True(screen.CanStart);
        Assert.True(screen.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_planilla_with_money_in_the_policy_cells_warns_before_starting()
    {
        Planilla(filledCuota: true);
        ExecutionViewModel screen = Screen();

        await screen.RefreshCommand.ExecuteAsync(null);

        // El aviso aparece antes de empezar: nada corrió todavía.
        Assert.False(screen.IsRunning);

        Assert.True(screen.HasFilledPolicyCells);
        Assert.Contains("CUOTA MENSUAL", screen.FilledPolicyCellsText, StringComparison.Ordinal);
        Assert.Contains("TOTAL MENSUAL", screen.FilledPolicyCellsText, StringComparison.Ordinal);
        Assert.Contains("Vacía", screen.FilledPolicyCellsText, StringComparison.Ordinal);
        Assert.Contains("no reemplaza", screen.FilledPolicyCellsText, StringComparison.Ordinal);

        // S88 (spec 0.38): la PLANILLA llena también bloquea el play, con su leyenda como explicación.
        Assert.False(screen.HasLockedInput);
        Assert.False(screen.CanStart, "con celdas llenas en la PLANILLA el play queda inactivo.");
        Assert.False(screen.StartCommand.CanExecute(null));
        Assert.False(screen.PrimaryActionIsEnabled);
        Assert.Equal(screen.FilledPolicyCellsText, screen.StartToolTip);
    }

    [Fact]
    public async Task The_two_alerts_are_visible_on_the_screen_and_go_away_when_the_condition_goes_away()
    {
        Planilla(filledCuota: true);
        ExecutionViewModel screen = Screen();

        await screen.RefreshCommand.ExecuteAsync(null);

        StaTest.Run(() =>
        {
            StartAlertsPanel panel = new() { DataContext = screen };

            VisualTreeSearch.Realize(panel);

            Border filled = Assert.IsType<Border>(panel.FindName("FilledPolicyCellsAlert"));
            Border locked = Assert.IsType<Border>(panel.FindName("LockedInputAlert"));

            Assert.Equal(
                System.Windows.Visibility.Visible,
                filled.Visibility);

            Assert.Equal(
                System.Windows.Visibility.Collapsed,
                locked.Visibility);

            TextBlock text = Assert.IsType<TextBlock>(panel.FindName("FilledPolicyCellsAlertText"));

            Assert.Contains("CUOTA MENSUAL", text.Text, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// S118 (T66) y S145: un lote avanzado con la fase 4 terminada no queda bloqueado por el aviso de celdas llenas
    /// —esas celdas las llenó la propia Fase 2— y el play ya no ofrece el informe: lo corre la corrida al terminar
    /// el envío, así que el play no lo reinicia por su cuenta.
    /// </summary>
    [Fact]
    public async Task Filled_policy_cells_do_not_block_an_advanced_batch_and_the_play_no_longer_offers_the_report()
    {
        Planilla(filledCuota: true);
        DateTime started = new(2026, 8, 1, 13, 0, 0, DateTimeKind.Utc);
        BatchStateSnapshot snapshot = new(
            7,
            "2026-08-007",
            2026,
            8,
            BatchStatus.COMPLETADO,
            started,
            "analista",
            [
                new ExecutionSnapshot(
                    11,
                    1,
                    BatchStatus.COMPLETADO,
                    started,
                    started,
                    null,
                    null,
                    [
                        new PhaseSnapshot(1, PhaseStatus.COMPLETADA, 4, 4),
                        new PhaseSnapshot(2, PhaseStatus.COMPLETADA, 2, 2),
                        new PhaseSnapshot(3, PhaseStatus.COMPLETADA, 1, 1),
                        new PhaseSnapshot(4, PhaseStatus.COMPLETADA, 1, 1),
                        new PhaseSnapshot(5, PhaseStatus.PENDIENTE, 0, null),
                    ]),
            ]);
        BatchRecipient sent = new()
        {
            Cedula = "10203040",
            FullName = "ANA PEREZ",
            Email = "ana@ejemplo.test",
            PdfStatus = PdfStatus.GENERADO,
            SendStatus = SendStatus.ENVIADO,
            ConfirmedAtUtc = started,
        };
        ExecutionViewModel screen = Screen(
            stateQuery: new AdvancedBatchQuery(snapshot),
            recipients: new FixedRecipients([sent]));

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.False(screen.HasFilledPolicyCells);
        Assert.True(screen.HasAdvancedBatch);
        Assert.False(screen.PrimaryActionIsEnabled);
        Assert.False(screen.StartCommand.CanExecute(null));
        Assert.Equal(ExecutionNotices.StartActionLegend, screen.PlayLegend);
        Assert.NotEqual("Generar informe de notificaciones", screen.PlayLegend);
        Assert.NotEqual("Reintentar envíos fallidos", screen.PlayLegend);
        Assert.False(screen.IsAwaitingSend);

        screen.Dispose();
    }

    /// <summary>
    /// La pantalla con la sonda real del producto: el lector de libros de verdad y la sonda de escritura de verdad,
    /// las dos apuntando a los archivos de esta prueba.
    /// </summary>
    private ExecutionViewModel Screen(
        IBatchStateQuery? stateQuery = null,
        IBatchRecipientService? recipients = null)
    {
        FakeRunConfigurationStore store = new();
        store[AppConfigurationKeys.ConsolidadoPath] = _basePath;
        store[AppConfigurationKeys.PlanillaPath] = _planillaPath;
        store[AppConfigurationKeys.ConsolidatedSheet] = SheetName;
        store[AppConfigurationKeys.PlanillaSheet] = SheetName;

        ExecutionViewModel screen = new(
            _gate,
            stateQuery: stateQuery,
            configurationStore: store,
            startReadinessProbe: new StartReadinessProbe(new OpenXmlWorkbookReader()),
            batchService: stateQuery is null ? null : new UnusedBatchService(),
            fingerprintService: stateQuery is null ? null : new UnusedFingerprints(),
            phaseExecutionService: stateQuery is null ? null : new UnusedPhases(),
            recipientService: recipients);

        _gate.Report(true);

        return screen;
    }

    /// <summary>
    /// La PLANILLA del mes: dos filas de póliza, la segunda con la cédula arrastrada. Con <paramref name="filledCuota"/>
    /// la primera trae un importe en <c>CUOTA MENSUAL</c>; sin él, las dos columnas que el proceso llena llegan vacías.
    /// </summary>
    private void Planilla(bool filledCuota)
    {
        CellPlan cuota = filledCuota
            ? CellPlan.Number("H", "48699.2")
            : CellPlan.Text("H", string.Empty);

        WorkbookFile.Create(
            _planillaPath,
            SheetPlan.With(
                SheetName,
                RowPlan.At(
                    2,
                    CellPlan.Text("B", "10203040"),
                    CellPlan.Text("C", "ANA PEREZ"),
                    CellPlan.Text("G", "81000602371"),
                    cuota),
                RowPlan.At(
                    3,
                    CellPlan.Text("G", "81000602372"),
                    CellPlan.Text("H", string.Empty))));
    }
}

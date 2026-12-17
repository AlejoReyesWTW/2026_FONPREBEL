using System.Diagnostics;
using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Excel;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S88 (spec 0.38, §2.24): los chequeos previos se vuelven a evaluar solos. Las celdas llenas de la PLANILLA y el
/// archivo tomado por otro programa dejan el play inactivo con su leyenda; al limpiar las celdas o cerrar el
/// archivo la leyenda desaparece y el play se habilita sin reiniciar; si el archivo vuelve a quedar lleno o
/// abierto, la leyenda vuelve y el play se inactiva.
/// </summary>
/// <remarks>
/// Todo pasa por libros reales en una carpeta temporal y por la sonda real del producto. El refresco se pide por
/// el mismo camino que usan la ventana y el vigilante (<see cref="ExecutionViewModel.RefreshStartChecksAsync"/>,
/// <see cref="ExecutionViewModel.NotifyInputsMayHaveChanged"/> y el vigilante de archivos) para no depender de
/// esperas largas ni de una ventana de WPF.
/// </remarks>
public sealed class ExecutionStartChecksRefreshTests : IDisposable
{
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";
    private const string SheetName = "AGOSTO";

    private static readonly TimeSpan WaitBudget = TimeSpan.FromSeconds(10);

    private readonly TempDirectory _folder = new();
    private readonly string _basePath;
    private readonly string _planillaPath;

    /// <summary>El gate de la configuración mínima: lo que decide si la configuración alcanza para empezar.</summary>
    private readonly ConfigurationReadinessGate _gate = new();

    public ExecutionStartChecksRefreshTests()
    {
        _basePath = Path.Combine(_folder.Path, BaseFileName);
        _planillaPath = Path.Combine(_folder.Path, PlanillaFileName);

        // La BASE es un archivo cualquiera: para habilitar el play sólo importa que se pueda abrir para escribir.
        File.WriteAllBytes(_basePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Filled_cells_block_the_play_and_cleaning_them_clears_the_alert_and_enables_it_again()
    {
        WritePlanilla(filledCuota: true);
        using ExecutionViewModel screen = Screen();

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasFilledPolicyCells);
        Assert.False(screen.HasLockedInput);
        Assert.False(screen.CanStart, "con celdas llenas el play queda inactivo.");
        Assert.False(screen.StartCommand.CanExecute(null));
        Assert.False(screen.PrimaryActionIsEnabled);
        Assert.False(screen.PrimaryActionCommand.CanExecute(null));
        Assert.Equal(screen.FilledPolicyCellsText, screen.StartToolTip);
        Assert.Contains("CUOTA MENSUAL", screen.FilledPolicyCellsText, StringComparison.Ordinal);
        Assert.Contains("Vacía", screen.FilledPolicyCellsText, StringComparison.Ordinal);

        // El analista limpia las celdas en Excel y guarda: el siguiente chequeo lo ve solo.
        WritePlanilla(filledCuota: false);
        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasFilledPolicyCells);
        Assert.Equal(string.Empty, screen.FilledPolicyCellsText);
        Assert.True(screen.CanStart);
        Assert.True(screen.StartCommand.CanExecute(null));
        Assert.True(screen.PrimaryActionIsEnabled);
        Assert.True(screen.PrimaryActionCommand.CanExecute(null));
        Assert.Equal(ExecutionNotices.StartReady, screen.StartToolTip);

        // Si la PLANILLA vuelve a quedar llena, vuelve el aviso y el play se inactiva otra vez.
        WritePlanilla(filledCuota: true);
        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasFilledPolicyCells);
        Assert.False(screen.CanStart);
        Assert.False(screen.PrimaryActionIsEnabled);
        Assert.Equal(screen.FilledPolicyCellsText, screen.StartToolTip);
    }

    [Fact]
    public async Task A_locked_file_blocks_the_play_and_closing_it_enables_it_on_the_next_check()
    {
        WritePlanilla(filledCuota: false);
        using ExecutionViewModel screen = Screen();

        await screen.RefreshStartChecksAsync();
        Assert.True(screen.CanStart);

        using (FileStream held = new(_planillaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await screen.RefreshStartChecksAsync();

            Assert.True(screen.HasLockedInput);
            Assert.Contains("la PLANILLA", screen.LockedInputText, StringComparison.Ordinal);
            Assert.Contains(PlanillaFileName, screen.LockedInputText, StringComparison.Ordinal);
            Assert.Contains("Ciérrala", screen.LockedInputText, StringComparison.Ordinal);
            Assert.False(screen.CanStart);
            Assert.False(screen.PrimaryActionIsEnabled);
            Assert.Equal(screen.LockedInputText, screen.StartToolTip);
        }

        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasLockedInput);
        Assert.Equal(string.Empty, screen.LockedInputText);
        Assert.True(screen.CanStart);
        Assert.True(screen.PrimaryActionIsEnabled);

        using (FileStream again = new(_planillaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await screen.RefreshStartChecksAsync();

            Assert.True(screen.HasLockedInput, "si el archivo vuelve a quedar abierto, el play se inactiva otra vez.");
            Assert.False(screen.CanStart);
            Assert.False(screen.PrimaryActionIsEnabled);
        }
    }

    [Fact]
    public async Task A_debounced_notice_refreshes_the_alert_by_itself_and_a_missing_planilla_does_not_break_it()
    {
        WritePlanilla(filledCuota: true);
        using ExecutionViewModel screen = Screen();
        screen.StartChecksDebounce = TimeSpan.FromMilliseconds(15);
        screen.WatchStartChecks();

        try
        {
            await screen.RefreshStartChecksAsync();
            Assert.True(screen.HasFilledPolicyCells);
            Assert.False(screen.CanStart);

            WritePlanilla(filledCuota: false);
            screen.NotifyInputsMayHaveChanged();

            await WaitUntilAsync(() => !screen.HasFilledPolicyCells && screen.CanStart);

            Assert.Equal(string.Empty, screen.FilledPolicyCellsText);
            Assert.True(screen.PrimaryActionIsEnabled);

            // Un archivo que no está —Excel lo está reemplazando o el analista lo movió— no rompe la comprobación:
            // no hay nada tomado y no hay celdas que leer.
            File.Delete(_planillaPath);
            await screen.RefreshStartChecksAsync();

            Assert.False(screen.HasLockedInput);
            Assert.Equal(string.Empty, screen.LockedInputText);
            Assert.False(screen.HasFilledPolicyCells);
            Assert.True(screen.CanStart);
        }
        finally
        {
            screen.StopWatchingStartChecks();
        }
    }

    [Fact]
    public async Task A_change_on_disk_refreshes_the_checks_by_itself()
    {
        WritePlanilla(filledCuota: false);
        using ExecutionViewModel screen = Screen();
        screen.StartChecksDebounce = TimeSpan.FromMilliseconds(15);
        screen.WatchStartChecks();

        try
        {
            await screen.RefreshStartChecksAsync();
            Assert.False(screen.HasFilledPolicyCells);
            Assert.True(screen.CanStart);

            WritePlanilla(filledCuota: true);

            await WaitUntilAsync(() => screen.HasFilledPolicyCells && !screen.CanStart);
            Assert.False(screen.PrimaryActionIsEnabled);
        }
        finally
        {
            screen.StopWatchingStartChecks();
        }
    }

    [Fact]
    public async Task Activating_the_section_reevaluates_the_start_checks()
    {
        WritePlanilla(filledCuota: true);
        using ExecutionViewModel screen = Screen();

        // Lo mismo que hace la vista al mostrarse la sección: empieza a vigilar y refresca el estado.
        screen.WatchStartChecks();

        try
        {
            await screen.RefreshCommand.ExecuteAsync(null);

            Assert.True(screen.HasFilledPolicyCells);
            Assert.False(screen.CanStart);
            Assert.False(screen.PrimaryActionIsEnabled);
        }
        finally
        {
            screen.StopWatchingStartChecks();
        }
    }

    [Fact]
    public async Task While_a_run_is_in_progress_the_automatic_check_does_not_touch_the_alerts()
    {
        WritePlanilla(filledCuota: false);
        using ExecutionViewModel screen = Screen();

        await screen.RefreshStartChecksAsync();
        Assert.False(screen.HasFilledPolicyCells);

        screen.IsRunning = true;

        WritePlanilla(filledCuota: true);
        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasFilledPolicyCells, "con una corrida en curso el refresco automático no cambia los avisos.");
        Assert.Equal(string.Empty, screen.FilledPolicyCellsText);
    }

    [Fact]
    public async Task The_checks_also_refresh_with_a_loaded_batch()
    {
        WritePlanilla(filledCuota: true);
        using ExecutionViewModel screen = Screen();
        screen.HasBatch = true;

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasFilledPolicyCells);
        Assert.False(screen.CanStart);

        WritePlanilla(filledCuota: false);
        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasFilledPolicyCells);
        Assert.True(screen.CanStart);
        Assert.True(screen.PrimaryActionIsEnabled);
    }

    /// <summary>La pantalla con la sonda real del producto sobre los archivos de esta prueba.</summary>
    private ExecutionViewModel Screen()
    {
        FakeRunConfigurationStore store = new();
        store[AppConfigurationKeys.ConsolidadoPath] = _basePath;
        store[AppConfigurationKeys.PlanillaPath] = _planillaPath;
        store[AppConfigurationKeys.ConsolidatedSheet] = SheetName;
        store[AppConfigurationKeys.PlanillaSheet] = SheetName;

        ExecutionViewModel screen = new(
            _gate,
            configurationStore: store,
            startReadinessProbe: new StartReadinessProbe(new OpenXmlWorkbookReader()));

        _gate.Report(true);

        return screen;
    }

    /// <summary>
    /// Guarda la PLANILLA como lo hace Excel: escribe en un archivo temporal y reemplaza el real de un solo paso.
    /// </summary>
    private void WritePlanilla(bool filledCuota)
    {
        string temp = Path.Combine(_folder.Path, $"guardando-{Guid.NewGuid():N}.xlsx");
        CellPlan cuota = filledCuota
            ? CellPlan.Number("H", "48699.2")
            : CellPlan.Text("H", string.Empty);

        WorkbookFile.Create(
            temp,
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

        File.Move(temp, _planillaPath, overwrite: true);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        Stopwatch clock = Stopwatch.StartNew();

        while (!condition())
        {
            if (clock.Elapsed > WaitBudget)
            {
                Assert.Fail($"La condición no se cumplió en {WaitBudget.TotalSeconds} s.");
            }

            await Task.Delay(15);
        }
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Excel;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S152: antes de dejar jugar, la pantalla comprueba que las rutas de los insumos no estén cruzadas. El mismo
/// archivo y la misma hoja en la BASE y en la PLANILLA dejan el play inactivo con una leyenda amarilla que dice qué
/// está mal y dónde se corrige; una hoja de la BASE sin ningún importe en <c>CUOTA MENSUAL</c> también, nombrando
/// el archivo, la hoja y la columna. Con las rutas correctas no hay leyenda y el play se habilita.
/// </summary>
/// <remarks>
/// Todo pasa por libros reales en una carpeta temporal, la sonda de escritura del producto y la configuración en
/// memoria: la prueba mira sólo lo que la pantalla expone —el habilitado del play y el texto de la leyenda.
/// </remarks>
public sealed class ExecutionInputRoutesTests : IDisposable
{
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";
    private const string SheetName = "NOVIEMBRE 2026";
    private const string Cedula = "900000001";
    private const string Poliza = "81000602371";

    private readonly TempDirectory _folder = new();
    private readonly string _basePath;
    private readonly string _planillaPath;

    /// <summary>El gate de la configuración mínima: lo que decide si la configuración alcanza para empezar.</summary>
    private readonly ConfigurationReadinessGate _gate = new();

    public ExecutionInputRoutesTests()
    {
        _basePath = Path.Combine(_folder.Path, BaseFileName);
        _planillaPath = Path.Combine(_folder.Path, PlanillaFileName);
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Crossed_input_routes_block_the_play_and_the_legend_says_what_is_wrong_and_where_to_fix_it()
    {
        // El caso real: el analista puso el mismo archivo como BASE y como PLANILLA.
        BaseWithAmounts();
        FakeRunConfigurationStore store = Store(basePath: _basePath, planillaPath: _basePath);
        using ExecutionViewModel screen = Screen(store);

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.True(screen.HasBlockingInputRoutes);
        Assert.False(screen.PrimaryActionIsEnabled, "con las rutas cruzadas el play queda inactivo.");
        Assert.False(screen.PrimaryActionCommand.CanExecute(null));

        // La leyenda nombra lo que está mal y dónde se corrige, en palabras del analista.
        string legend = screen.InputRoutesAlertText;

        Assert.Contains("cruzadas", legend, StringComparison.Ordinal);
        Assert.Contains("mismo archivo", legend, StringComparison.Ordinal);
        Assert.Contains("misma hoja", legend, StringComparison.Ordinal);
        Assert.Contains("Configuración → Insumos", legend, StringComparison.Ordinal);
        Assert.Equal(legend, screen.StartToolTip);

        // Sin datos del negocio: sólo rutas, hojas y columnas.
        Assert.DoesNotContain(Cedula, legend, StringComparison.Ordinal);
        Assert.DoesNotContain(Poliza, legend, StringComparison.Ordinal);
        Assert.DoesNotContain("JUBILADO", legend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_base_sheet_without_amounts_blocks_the_play_and_names_file_sheet_and_column()
    {
        BaseWithoutAmounts();
        Planilla();
        using ExecutionViewModel screen = Screen(Store());

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.True(screen.HasBlockingInputRoutes);
        Assert.False(screen.PrimaryActionIsEnabled, "sin importes en la BASE la Fase 2 no completaría ningún grupo.");
        Assert.False(screen.PrimaryActionCommand.CanExecute(null));

        string legend = screen.InputRoutesAlertText;

        Assert.Contains(BaseFileName, legend, StringComparison.Ordinal);
        Assert.Contains(SheetName, legend, StringComparison.Ordinal);
        Assert.Contains("CUOTA MENSUAL", legend, StringComparison.Ordinal);
        Assert.Contains("Configuración → Insumos", legend, StringComparison.Ordinal);
        Assert.Equal(legend, screen.StartToolTip);

        Assert.DoesNotContain(Cedula, legend, StringComparison.Ordinal);
        Assert.DoesNotContain(Poliza, legend, StringComparison.Ordinal);
        Assert.DoesNotContain("JUBILADO", legend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_correct_routes_the_play_is_enabled_and_there_is_no_legend()
    {
        BaseWithAmounts();
        Planilla();
        using ExecutionViewModel screen = Screen(Store());

        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasInputRoutesAlert);
        Assert.Equal(string.Empty, screen.InputRoutesAlertText);
        Assert.False(screen.HasBlockingInputRoutes);
        Assert.False(screen.HasLockedInput);
        Assert.False(screen.HasFilledPolicyCells);
        Assert.True(screen.PrimaryActionIsEnabled);
        Assert.True(screen.PrimaryActionCommand.CanExecute(null));
        Assert.Equal(ExecutionNotices.StartReady, screen.StartToolTip);
    }

    [Fact]
    public async Task A_locked_file_keeps_its_own_alert_and_does_not_show_the_route_legend()
    {
        BaseWithAmounts();
        Planilla();
        using ExecutionViewModel screen = Screen(Store());

        using (FileStream held = new(_planillaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await screen.RefreshStartChecksAsync();

            Assert.True(screen.HasLockedInput);
            Assert.False(screen.HasInputRoutesAlert, "el archivo abierto ya tiene su aviso: no se duplica.");
            Assert.Equal(string.Empty, screen.InputRoutesAlertText);
            Assert.False(screen.HasBlockingInputRoutes);
            Assert.False(screen.PrimaryActionIsEnabled);
            Assert.Equal(screen.LockedInputText, screen.StartToolTip);
        }

        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasLockedInput);
        Assert.False(screen.HasInputRoutesAlert);
        Assert.True(screen.PrimaryActionIsEnabled);
    }

    [Fact]
    public async Task An_unreadable_base_warns_but_does_not_block_the_play()
    {
        // La BASE es un archivo que no se puede leer: no se inventa un problema, pero la pantalla no calla.
        File.WriteAllBytes(_basePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
        Planilla();
        using ExecutionViewModel screen = Screen(Store());

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.False(screen.HasBlockingInputRoutes);
        Assert.Contains(BaseFileName, screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.Contains(SheetName, screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.Contains("CUOTA MENSUAL", screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.True(screen.PrimaryActionIsEnabled, "un archivo que no se deja leer no bloquea el play.");
        Assert.True(screen.PrimaryActionCommand.CanExecute(null));
    }

    [Fact]
    public async Task Fixing_the_configured_routes_clears_the_legend_and_enables_the_play_again()
    {
        BaseWithoutAmounts();
        Planilla();
        FakeRunConfigurationStore store = Store();
        using ExecutionViewModel screen = Screen(store);

        await screen.RefreshStartChecksAsync();
        Assert.False(screen.PrimaryActionIsEnabled);

        // El analista corrige la ruta en Configuración → Insumos y guarda: el chequeo se reevalúa solo.
        BaseWithAmounts();
        store[AppConfigurationKeys.ConsolidadoPath] = _basePath;
        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasInputRoutesAlert);
        Assert.Equal(string.Empty, screen.InputRoutesAlertText);
        Assert.False(screen.HasBlockingInputRoutes);
        Assert.True(screen.PrimaryActionIsEnabled);
        Assert.Equal(ExecutionNotices.StartReady, screen.StartToolTip);

        // Y si vuelve a cruzar las rutas, la leyenda y el bloqueo vuelven.
        store[AppConfigurationKeys.ConsolidadoPath] = _planillaPath;
        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.False(screen.PrimaryActionIsEnabled);
        Assert.Contains("cruzadas", screen.InputRoutesAlertText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Swapped_input_roles_block_the_play_and_the_legend_asks_to_swap_them_in_configuration()
    {
        // El caso real que T99 no cubría: archivos distintos con los papeles cambiados.
        InputWorkbooks.Planilla(_planillaPath, SheetName);
        InputWorkbooks.Base(_basePath, SheetName);
        using ExecutionViewModel screen = Screen(Store(basePath: _planillaPath, planillaPath: _basePath));

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.True(screen.HasBlockingInputRoutes);
        Assert.False(screen.PrimaryActionIsEnabled, "con los papeles invertidos el play queda inactivo.");
        Assert.False(screen.PrimaryActionCommand.CanExecute(null));

        string legend = screen.InputRoutesAlertText;

        Assert.Contains(
            "Has puesto la planilla como Consolidado 1 y el consolidado como Consolidado 2: intercámbialos.",
            legend,
            StringComparison.Ordinal);
        Assert.Contains("Configuración → Insumos", legend, StringComparison.Ordinal);
        Assert.Equal(legend, screen.StartToolTip);

        // Sin datos del negocio: sólo nombres de archivo, de hoja y de columna.
        Assert.DoesNotContain(Cedula, legend, StringComparison.Ordinal);
        Assert.DoesNotContain(Poliza, legend, StringComparison.Ordinal);
        Assert.DoesNotContain("JUBILADO", legend, StringComparison.Ordinal);
        Assert.DoesNotContain("48.699", legend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_base_sheet_in_the_planilla_slot_blocks_the_play_and_names_the_slot()
    {
        // El Excel anual en el Consolidado 2, con otra hoja: el cruce de S152 no aplica y el contenido sí.
        InputWorkbooks.Base(_basePath, SheetName, "OCTUBRE 2026");
        FakeRunConfigurationStore store = Store(basePath: _basePath, planillaPath: _basePath);
        store[AppConfigurationKeys.PlanillaSheet] = "OCTUBRE 2026";
        using ExecutionViewModel screen = Screen(store);

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.True(screen.HasBlockingInputRoutes);
        Assert.False(screen.PrimaryActionIsEnabled);

        string legend = screen.InputRoutesAlertText;

        Assert.Contains("Consolidado 2", legend, StringComparison.Ordinal);
        Assert.Contains("Excel anual con los importes", legend, StringComparison.Ordinal);
        Assert.Contains("Configuración → Insumos", legend, StringComparison.Ordinal);
        Assert.DoesNotContain("intercámbialos", legend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_planilla_sheet_in_the_base_slot_blocks_the_play_and_names_the_slot()
    {
        InputWorkbooks.Planilla(_planillaPath, SheetName, "OCTUBRE 2026");
        FakeRunConfigurationStore store = Store(basePath: _planillaPath, planillaPath: _planillaPath);
        store[AppConfigurationKeys.PlanillaSheet] = "OCTUBRE 2026";
        using ExecutionViewModel screen = Screen(store);

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.True(screen.HasBlockingInputRoutes);
        Assert.False(screen.PrimaryActionIsEnabled);

        string legend = screen.InputRoutesAlertText;

        Assert.Contains("Consolidado 1", legend, StringComparison.Ordinal);
        Assert.Contains("está la planilla que se rellena", legend, StringComparison.Ordinal);
        Assert.Contains("Configuración → Insumos", legend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unreadable_planilla_warns_that_it_could_not_be_checked_without_blocking_the_play()
    {
        // La BASE está bien y la PLANILLA es un archivo que no se puede leer: no se inventa que esté invertida.
        BaseWithAmounts();
        File.WriteAllBytes(_planillaPath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
        using ExecutionViewModel screen = Screen(Store());

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.False(screen.HasBlockingInputRoutes);
        Assert.Contains("No se pudo comprobar", screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.Contains(PlanillaFileName, screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.Contains("Configuración → Insumos", screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.True(screen.PrimaryActionIsEnabled, "una hoja que no se deja leer no bloquea el play.");
        Assert.True(screen.PrimaryActionCommand.CanExecute(null));
    }

    [Fact]
    public async Task Different_sheet_months_block_the_play_and_the_bold_legend_says_it_will_not_run()
    {
        // S156: la hoja del Consolidado 1 es de agosto y la del Consolidado 2 es de noviembre: no se ejecuta.
        InputWorkbooks.Base(_basePath, "AGOSTO");
        InputWorkbooks.Planilla(_planillaPath, "NOVIEMBRE 2026");
        FakeRunConfigurationStore store = Store();
        store[AppConfigurationKeys.ConsolidatedSheet] = "AGOSTO";
        store[AppConfigurationKeys.PlanillaSheet] = "NOVIEMBRE 2026";
        using ExecutionViewModel screen = Screen(store);

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.True(screen.HasBlockingInputRoutes);
        Assert.False(screen.PrimaryActionIsEnabled, "con meses distintos el play queda inactivo.");
        Assert.False(screen.PrimaryActionCommand.CanExecute(null));
        Assert.False(screen.StartCommand.CanExecute(null), "la acción de arrancar también queda bloqueada.");

        string legend = screen.InputRoutesAlertText;

        Assert.Contains("AGOSTO", legend, StringComparison.Ordinal);
        Assert.Contains("NOVIEMBRE 2026", legend, StringComparison.Ordinal);
        Assert.Contains("no se ejecutará", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("meses truncados", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("información inconsistente y falsa", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Revisa las hojas seleccionadas en los Excel de insumo", legend, StringComparison.Ordinal);
        Assert.Contains("Configuración", legend, StringComparison.Ordinal);
        Assert.Equal(legend, screen.StartToolTip);

        // La acción de arrancar tampoco ejecuta nada, aunque se invoque de frente.
        await screen.StartCommand.ExecuteAsync(null);

        Assert.False(screen.IsRunning);

        // Sin datos del negocio: sólo archivos, hojas y el motivo.
        Assert.DoesNotContain(Cedula, legend, StringComparison.Ordinal);
        Assert.DoesNotContain(Poliza, legend, StringComparison.Ordinal);
        Assert.DoesNotContain("JUBILADO", legend, StringComparison.Ordinal);

        // Sobre la vista renderizada: la consecuencia va en negrita y el resto en texto normal.
        StaTest.Run(() =>
        {
            ExecutionView view = new() { DataContext = screen };
            VisualTreeSearch.Realize(view);

            TextBlock block = Assert.IsType<TextBlock>(view.FindName("InputRoutesAlertText"));
            List<Run> runs = [.. block.Inlines.OfType<Run>()];
            string rendered = string.Concat(runs.Select(run => run.Text));
            string bold = string.Concat(runs.Where(run => run.FontWeight == FontWeights.Bold).Select(run => run.Text));
            string normal = string.Concat(runs.Where(run => run.FontWeight != FontWeights.Bold).Select(run => run.Text));

            Assert.Equal(legend, rendered);
            Assert.Contains("no se ejecutará", bold, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("información inconsistente y falsa", bold, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Configuración", normal, StringComparison.Ordinal);
            Assert.DoesNotContain("Configuración", bold, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task The_same_month_in_different_formats_does_not_block_the_play()
    {
        // S156: «noviembre» y «NOVIEMBRE 2026» son el mismo mes; con un solo año no hay año que contradecir.
        InputWorkbooks.Base(_basePath, "noviembre");
        InputWorkbooks.Planilla(_planillaPath, "NOVIEMBRE 2026");
        FakeRunConfigurationStore store = Store();
        store[AppConfigurationKeys.ConsolidatedSheet] = "noviembre";
        store[AppConfigurationKeys.PlanillaSheet] = "NOVIEMBRE 2026";
        using ExecutionViewModel screen = Screen(store);

        await screen.RefreshStartChecksAsync();

        Assert.False(screen.HasInputRoutesAlert);
        Assert.Equal(string.Empty, screen.InputRoutesAlertText);
        Assert.False(screen.HasBlockingInputRoutes);
        Assert.True(screen.PrimaryActionIsEnabled);
        Assert.True(screen.PrimaryActionCommand.CanExecute(null));
        Assert.True(screen.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_sheet_name_that_is_not_a_month_warns_without_blocking_the_play()
    {
        // S156: si el nombre de la hoja no dice el mes, no se puede comparar: se avisa sin bloquear.
        InputWorkbooks.Base(_basePath, "Hoja1");
        InputWorkbooks.Planilla(_planillaPath, "NOVIEMBRE 2026");
        FakeRunConfigurationStore store = Store();
        store[AppConfigurationKeys.ConsolidatedSheet] = "Hoja1";
        store[AppConfigurationKeys.PlanillaSheet] = "NOVIEMBRE 2026";
        using ExecutionViewModel screen = Screen(store);

        await screen.RefreshStartChecksAsync();

        Assert.True(screen.HasInputRoutesAlert);
        Assert.False(screen.HasBlockingInputRoutes);
        Assert.Contains("No se pudo comprobar", screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.Contains("Hoja1", screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.Contains("NOVIEMBRE 2026", screen.InputRoutesAlertText, StringComparison.Ordinal);
        Assert.True(screen.PrimaryActionIsEnabled, "un mes que no se puede comprobar no bloquea el play.");
        Assert.True(screen.StartCommand.CanExecute(null));
    }

    [Fact]
    public void The_route_legend_is_an_amber_bar_bound_to_the_check_state_in_the_execution_view()
    {
        string view = File.ReadAllText(Path.Combine(Root(), "src/Fonprebel/Presentation/Views/ExecutionView.xaml"));

        Assert.Contains("InputRoutesAlertBar", view, StringComparison.Ordinal);
        Assert.Contains("{Binding HasInputRoutesAlert", view, StringComparison.Ordinal);
        Assert.Contains("{Binding InputRoutesAlertLeadText", view, StringComparison.Ordinal);
        Assert.Contains("{Binding InputRoutesAlertBoldText", view, StringComparison.Ordinal);
        Assert.Contains("{Binding InputRoutesAlertTailText", view, StringComparison.Ordinal);
        Assert.Contains("FontWeight=\"Bold\"", view, StringComparison.Ordinal);
        Assert.Contains("#FFF3CD", view, StringComparison.Ordinal);
    }

    /// <summary>La pantalla con la sonda real del producto y la configuración de la prueba.</summary>
    private ExecutionViewModel Screen(FakeRunConfigurationStore store)
    {
        ExecutionViewModel screen = new(
            _gate,
            configurationStore: store,
            workbookReader: new OpenXmlWorkbookReader(),
            startReadinessProbe: new StartReadinessProbe(new OpenXmlWorkbookReader()));

        _gate.Report(true);

        return screen;
    }

    /// <summary>La configuración con las dos rutas y la misma hoja en los dos insumos.</summary>
    private FakeRunConfigurationStore Store(string? basePath = null, string? planillaPath = null)
    {
        FakeRunConfigurationStore store = new();
        store[AppConfigurationKeys.ConsolidadoPath] = basePath ?? _basePath;
        store[AppConfigurationKeys.PlanillaPath] = planillaPath ?? _planillaPath;
        store[AppConfigurationKeys.ConsolidatedSheet] = SheetName;
        store[AppConfigurationKeys.PlanillaSheet] = SheetName;

        return store;
    }

    /// <summary>La BASE con un importe numérico en CUOTA MENSUAL: la Fase 2 tiene con qué completar el grupo.</summary>
    private void BaseWithAmounts() => WorkbookFile.Create(
        _basePath,
        SheetPlan.With(
            SheetName,
            BaseRow(2, CellPlan.Number("H", "48699.2")),
            BaseRow(3, CellPlan.Number("H", "50000"))));

    /// <summary>
    /// La BASE tal como le llegó al analista con las rutas cruzadas: la columna CUOTA MENSUAL está vacía o trae
    /// texto, que no es un importe.
    /// </summary>
    private void BaseWithoutAmounts() => WorkbookFile.Create(
        _basePath,
        SheetPlan.With(
            SheetName,
            BaseRow(2, CellPlan.Text("H", string.Empty)),
            BaseRow(3, CellPlan.Text("H", "PENDIENTE"))));

    /// <summary>La PLANILLA que llega vacía en las dos columnas que el proceso llena.</summary>
    private void Planilla() => WorkbookFile.Create(
        _planillaPath,
        SheetPlan.With(
            SheetName,
            RowPlan.At(
                2,
                CellPlan.Text("B", Cedula),
                CellPlan.Text("C", "JUBILADO"),
                CellPlan.Text("G", Poliza),
                CellPlan.Text("H", string.Empty))));

    private static RowPlan BaseRow(uint row, CellPlan cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", Cedula),
        CellPlan.Text("C", "JUBILADO"),
        CellPlan.Text("G", Poliza),
        cuota);

    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }
}

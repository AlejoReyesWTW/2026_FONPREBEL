using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Excel;
using FonPrebel.Tests.Logging;
using Xunit;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;
using UiButton = Wpf.Ui.Controls.Button;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S134 (spec 0.47): terminada la corrida el play queda azul con «Nueva ejecución»; al pulsarlo se vuelve a
/// validar la PLANILLA —verde con «Iniciar proceso» si está limpia, inactivo con el aviso si trae valores— y
/// el estado azul sobrevive al reinicio de los anillos y al refresco de la pantalla.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionNewRunButtonTests
{
    private const string SheetName = "AGOSTO";
    private static readonly Color BlueSurface = Color.FromRgb(0x0F, 0x6C, 0xBD);
    private static readonly Color GreenSurface = Color.FromRgb(0x10, 0x7C, 0x10);

    [Fact]
    public async Task After_a_cancelled_run_the_play_is_blue_says_new_run_and_survives_a_refresh()
    {
        using NewRunFixture fixture = new(filledPlanilla: false);
        await fixture.CancelDuringReadingAsync();

        Assert.True(fixture.Screen.IsNewRunOffered);

        await fixture.Screen.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Screen.IsNewRunOffered);
        assertNewRunUi(fixture.Screen);
    }

    [Fact]
    public async Task Pressing_new_run_with_a_clean_planilla_turns_the_play_green_and_does_not_start_yet()
    {
        using NewRunFixture fixture = new(filledPlanilla: false);
        await fixture.CancelDuringReadingAsync();
        int readsAfterCancel = fixture.Reader.ReadCalls;

        await fixture.Screen.PrimaryActionCommand.ExecuteAsync(null);

        // S152: pulsar «Nueva ejecución» vuelve a pasar el chequeo previo —que lee la hoja de la BASE para ver si
        // trae importes en CUOTA MENSUAL— pero no inicia la corrida, que leería los dos libros.
        Assert.Equal(readsAfterCancel + 1, fixture.Reader.ReadCalls);
        Assert.False(fixture.Screen.IsNewRunOffered);
        Assert.True(fixture.Screen.CanStart);

        StaTest.Run(() =>
        {
            ExecutionView view = Realize(fixture.Screen);
            UiButton button = ButtonOf(view);

            Assert.Equal(ExecutionNotices.StartActionLegend, LegendOf(view).Text);
            Assert.Equal(GreenSurface, SurfaceColor(button));
            Assert.Equal(SymbolRegular.Play24, Assert.IsType<SymbolIcon>(button.Content).Symbol);
            Assert.True(button.IsEnabled);
            Assert.Equal(fixture.Screen.StartToolTip, fixture.Screen.PrimaryActionToolTip);
            Assert.DoesNotContain("Nueva ejecución", fixture.Screen.PrimaryActionToolTip, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Pressing_new_run_with_a_filled_planilla_leaves_the_play_inactive_with_its_message()
    {
        using NewRunFixture fixture = new(filledPlanilla: true);
        await fixture.CancelDuringReadingAsync();

        Assert.True(fixture.Screen.IsNewRunOffered);

        string before = File.ReadAllText(fixture.PlanillaPath);
        await fixture.Screen.PrimaryActionCommand.ExecuteAsync(null);

        Assert.False(fixture.Screen.IsNewRunOffered);
        Assert.True(fixture.Screen.HasFilledPolicyCells);
        Assert.Contains("CUOTA MENSUAL", fixture.Screen.FilledPolicyCellsText, StringComparison.Ordinal);
        Assert.Contains("Vacía", fixture.Screen.FilledPolicyCellsText, StringComparison.Ordinal);
        Assert.False(fixture.Screen.CanStart);
        Assert.Equal(fixture.Screen.FilledPolicyCellsText, fixture.Screen.PrimaryActionToolTip);
        Assert.Equal(before, File.ReadAllText(fixture.PlanillaPath));

        StaTest.Run(() =>
        {
            ExecutionView view = Realize(fixture.Screen);
            UiButton button = ButtonOf(view);

            Assert.NotEqual(BlueSurface, SurfaceColor(button));
            Assert.False(button.IsEnabled);
            Assert.NotEqual("Nueva ejecución", LegendOf(view).Text);
        });
    }

    [Fact]
    public async Task Starting_a_new_run_clears_the_blue_new_run_state()
    {
        using NewRunFixture fixture = new(filledPlanilla: false);
        await fixture.CancelDuringReadingAsync();

        Assert.True(fixture.Screen.IsNewRunOffered);

        fixture.Reader.WhileReading = null;
        await fixture.Screen.StartCommand.ExecuteAsync(null);

        Assert.False(fixture.Screen.IsNewRunOffered);

        StaTest.Run(() =>
        {
            ExecutionView view = Realize(fixture.Screen);
            UiButton button = ButtonOf(view);

            Assert.NotEqual("Nueva ejecución", LegendOf(view).Text);
            Assert.NotEqual(BlueSurface, SurfaceColor(button));
            Assert.Equal(SymbolRegular.Play24, Assert.IsType<SymbolIcon>(button.Content).Symbol);
        });
    }

    [Fact]
    public async Task After_the_report_the_play_is_blue_and_the_previous_batch_stays_intact()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // S145: un solo clic —el envío— y el informe se genera solo al terminar.
        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        // Los anillos se reiniciaron y el estado azul sobrevivió a ese reinicio y a un refresco.
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.True(fixture.Execution.IsNewRunOffered);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.IsNewRunOffered);
        assertNewRunUi(fixture.Execution);

        // El lote anterior sigue intacto en la base y su informe sigue escrito en la carpeta de ese lote (S143).
        string code = fixture.BatchCode;
        string reportPath = Path.Combine(
            fixture.BatchFolder,
            $"Informe de notificaciones {code}.xlsx");

        using FonPrebel.Infrastructure.Database.AppDbContext context = fixture.Context();

        Assert.Equal(
            FonPrebel.Domain.Enums.BatchStatus.COMPLETADO,
            context.Batches.Single(batch => batch.Code == code).Status);
        Assert.True(File.Exists(reportPath));
    }

    private static void assertNewRunUi(ExecutionViewModel screen)
    {
        StaTest.Run(() =>
        {
            ExecutionView view = Realize(screen);
            UiButton button = ButtonOf(view);
            TextBlock legend = LegendOf(view);

            Assert.Equal("Nueva ejecución", legend.Text);
            Assert.Equal("Nueva ejecución", AutomationProperties.GetName(button));
            Assert.Contains("Nueva ejecución", screen.PrimaryActionToolTip, StringComparison.Ordinal);
            Assert.True(button.IsEnabled);
            Assert.Equal(BlueSurface, SurfaceColor(button));
            Assert.Equal(SymbolRegular.Play24, Assert.IsType<SymbolIcon>(button.Content).Symbol);
        });
    }

    private static ExecutionView Realize(ExecutionViewModel screen)
    {
        ExecutionView view = new() { DataContext = screen };
        VisualTreeSearch.Realize(view);

        return view;
    }

    private static UiButton ButtonOf(ExecutionView view) =>
        Assert.IsType<UiButton>(view.FindName("StartButton"));

    private static TextBlock LegendOf(ExecutionView view) =>
        Assert.IsType<TextBlock>(view.FindName("PrimaryActionLegend"));

    private static Color SurfaceColor(UiButton button)
    {
        Border surface = Assert.IsType<Border>(button.Template.FindName("Surface", button));

        return Assert.IsType<SolidColorBrush>(surface.Background).Color;
    }

    private sealed class NewRunFixture : IDisposable
    {
        private readonly TempDirectory _folder = new();
        private bool _cancelled;

        internal NewRunFixture(bool filledPlanilla)
        {
            string basePath = Path.Combine(_folder.Path, "BASE ASEGURADOS 2026.xlsx");
            PlanillaPath = Path.Combine(_folder.Path, "PLANILLA DE COBROS 2026.xlsx");
            File.WriteAllBytes(basePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
            WritePlanilla(PlanillaPath, filledPlanilla);

            Store[AppConfigurationKeys.ConsolidadoPath] = basePath;
            Store[AppConfigurationKeys.PlanillaPath] = PlanillaPath;
            Store[AppConfigurationKeys.ConsolidatedSheet] = SheetName;
            Store[AppConfigurationKeys.PlanillaSheet] = SheetName;

            Screen = new ExecutionViewModel(
                Gate,
                configurationStore: Store,
                workbookReader: Reader,
                fillCalculator: Calculator,
                workbookWriter: Writer,
                confirmationDialog: Dialog,
                startReadinessProbe: new StartReadinessProbe(new OpenXmlWorkbookReader()));

            Gate.Report(true);
        }

        internal ConfigurationReadinessGate Gate { get; } = new();

        internal FakeRunConfigurationStore Store { get; } = new();

        internal FakeWorkbookReader Reader { get; } = new();

        internal FakeFillCalculator Calculator { get; } = new();

        internal FakeWorkbookWriter Writer { get; } = new();

        internal FakeConfirmationDialog Dialog { get; } = new();

        internal ExecutionViewModel Screen { get; }

        internal string PlanillaPath { get; }

        internal async Task CancelDuringReadingAsync()
        {
            Reader.WhileReading = () =>
            {
                if (_cancelled)
                {
                    return;
                }

                _cancelled = true;
                Screen.CancelCommand.Execute(null);
            };

            await Screen.StartCommand.ExecuteAsync(null);
        }

        public void Dispose()
        {
            Screen.Dispose();
            _folder.Dispose();
        }

        private static void WritePlanilla(string path, bool filled)
        {
            CellPlan cuota = filled
                ? CellPlan.Number("H", "48699.2")
                : CellPlan.Text("H", string.Empty);

            WorkbookFile.Create(
                path,
                SheetPlan.With(
                    SheetName,
                    RowPlan.At(
                        2,
                        CellPlan.Text("B", "10203040"),
                        CellPlan.Text("C", "ANA PEREZ"),
                        CellPlan.Text("G", "81000602371"),
                        cuota),
                    RowPlan.At(3, CellPlan.Text("G", "81000602372"), CellPlan.Text("H", string.Empty))));
        }
    }
}

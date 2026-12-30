using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Configuration;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S182 (T130): el cronómetro general de la corrida en la pantalla Ejecución corre mientras la corrida está en
/// curso, se congela al terminar y la vista lo muestra en formato hh:mm:ss. El reloj se inyecta para probarlo
/// sin depender del reloj real.
/// </summary>
public sealed class ExecutionRunClockTests
{
    [Fact]
    public async Task The_run_clock_counts_while_the_run_is_active_and_freezes_when_it_ends()
    {
        using RunFixture fixture = new();
        DateTime now = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        fixture.Execution.RunClock = () => now;
        fixture.Execution.RunClockInterval = TimeSpan.Zero;
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();

        int reads = 0;
        string? textWhileRunning = null;
        fixture.Reader.WhileReading = () =>
        {
            reads++;

            if (reads == 1)
            {
                now = now.AddSeconds(65);
                fixture.Execution.TickRunClock();
                textWhileRunning = fixture.Execution.RunElapsedText;
            }
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal("00:01:05", textWhileRunning);

        now = now.AddMinutes(10);
        fixture.Execution.TickRunClock();

        Assert.Equal("00:01:05", fixture.Execution.RunElapsedText);
    }

    [Fact]
    public async Task A_new_run_starts_the_clock_from_zero()
    {
        using RunFixture fixture = new();
        DateTime now = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        fixture.Execution.RunClock = () => now;
        fixture.Execution.RunClockInterval = TimeSpan.Zero;
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();

        int reads = 0;
        fixture.Reader.WhileReading = () =>
        {
            reads++;

            if (reads == 1)
            {
                now = now.AddSeconds(30);
                fixture.Execution.TickRunClock();
            }
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);
        Assert.Equal("00:00:30", fixture.Execution.RunElapsedText);

        fixture.Reader.WhileReading = () => { };
        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal("00:00:00", fixture.Execution.RunElapsedText);
    }

    [Fact]
    public void The_execution_view_shows_the_run_clock_bound_to_the_view_model()
    {
        ConfigurationReadinessGate gate = new();
        using ExecutionViewModel viewModel = new(gate);

        Assert.Equal("00:00:00", viewModel.RunElapsedText);

        StaTest.Run(() =>
        {
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            TextBlock timer = Assert.IsType<TextBlock>(view.FindName("RunElapsedText"));

            Assert.Equal(
                nameof(ExecutionViewModel.RunElapsedText),
                BindingOperations.GetBinding(timer, TextBlock.TextProperty)?.Path.Path);
            Assert.Equal("00:00:00", timer.Text);
            Assert.Contains(VisualTreeSearch.Find<TextBlock>(view), text => text.Text == "Tiempo de la corrida");
        });
    }

    private static PlanillaFillPlan PlanWithOneCuota() =>
        new([new PlanillaFillValue(3, "CUOTA MENSUAL", "10")], [], [], [], [], []);
}

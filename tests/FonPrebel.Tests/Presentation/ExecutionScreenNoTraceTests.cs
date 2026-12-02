using System.Windows.Controls;
using System.Windows.Data;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.29 regla 1 (spec 0.26): ninguna pantalla distinta de Logs muestra registros del proceso. La sección de
/// registros que estaba debajo de los anillos de avance en Ejecución se retira completa —no se mueve a otra
/// pantalla ni se reemplaza por otra caja— y en su lugar queda sólo lo que la pantalla necesita decir del
/// estado: el resultado de la corrida y el motivo de cada fase.
/// </summary>
/// <remarks>
/// El panel se busca por el árbol visual, no por el marcado: la vista puede reorganizarse sin que esto deje de
/// detectar una caja de registros en Ejecución.
/// </remarks>
public sealed class ExecutionScreenNoTraceTests
{
    /// <summary>
    /// El panel de registros ya no está: ni su nombre de antes ni ninguna otra caja de texto copiable en la
    /// pantalla. Lo que se leía ahí se lee en Logs (§2.29 regla 1).
    /// </summary>
    [Fact]
    public void The_execution_screen_no_longer_shows_a_records_panel()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Assert.Null(view.FindName("RunReportView"));
            Assert.Empty(VisualTreeSearch.Find<CopyableTextView>(view));
        });
    }

    /// <summary>
    /// Retirar los registros no deja la pantalla muda: el resultado de la corrida sigue enlazado en la tarjeta
    /// de las fases, porque es un aviso de estado y no una traza.
    /// </summary>
    [Fact]
    public void The_status_notice_of_the_run_stays_on_the_screen()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            string[] paths = [.. VisualTreeSearch
                .Find<TextBlock>(view)
                .Select(block => BindingOperations.GetBinding(block, TextBlock.TextProperty)?.Path.Path)
                .OfType<string>()];

            Assert.Contains(nameof(ExecutionViewModel.RunResultText), paths);
            Assert.Contains(nameof(ExecutionViewModel.PdfOutcomeText), paths);
        });
    }
}

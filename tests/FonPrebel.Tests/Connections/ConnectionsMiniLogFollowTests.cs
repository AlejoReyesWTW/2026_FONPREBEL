using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14 (spec 0.33, S70): el mini-log de cada tarjeta de Conexiones —Correo y Archivos— queda siempre
/// mostrando el último registro. Cada vez que se agrega o se reemplaza un registro, el desplazamiento baja
/// hasta el final y el último renglón se ve completo, sin cortarse abajo.
/// </summary>
public sealed class ConnectionsMiniLogFollowTests
{
    private const string FileServerKey = "file-server";
    private const string EmailKey = "email";

    /// <summary>Suficientes intentos para que el mini-log de 180 px tenga más renglones que los que caben.</summary>
    private const int Attempts = 40;

    [Fact]
    public async Task The_two_mini_logs_follow_the_newest_record_when_a_record_is_added()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor);

        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            await monitor.CheckNowAsync(FileServerKey);
            await monitor.CheckNowAsync(EmailKey);
        }

        StaTest.Run(() =>
        {
            ConnectionsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);
            Settle(view);

            List<CopyableTextView> logs = VisualTreeSearch.Find<CopyableTextView>(view).ToList();

            Assert.Equal(2, logs.Count);
            Assert.All(logs, miniLog => AssertAtTheEnd(miniLog, "al abrir la pantalla con registros"));

            // Un registro más en cada tarjeta: el texto crece y la vista baja sola hasta el nuevo último renglón.
            monitor.CheckNowAsync(FileServerKey).GetAwaiter().GetResult();
            monitor.CheckNowAsync(EmailKey).GetAwaiter().GetResult();

            Settle(view);

            Assert.All(logs, miniLog => AssertAtTheEnd(miniLog, "después de agregar un registro"));
        });
    }

    /// <summary>Deja correr el despachador para que se cumpla el desplazamiento pedido en segundo plano.</summary>
    private static void Settle(FrameworkElement view)
    {
        view.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
        view.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
    }

    private static void AssertAtTheEnd(CopyableTextView miniLog, string moment)
    {
        TextBox box = Assert.Single(VisualTreeSearch.Find<TextBox>(miniLog));
        ScrollViewer scroll = Assert.Single(VisualTreeSearch.Find<ScrollViewer>(box));

        string measured =
            $"{moment}: desplazamiento = {scroll.VerticalOffset:0.#} de {scroll.ScrollableHeight:0.#}, " +
            $"texto = {miniLog.Text.Length} caracteres.";

        Assert.True(scroll.ScrollableHeight > 0, $"El mini-log debe tener más renglones que los que caben. {measured}");

        Assert.True(
            Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight) <= 0.5,
            $"El mini-log debe quedar mostrando el último renglón. {measured}");

        Rect last = box.GetRectFromCharacterIndex(box.Text.Length - 1);

        Assert.True(
            last.Bottom <= box.ActualHeight + 0.5,
            $"El último renglón debe verse completo, sin cortarse abajo. {measured} " +
            $"El último renglón termina en {last.Bottom:0.#} de {box.ActualHeight:0.#} px.");
    }
}

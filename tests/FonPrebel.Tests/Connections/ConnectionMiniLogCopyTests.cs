using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// A62: el mini-log de Conexiones se podía ver pero no seleccionar. Cada tarjeta expone sus líneas unidas
/// en un solo texto y la vista las muestra en el control compartido que permite seleccionar y copiar.
/// </summary>
public sealed class ConnectionMiniLogCopyTests
{
    private const string FileServerKey = "file-server";
    private const string EmailKey = "email";

    [Fact]
    public async Task The_mini_log_text_is_the_lines_of_the_log_joined_together()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = CardOf(viewModel, FileServerKey);

        Assert.Equal(string.Empty, card.MiniLogText);

        await monitor.CheckNowAsync(FileServerKey);

        Assert.Equal(string.Join(Environment.NewLine, card.LogLines), card.MiniLogText);
        Assert.NotEmpty(card.MiniLogText);

        await monitor.CheckNowAsync(FileServerKey);

        Assert.Equal(2, card.LogLines.Count);
        Assert.Equal(string.Join(Environment.NewLine, card.LogLines), card.MiniLogText);
    }

    [Fact]
    public async Task The_mini_log_text_announces_itself_when_the_lines_change()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = CardOf(viewModel, FileServerKey);
        List<string> changed = new();

        card.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        await monitor.CheckNowAsync(FileServerKey);

        Assert.Contains(nameof(ConnectionTargetViewModel.MiniLogText), changed);

        changed.Clear();
        viewModel.ClearViewCommand.Execute(null);

        Assert.Contains(nameof(ConnectionTargetViewModel.MiniLogText), changed);
        Assert.Equal(string.Empty, card.MiniLogText);
    }

    /// <summary>El mensaje del estado vacío no se pierde: ahora lo muestra el propio control.</summary>
    [Fact]
    public void The_empty_mini_log_keeps_its_message()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor);

        Assert.All(viewModel.Targets, card => Assert.Equal("Sin intentos todavía.", card.EmptyLogText));
    }

    [Fact]
    public async Task The_connections_screen_shows_the_mini_log_in_the_shared_copyable_control()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor);

        await monitor.CheckNowAsync(FileServerKey);
        await monitor.CheckNowAsync(EmailKey);

        StaTest.Run(() =>
        {
            ConnectionsView view = new() { DataContext = viewModel };

            view.Measure(new Size(1180, 760));
            view.Arrange(new Rect(0, 0, 1180, 760));
            view.UpdateLayout();

            List<CopyableTextView> logs = FindVisualChildren<CopyableTextView>(view).ToList();

            Assert.Equal(2, logs.Count);
            Assert.Equal(
                viewModel.Targets.Select(card => card.MiniLogText),
                logs.Select(log => log.Text));
            Assert.All(logs, log => Assert.True(log.IsMonospaced));
        });
    }

    private static ConnectionTargetViewModel CardOf(ConnectionsViewModel viewModel, string key) =>
        Assert.Single(viewModel.Targets, card => card.TargetKey == key);

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}

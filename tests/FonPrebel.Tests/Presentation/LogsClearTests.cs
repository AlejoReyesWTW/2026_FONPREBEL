using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using Serilog;
using Serilog.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.29 (spec 0.29, reglas 4 y 5): cada bitácora tiene su propio botón de borrar, que vacía esa y sólo esa; el
/// vaciado pasa por el escritor de la aplicación —el mismo que tiene el archivo abierto— y lo borrado no vuelve al
/// cerrar y reabrir.
/// </summary>
/// <remarks>
/// Todo se afirma sobre los archivos reales en disco: se escribe con el logger de la aplicación y se lee con el
/// mismo lector de la pantalla. Nada se borra por fuera del escritor.
/// </remarks>
public sealed class LogsClearTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task Clearing_one_log_empties_only_that_file_and_the_content_stays_gone_after_a_new_load()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);

        LoggerConfiguration configuration = FonPrebelLogging.CreateConfiguration(paths, out ILogFileWriter writer);
        Logger logger = configuration.CreateLogger();

        try
        {
            logger.Information("ejecución del día");
            logger.Error("error del día");
            InconsistencyLog.Write(logger, "incongruencia del día");

            LogsViewModel viewModel = new(paths, writer);
            await RefreshAsync(viewModel);

            // La bitácora de ejecución recibe todo el recorrido: la información, el error y la incongruencia.
            Assert.Equal(3, viewModel.ExecutionLineCount);
            Assert.Equal(1, viewModel.ErrorLineCount);
            Assert.Equal(1, viewModel.InconsistencyLineCount);

            await viewModel.ClearExecutionCommand.ExecuteAsync(null);
            await WaitUntilIdleAsync(viewModel);

            // Sólo se vació la de ejecución: los otros dos archivos siguen con su línea.
            Assert.Empty(LogFileReader.ReadLastLines(paths.ExecutionLogPath(Today), 10));
            Assert.Single(LogFileReader.ReadLastLines(paths.ErrorLogPath(Today), 10));
            Assert.Single(LogFileReader.ReadLastLines(paths.InconsistencyLogPath(Today), 10));
            Assert.Equal(0, viewModel.ExecutionLineCount);
            Assert.Equal(1, viewModel.ErrorLineCount);
            Assert.Equal(1, viewModel.InconsistencyLineCount);

            // Lo borrado no vuelve: una lectura nueva, como la que hace la aplicación al abrirse, sigue vacía.
            LogsViewModel reopened = new(paths, writer);
            await RefreshAsync(reopened);

            Assert.Equal(0, reopened.ExecutionLineCount);
            Assert.Empty(LogFileReader.ReadLastLines(paths.ExecutionLogPath(Today), 10));

            // Y el escritor sigue siendo el dueño del archivo: lo que se escribe después no trae de vuelta lo
            // borrado, porque el archivo se volvió a abrir vacío.
            logger.Information("sólo lo nuevo");

            IReadOnlyList<string> afterClear = LogFileReader.ReadLastLines(paths.ExecutionLogPath(Today), 10);

            Assert.Single(afterClear);
            Assert.Contains("sólo lo nuevo", afterClear[0], StringComparison.Ordinal);
            Assert.DoesNotContain("ejecución del día", afterClear[0], StringComparison.Ordinal);
        }
        finally
        {
            logger.Dispose();
        }
    }

    [Fact]
    public async Task Each_panel_has_its_own_clear_button()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        FonPrebelLogging.CreateConfiguration(paths, out ILogFileWriter writer);

        // S167: el ViewModel se construye DENTRO del hilo de interfaz, como en la aplicación. La lectura que
        // arranca el constructor termina en ese mismo hilo —el contexto de sincronización es el del despachador—
        // y el aviso de estado de los comandos llega a los botones desde el hilo que es dueño de los controles.
        // Si el ViewModel se construyera en el hilo de la prueba, la lectura terminaría en un hilo de segundo
        // plano y el botón sería tocado desde otro hilo cuando la suite corre entera en paralelo.
        await StaTest.RunWithDispatcherAsync(() =>
        {
            LogsViewModel viewModel = new(paths, writer);

            LogsView view = new() { DataContext = viewModel };

            view.Measure(new Size(1180, 760));
            view.Arrange(new Rect(0, 0, 1180, 760));
            view.UpdateLayout();

            (string Name, string Command)[] expected =
            [
                ("ClearExecutionButton", nameof(LogsViewModel.ClearExecutionCommand)),
                ("ClearErrorButton", nameof(LogsViewModel.ClearErrorCommand)),
                ("ClearInconsistencyButton", nameof(LogsViewModel.ClearInconsistencyCommand)),
            ];

            foreach ((string name, string command) in expected)
            {
                Button button = Assert.IsType<Button>(view.FindName(name));

                Assert.Equal("Borrar", button.Content);
                Assert.Equal(
                    command,
                    BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path.Path);
            }

            return Task.CompletedTask;
        });
    }

    private static async Task RefreshAsync(LogsViewModel viewModel)
    {
        await WaitUntilIdleAsync(viewModel);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        await WaitUntilIdleAsync(viewModel);
    }

    private static async Task WaitUntilIdleAsync(LogsViewModel viewModel)
    {
        for (int attempt = 0; attempt < 500 && viewModel.RefreshCommand.IsRunning; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(viewModel.RefreshCommand.IsRunning, "La lectura de las bitácoras no terminó a tiempo.");
    }
}

using System.IO;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// A105: la tarjeta «Avance por fase» se retiró de Ejecución. Repetía el porcentaje del anillo, el detalle de
/// cada paso y los logs, y encima contaba grupos donde el anillo cuenta subprocesos, así que la misma fase se
/// leía 94 % y 100 % a la vez. La prueba lee la vista como texto, sin hilo de interfaz, para que la tarjeta no
/// vuelva por copiar y pegar y para que el control que la dibujaba no quede huérfano en el proyecto.
/// </summary>
public sealed class ExecutionViewPhaseProgressCardTests
{
    private const string ViewPath = "src/Fonprebel/Presentation/Views/ExecutionView.xaml";
    private const string RemovedListPath = "src/Fonprebel/Presentation/Views/Shared/PhaseProgressList.xaml";
    private const string RemovedCodeBehindPath = "src/Fonprebel/Presentation/Views/Shared/PhaseProgressList.xaml.cs";

    [Fact]
    public void The_execution_view_no_longer_shows_the_phase_progress_card()
    {
        Assert.DoesNotContain("Avance por fase", ReadView(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_execution_view_no_longer_references_the_removed_list()
    {
        Assert.DoesNotContain("PhaseProgressList", ReadView(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_removed_list_and_its_code_behind_are_not_in_the_project()
    {
        Assert.False(
            File.Exists(Path.Combine(Root(), RemovedListPath)),
            "la vista de la lista de fases sigue en el proyecto.");
        Assert.False(
            File.Exists(Path.Combine(Root(), RemovedCodeBehindPath)),
            "el código de la lista de fases sigue en el proyecto.");
    }

    [Fact]
    public void The_view_keeps_the_ring_and_the_general_bar()
    {
        string view = ReadView();

        Assert.Contains("<shared:PhaseStepIndicator", view, StringComparison.Ordinal);
        Assert.Contains("Progreso general", view, StringComparison.Ordinal);
        Assert.Contains("RunProgress.Percent", view, StringComparison.Ordinal);
    }

    private static string ReadView() => File.ReadAllText(Path.Combine(Root(), ViewPath));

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

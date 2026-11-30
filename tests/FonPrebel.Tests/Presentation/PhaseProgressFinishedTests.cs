using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A81: la fase terminada avisa una sola vez y una corrida nueva arranca sin fases terminadas. Estas dos
/// comprobaciones vivían en la prueba de los textos de la ruleta; la ruleta se retiró (A93) y el avance de la
/// fase sigue teniendo que comportarse así.
/// </summary>
public sealed class PhaseProgressFinishedTests
{
    [Fact]
    public void Marking_a_phase_finished_announces_it_once_and_only_once()
    {
        PhaseProgress progress = new(2);
        List<string> announced = [];
        progress.PropertyChanged += (_, args) => announced.Add(args.PropertyName ?? string.Empty);

        progress.MarkFinished();
        progress.MarkFinished();

        Assert.True(progress.IsFinished);
        Assert.Single(announced, name => name == nameof(PhaseProgress.IsFinished));
    }

    [Fact]
    public void The_run_progress_answers_whether_a_phase_finished_and_a_new_run_starts_clean()
    {
        RunProgress run = new();

        Assert.False(run.For(1).IsFinished);

        run.For(1).MarkFinished();

        Assert.True(run.For(1).IsFinished);
        Assert.False(run.For(2).IsFinished);

        // Una corrida nueva reemplaza el avance, que es lo que hace la pantalla al volver a iniciar.
        Assert.False(new RunProgress().For(1).IsFinished);
    }
}

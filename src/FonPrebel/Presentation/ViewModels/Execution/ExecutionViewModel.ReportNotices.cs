namespace FonPrebel.Presentation.ViewModels;

/// <summary>S182: avisos del informe de la Fase 5 que dependen del estado del lote y del play.</summary>
public sealed partial class ExecutionViewModel
{
    private void ShowReportOutcome(string outcome)
    {
        ReportOutcomeText = outcome;
        HasReportOutcome = outcome.Length > 0;
    }

    /// <summary>El play y el aviso de PLANILLA dependen del estado del lote y del informe.</summary>
    private void NotifyReportStateChanged()
    {
        OnPropertyChanged(nameof(HasAdvancedBatch));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        StartCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        NotifyPrimaryActionChanged();
    }
}

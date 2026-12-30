namespace FonPrebel.Presentation.ViewModels.History;

/// <summary>S182 (T130): la duración visible de la última ejecución del lote.</summary>
public sealed partial class HistoryBatchRow
{
    private string _durationText = "—";

    /// <summary>Lo que tardó el lote como hh:mm:ss, o «—» cuando no hay un fin guardado.</summary>
    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }
}

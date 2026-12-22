using System.Collections.ObjectModel;
using FonPrebel.Application.Interfaces;
using Serilog;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Hojas de cada libro y su desplegable (§2.9.1 y Anexo H.3): la lista se recarga sola cuando la ruta de un
/// insumo queda válida, la hoja guardada se restaura si sigue existiendo y la pantalla pide elegir la hoja a
/// procesar. Se separa del resto de la sección para que ningún archivo pase el límite de 400 líneas (S2).
/// </summary>
public sealed partial class FillSettingsViewModel
{
    private async Task ReloadConsolidatedSheetsAsync()
    {
        if (!ConsolidadoFile.IsValid)
        {
            ClearConsolidatedSheets();
            return;
        }

        string path = ConsolidadoFile.Value;

        await RunAsync(async () =>
        {
            IReadOnlyList<string> sheets = await Task.Run(() => _reader.ListSheets(path)).ConfigureAwait(true);

            Fill(ConsolidatedSheets, sheets);
            OnPropertyChanged(nameof(CanPickConsolidatedSheet));

            await RestoreStoredSheetAsync(
                AppConfigurationKeys.ConsolidatedSheet,
                ConsolidatedSheets,
                value => ConsolidatedSheet = value).ConfigureAwait(true);

            UpdateSheetPrompt();
            ConsolidatedSheetsText = sheets.Count switch
            {
                0 => "El archivo de la BASE no tiene hojas visibles.",
                1 => "El archivo de la BASE tiene 1 hoja.",
                _ => $"El archivo de la BASE tiene {sheets.Count} hojas.",
            };

            Log.Information("Ensayos: hojas leídas de la BASE ({Cantidad})", sheets.Count);

            return true;
        }).ConfigureAwait(true);
    }

    private async Task ReloadPlanillaSheetsAsync()
    {
        if (!PlanillaFile.IsValid)
        {
            ClearPlanillaSheets();
            return;
        }

        string path = PlanillaFile.Value;

        await RunAsync(async () =>
        {
            IReadOnlyList<string> sheets = await Task.Run(() => _reader.ListSheets(path)).ConfigureAwait(true);

            Fill(PlanillaSheets, sheets);
            OnPropertyChanged(nameof(CanPickPlanillaSheet));

            await RestoreStoredSheetAsync(
                AppConfigurationKeys.PlanillaSheet,
                PlanillaSheets,
                value => PlanillaSheet = value).ConfigureAwait(true);

            UpdateSheetPrompt();
            PlanillaSheetsText = sheets.Count switch
            {
                0 => "El archivo de la PLANILLA no tiene hojas visibles.",
                1 => "El archivo de la PLANILLA tiene 1 hoja.",
                _ => $"El archivo de la PLANILLA tiene {sheets.Count} hojas.",
            };

            Log.Information("Ensayos: hojas leídas de la PLANILLA ({Cantidad})", sheets.Count);

            return true;
        }).ConfigureAwait(true);
    }

    private void ClearConsolidatedSheets()
    {
        ConsolidatedSheets.Clear();
        OnPropertyChanged(nameof(CanPickConsolidatedSheet));
        ConsolidatedSheet = string.Empty;
        ConsolidatedSheetsText = string.Empty;
        UpdateSheetPrompt();
    }

    private void ClearPlanillaSheets()
    {
        PlanillaSheets.Clear();
        OnPropertyChanged(nameof(CanPickPlanillaSheet));
        PlanillaSheet = string.Empty;
        PlanillaSheetsText = string.Empty;
        UpdateSheetPrompt();
    }

    private async Task RestoreStoredSheetAsync(
        string key,
        ObservableCollection<string> available,
        Action<string> assign)
    {
        ConfigurationReadResult<string> stored = await _store.ReadTextAsync(key).ConfigureAwait(true);

        if (stored.Succeeded && available.Contains(stored.Value ?? string.Empty))
        {
            assign(stored.Value ?? string.Empty);
        }

        // La hoja recién restaurada es la guardada: sirve de línea base para saber si el analista la cambia.
        RememberStoredSheets();
    }

    private async Task<ConfigurationWriteResult> PersistSheetsAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationWriteResult result = await _store
            .WriteTextAsync(AppConfigurationKeys.ConsolidatedSheet, ConsolidatedSheet, cancellationToken)
            .ConfigureAwait(true);

        if (!result.Succeeded)
        {
            return result;
        }

        return await _store
            .WriteTextAsync(AppConfigurationKeys.PlanillaSheet, PlanillaSheet, cancellationToken)
            .ConfigureAwait(true);
    }

    private static void Fill(ObservableCollection<string> target, IReadOnlyList<string> values)
    {
        target.Clear();

        foreach (string value in values)
        {
            target.Add(value);
        }
    }

    private string _storedConsolidatedSheet = string.Empty;
    private string _storedPlanillaSheet = string.Empty;

    /// <summary>
    /// A101: la tarjeta de lectura pide las dos rutas <em>y</em> las dos hojas, así que está completa cuando las
    /// rutas quedaron escritas y comprobadas y las dos hojas están elegidas. Sólo con las rutas todavía no lo
    /// está: la tarjeta sigue pidiendo algo.
    /// </summary>
    public override bool IsComplete =>
        base.IsComplete && !string.IsNullOrEmpty(ConsolidatedSheet) && !string.IsNullOrEmpty(PlanillaSheet);

    /// <summary>
    /// §2.9.2 r10 y §2.9.1: la hoja elegida es parte de la configuración, así que cambiarla cuenta como
    /// un cambio y habilita Guardar aunque la ruta no se haya tocado.
    /// </summary>
    public bool HasSelectionChanges =>
        !string.Equals(ConsolidatedSheet ?? string.Empty, _storedConsolidatedSheet, StringComparison.Ordinal) ||
        !string.Equals(PlanillaSheet ?? string.Empty, _storedPlanillaSheet, StringComparison.Ordinal);

    /// <inheritdoc />
    public override void AcceptStoredValues()
    {
        // Sin esta llamada los dos campos de ruta nunca aceptan su valor guardado y la pantalla queda
        // como si siempre hubiera cambios.
        base.AcceptStoredValues();
        RememberStoredSheets();
    }

    /// <summary>Fija las hojas guardadas como línea base, para que lo ya guardado no cuente como cambio.</summary>
    private void RememberStoredSheets()
    {
        _storedConsolidatedSheet = ConsolidatedSheet ?? string.Empty;
        _storedPlanillaSheet = PlanillaSheet ?? string.Empty;
        OnPropertyChanged(nameof(HasSelectionChanges));
    }

    // A53 (S47): el desplegable entrega nulo cuando no hay nada seleccionado; la hoja no se lee con
    // .Length sino como texto que puede faltar.
    partial void OnConsolidatedSheetChanged(string? value)
    {
        UpdateSheetPrompt();
        OnPropertyChanged(nameof(HasSelectionChanges));
        OnPropertyChanged(nameof(IsComplete));
        ScheduleContentCheck();
    }

    partial void OnPlanillaSheetChanged(string? value)
    {
        UpdateSheetPrompt();
        OnPropertyChanged(nameof(HasSelectionChanges));
        OnPropertyChanged(nameof(IsComplete));
        ScheduleContentCheck();
    }

    private void UpdateSheetPrompt()
    {
        SheetPromptMessage = (CanPickConsolidatedSheet, string.IsNullOrEmpty(ConsolidatedSheet), CanPickPlanillaSheet, string.IsNullOrEmpty(PlanillaSheet)) switch
        {
            (true, true, _, _) => "Selecciona la hoja de la BASE que quieres procesar.",
            (_, _, true, true) => "Selecciona la hoja de la PLANILLA que quieres llenar.",
            _ => string.Empty,
        };

        HasSheetPrompt = SheetPromptMessage.Length > 0;
    }
}

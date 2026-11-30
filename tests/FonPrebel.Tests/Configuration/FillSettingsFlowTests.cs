using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Config;
using Xunit;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// Tarjeta «Lectura de la BASE y completado de la PLANILLA DE COBROS» (§2.9.1, versión 0.16): la ruta de cada
/// libro se comprueba sola, la hoja no se puede elegir hasta que esa ruta quedó válida, se pide la hoja a
/// procesar y lo elegido se guarda con el botón Guardar de la pantalla (S50).
/// </summary>
/// <remarks>
/// S50 (A58): la tarjeta ya no revisa ni escribe el libro. El proceso corre desde Ejecución (S51), así que
/// acá no hay informe, confirmación ni escritura que probar.
/// </remarks>
public sealed class FillSettingsFlowTests : IDisposable
{
    private readonly ConfigurationTestContext _context = new();
    private readonly FakeWorkbookReader _reader = new();
    private readonly List<string> _temporaryFiles = [];

    public void Dispose()
    {
        foreach (string path in _temporaryFiles)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        _context.Dispose();
    }

    [Fact]
    public void The_section_starts_with_two_path_fields_and_both_sheet_selectors_disabled()
    {
        FillSettingsViewModel section = CreateSection();

        Assert.Equal(2, section.Fields.Count);
        Assert.Equal("Ruta de la BASE", section.ConsolidadoFile.Label);
        Assert.Equal("Ruta de la PLANILLA", section.PlanillaFile.Label);
        Assert.False(section.CanPickConsolidatedSheet);
        Assert.False(section.CanPickPlanillaSheet);
        Assert.False(section.HasSheetPrompt);
    }

    /// <summary>
    /// S33 (A40): cada campo pide la ruta completa y aclara que el nombre del archivo va con su extensión.
    /// </summary>
    [Fact]
    public void Both_path_hints_ask_for_the_full_path_with_the_file_name_and_its_extension()
    {
        FillSettingsViewModel section = CreateSection();

        Assert.Contains("ruta completa", section.ConsolidadoFile.Hint, StringComparison.Ordinal);
        Assert.Contains("nombre", section.ConsolidadoFile.Hint, StringComparison.Ordinal);
        Assert.Contains(".xlsx", section.ConsolidadoFile.Hint, StringComparison.Ordinal);

        Assert.Contains("ruta completa", section.PlanillaFile.Hint, StringComparison.Ordinal);
        Assert.Contains("nombre", section.PlanillaFile.Hint, StringComparison.Ordinal);
        Assert.Contains(".xlsx", section.PlanillaFile.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_path_that_does_not_exist_keeps_the_selector_disabled_and_never_lists_sheets()
    {
        FillSettingsViewModel section = CreateSection();
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");

        section.ConsolidadoFile.Value = missing;
        await section.ConsolidadoFile.PendingValidation;
        await section.PendingSheetReload;

        Assert.False(section.ConsolidadoFile.IsValid);
        Assert.False(section.CanPickConsolidatedSheet);
        Assert.Empty(section.ConsolidatedSheets);
        Assert.Empty(_reader.ListedPaths);
    }

    [Fact]
    public async Task A_valid_path_lists_its_sheets_enables_the_selector_and_asks_for_the_sheet()
    {
        _reader.WithSheets("AGOSTO", "JULIO");
        FillSettingsViewModel section = CreateSection();

        section.ConsolidadoFile.Value = ExistingFile();
        await section.ConsolidadoFile.PendingValidation;
        await section.PendingSheetReload;

        Assert.True(section.ConsolidadoFile.IsValid);
        Assert.True(section.CanPickConsolidatedSheet);
        Assert.Equal(2, section.ConsolidatedSheets.Count);
        Assert.True(section.HasSheetPrompt);
        Assert.Contains("Selecciona la hoja de la BASE", section.SheetPromptMessage);
    }

    [Fact]
    public async Task Choosing_the_sheet_removes_the_request_for_that_book()
    {
        _reader.WithSheets("AGOSTO", "JULIO");
        FillSettingsViewModel section = CreateSection();

        section.ConsolidadoFile.Value = ExistingFile();
        await section.ConsolidadoFile.PendingValidation;
        await section.PendingSheetReload;
        Assert.True(section.HasSheetPrompt);

        section.ConsolidatedSheet = "AGOSTO";

        Assert.False(section.HasSheetPrompt);
        Assert.Empty(section.SheetPromptMessage);
    }

    /// <summary>
    /// A53/S47: el desplegable deja la hoja en nulo cuando no hay nada elegido. La pantalla trata la hoja
    /// como texto que puede faltar y nunca deja caer una excepción por un valor nulo.
    /// </summary>
    [Fact]
    public async Task A_sheet_that_came_back_empty_is_treated_as_missing_text()
    {
        _reader.WithSheets("AGOSTO");
        FillSettingsViewModel section = CreateSection();

        section.ConsolidadoFile.Value = ExistingFile();
        await section.ConsolidadoFile.PendingValidation;
        await section.PendingSheetReload;

        // Es lo que escribe el desplegable cuando no hay nada seleccionado.
        section.ConsolidatedSheet = null!;
        section.PlanillaSheet = null!;

        Assert.True(string.IsNullOrEmpty(section.ConsolidatedSheet));
        Assert.True(string.IsNullOrEmpty(section.PlanillaSheet));
        Assert.True(section.HasSheetPrompt);
    }

    /// <summary>
    /// S50 (A58): la tarjeta sólo configura. Las dos rutas y las dos hojas elegidas se guardan con Guardar, y
    /// la hoja elegida cuenta como cambio hasta que se guarda.
    /// </summary>
    [Fact]
    public async Task Saving_the_section_keeps_the_two_paths_and_the_chosen_sheets()
    {
        _reader.WithSheets("AGOSTO");
        FillSettingsViewModel section = await SelectBothSheetsAsync();

        Assert.True(section.HasSelectionChanges);

        ConfigurationWriteResult saved = await section.SaveAsync();

        Assert.True(saved.Succeeded);
        Assert.Equal(section.ConsolidadoFile.Value, (await _context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ConsolidadoPath)).Value);
        Assert.Equal(section.PlanillaFile.Value, (await _context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.PlanillaPath)).Value);
        Assert.Equal("AGOSTO", (await _context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ConsolidatedSheet)).Value);
        Assert.Equal("AGOSTO", (await _context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.PlanillaSheet)).Value);

        section.AcceptStoredValues();

        Assert.False(section.HasSelectionChanges);
    }

    private FillSettingsViewModel CreateSection() =>
        new(_context.ConfigurationStore, _reader, TimeSpan.Zero);

    private async Task<FillSettingsViewModel> SelectBothSheetsAsync()
    {
        FillSettingsViewModel section = CreateSection();

        section.ConsolidadoFile.Value = ExistingFile();
        await section.ConsolidadoFile.PendingValidation;
        await section.PendingSheetReload;

        section.PlanillaFile.Value = ExistingFile();
        await section.PlanillaFile.PendingValidation;
        await section.PendingSheetReload;

        section.ConsolidatedSheet = "AGOSTO";
        section.PlanillaSheet = "AGOSTO";

        return section;
    }

    private string ExistingFile()
    {
        string path = Path.GetTempFileName();
        _temporaryFiles.Add(path);

        return path;
    }

    private sealed class FakeWorkbookReader : IWorkbookReader
    {
        private readonly List<string> _sheets = [];

        public List<string> ListedPaths { get; } = [];

        public FakeWorkbookReader WithSheets(params string[] sheets)
        {
            _sheets.Clear();
            _sheets.AddRange(sheets);
            return this;
        }

        public IReadOnlyList<string> ListSheets(string path)
        {
            ListedPaths.Add(path);
            return _sheets;
        }

        public WorkbookSheet ReadSheet(string path, string sheetName) =>
            new(sheetName, Array.Empty<string>(), Array.Empty<WorkbookRow>());
    }
}

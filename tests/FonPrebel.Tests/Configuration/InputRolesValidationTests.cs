using System.IO;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S154: la tarjeta «Lectura de la BASE y completado de la PLANILLA DE COBROS» comprueba por el CONTENIDO de las
/// hojas qué archivo es cuál, no sólo que la ruta exista. Con la planilla puesta como Consolidado 1 y el Excel
/// anual como Consolidado 2, el campo lo dice con el texto de intercambio y el guardado se rechaza; con los
/// papeles correctos no hay aviso.
/// </summary>
/// <remarks>
/// Todo pasa por libros reales en una carpeta temporal, la pantalla de Configuración y su base temporal: la
/// prueba mira lo que la pantalla expone —el mensaje del campo, su validez, el guardado y el gate—.
/// </remarks>
public sealed class InputRolesValidationTests : IDisposable
{
    private const string Sheet = "NOVIEMBRE 2026";
    private const string OtherSheet = "OCTUBRE 2026";
    private const string SwapMessage =
        "Has puesto la planilla como Consolidado 1 y el consolidado como Consolidado 2: intercámbialos.";

    private readonly TempDirectory _folder = new();
    private readonly string _basePath;
    private readonly string _planillaPath;

    public InputRolesValidationTests()
    {
        _basePath = Path.Combine(_folder.Path, "BASE ASEGURADOS 2026.xlsx");
        _planillaPath = Path.Combine(_folder.Path, "PLANILLA DE COBROS 2026.xlsx");
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Swapped_inputs_show_the_swap_message_in_the_field_and_the_save_is_refused()
    {
        // El caso del analista: la planilla puesta como Consolidado 1 y el Excel anual como Consolidado 2.
        InputWorkbooks.Base(_basePath, Sheet);
        InputWorkbooks.Planilla(_planillaPath, Sheet);

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _planillaPath, planilla: _basePath, consolidadoSheet: Sheet, planillaSheet: Sheet);

        Assert.False(fill.ConsolidadoFile.IsValid, "el Consolidado 1 tiene la planilla, no el Excel anual.");
        Assert.True(fill.ConsolidadoFile.IsBlocking);
        Assert.True(fill.ConsolidadoFile.ShowsError);
        Assert.Contains(SwapMessage, fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);

        Assert.False(fill.PlanillaFile.IsValid, "el Consolidado 2 tiene el Excel anual, no la planilla.");
        Assert.True(fill.PlanillaFile.IsBlocking);
        Assert.Contains(SwapMessage, fill.PlanillaFile.ShownMessage, StringComparison.Ordinal);

        int writes = context.WriteCount;
        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved, "con los papeles invertidos no se guarda nada.");
        Assert.Equal(writes, context.WriteCount);
        Assert.Contains(SwapMessage, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.False(context.Gate.IsConfigurationComplete);

        // Sin datos del negocio: sólo nombres de archivo, de hoja y de columna.
        Assert.DoesNotContain(InputWorkbooks.Cedula, fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(InputWorkbooks.Poliza, fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(InputWorkbooks.Cuota, fill.PlanillaFile.ShownMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Correct_inputs_leave_both_fields_valid_without_any_warning()
    {
        InputWorkbooks.Base(_basePath, Sheet);
        InputWorkbooks.Planilla(_planillaPath, Sheet);

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _planillaPath, consolidadoSheet: Sheet, planillaSheet: Sheet);

        Assert.True(fill.ConsolidadoFile.IsValid);
        Assert.True(fill.PlanillaFile.IsValid);
        Assert.False(fill.ConsolidadoFile.IsBlocking);
        Assert.False(fill.ConsolidadoFile.ShowsError);
        Assert.False(fill.PlanillaFile.ShowsError);
        Assert.DoesNotContain("intercámbialos", fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("intercámbialos", fill.PlanillaFile.ShownMessage, StringComparison.Ordinal);

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved, "con los papeles correctos la configuración se guarda.");
        Assert.True(context.Gate.IsConfigurationComplete);
    }

    [Fact]
    public async Task The_annual_book_in_the_planilla_slot_is_reported_in_that_field_only()
    {
        // El mismo archivo de la BASE en los dos campos, con hojas distintas: el cruce de S152 no aplica, pero
        // el Consolidado 2 sigue teniendo el Excel anual con los importes.
        InputWorkbooks.Base(_basePath, Sheet, OtherSheet);

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _basePath, consolidadoSheet: Sheet, planillaSheet: OtherSheet);

        Assert.True(fill.ConsolidadoFile.IsValid, "el Consolidado 1 sí es el Excel anual con los importes.");
        Assert.False(fill.PlanillaFile.IsValid);
        Assert.True(fill.PlanillaFile.IsBlocking);
        Assert.Contains("Excel anual con los importes", fill.PlanillaFile.ShownMessage, StringComparison.Ordinal);
        Assert.Contains("Consolidado 2", fill.PlanillaFile.ShownMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("intercámbialos", fill.PlanillaFile.ShownMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_planilla_in_the_base_slot_is_reported_in_that_field_only()
    {
        InputWorkbooks.Planilla(_planillaPath, Sheet);

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _planillaPath, planilla: _planillaPath, consolidadoSheet: Sheet, planillaSheet: Sheet);

        Assert.False(fill.ConsolidadoFile.IsValid);
        Assert.True(fill.ConsolidadoFile.IsBlocking);
        Assert.Contains("es la planilla que se rellena", fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);
        Assert.Contains("Consolidado 1", fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_base_sheet_without_amounts_is_reported_in_the_base_field()
    {
        InputWorkbooks.BaseWithoutAmounts(_basePath, Sheet);
        InputWorkbooks.Planilla(_planillaPath, Sheet);

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _planillaPath, consolidadoSheet: Sheet, planillaSheet: Sheet);

        Assert.False(fill.ConsolidadoFile.IsValid);
        Assert.True(fill.ConsolidadoFile.IsBlocking);
        Assert.Contains("CUOTA MENSUAL", fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);
        Assert.True(fill.PlanillaFile.IsValid, "la planilla está bien puesta.");
    }

    [Fact]
    public async Task An_unreadable_book_is_not_blocked_but_the_card_says_it_could_not_be_checked()
    {
        // La BASE es un archivo que no se puede leer: no se inventa que esté mal puesta, pero la tarjeta no calla.
        File.WriteAllBytes(_basePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
        InputWorkbooks.Planilla(_planillaPath, Sheet);

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _planillaPath, consolidadoSheet: Sheet, planillaSheet: Sheet);
        await fill.PendingContentCheck;

        Assert.True(fill.ConsolidadoFile.IsValid, "un libro que no se deja leer no bloquea el campo.");
        Assert.False(fill.ConsolidadoFile.IsBlocking);
        Assert.False(fill.PlanillaFile.IsBlocking);
        Assert.Contains("No se pudo comprobar", fill.ContentCheckMessage, StringComparison.Ordinal);
        Assert.Contains(Sheet, fill.ContentCheckMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("intercámbialos", fill.ConsolidadoFile.ShownMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Different_sheet_months_mark_both_fields_and_refuse_the_save()
    {
        // S156: la BASE es de agosto y la PLANILLA de noviembre; con meses distintos no se ejecuta.
        InputWorkbooks.Base(_basePath, "AGOSTO");
        InputWorkbooks.Planilla(_planillaPath, "NOVIEMBRE 2026");

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _planillaPath, consolidadoSheet: "AGOSTO", planillaSheet: "NOVIEMBRE 2026");
        await fill.PendingContentCheck;

        Assert.False(fill.ConsolidadoFile.IsValid, "con meses distintos el campo del Consolidado 1 queda inválido.");
        Assert.False(fill.PlanillaFile.IsValid, "con meses distintos el campo del Consolidado 2 queda inválido.");
        Assert.True(fill.ConsolidadoFile.IsBlocking);
        Assert.True(fill.PlanillaFile.IsBlocking);

        string message = fill.ConsolidadoFile.ShownMessage;

        Assert.Contains("AGOSTO", message, StringComparison.Ordinal);
        Assert.Contains("NOVIEMBRE 2026", message, StringComparison.Ordinal);
        Assert.Contains("no se ejecutará", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("meses truncados", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("información inconsistente y falsa", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Revisa las hojas seleccionadas en los Excel de insumo", message, StringComparison.Ordinal);
        Assert.Contains(message, fill.PlanillaFile.ShownMessage, StringComparison.Ordinal);

        int writes = context.WriteCount;
        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved, "con meses distintos no se guarda nada.");
        Assert.Equal(writes, context.WriteCount);
        Assert.False(context.Gate.IsConfigurationComplete);
    }

    [Fact]
    public async Task The_same_month_in_different_formats_is_valid_and_saves()
    {
        // S156: «noviembre» y «NOVIEMBRE 2026» son el mismo mes.
        InputWorkbooks.Base(_basePath, "noviembre");
        InputWorkbooks.Planilla(_planillaPath, "NOVIEMBRE 2026");

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _planillaPath, consolidadoSheet: "noviembre", planillaSheet: "NOVIEMBRE 2026");
        await fill.PendingContentCheck;

        Assert.True(fill.ConsolidadoFile.IsValid);
        Assert.True(fill.PlanillaFile.IsValid);
        Assert.False(fill.ConsolidadoFile.ShowsError);
        Assert.False(fill.PlanillaFile.ShowsError);

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved, "con el mismo mes en distinto formato la configuración se guarda.");
        Assert.True(context.Gate.IsConfigurationComplete);
    }

    [Fact]
    public async Task A_sheet_name_that_is_not_a_month_warns_in_the_card_without_blocking_the_save()
    {
        // S156: si una hoja no dice el mes, no se puede comparar: se avisa sin bloquear.
        InputWorkbooks.Base(_basePath, "Hoja1");
        InputWorkbooks.Planilla(_planillaPath, "NOVIEMBRE 2026");

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _planillaPath, consolidadoSheet: "Hoja1", planillaSheet: "NOVIEMBRE 2026");
        await fill.PendingContentCheck;

        Assert.True(fill.ConsolidadoFile.IsValid, "un nombre de hoja sin mes no bloquea el campo.");
        Assert.True(fill.PlanillaFile.IsValid);
        Assert.False(fill.ConsolidadoFile.IsBlocking);
        Assert.Contains("No se pudo comprobar", fill.ContentCheckMessage, StringComparison.Ordinal);
        Assert.Contains("Hoja1", fill.ContentCheckMessage, StringComparison.Ordinal);
        Assert.Contains("NOVIEMBRE 2026", fill.ContentCheckMessage, StringComparison.Ordinal);

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved, "un nombre de hoja sin mes no bloquea el guardado.");
    }

    [Fact]
    public async Task The_same_month_with_two_different_years_in_the_sheets_blocks_the_save()
    {
        // S156: el año sólo decide cuando las dos hojas lo traen y no coincide.
        InputWorkbooks.Base(_basePath, "AGOSTO 2025");
        InputWorkbooks.Planilla(_planillaPath, "AGOSTO 2026");

        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        FillSettingsViewModel fill = context.Settings.Fill;

        await SelectAsync(fill, consolidado: _basePath, planilla: _planillaPath, consolidadoSheet: "AGOSTO 2025", planillaSheet: "AGOSTO 2026");
        await fill.PendingContentCheck;

        Assert.False(fill.ConsolidadoFile.IsValid);
        Assert.False(fill.PlanillaFile.IsValid);
        Assert.Contains("no se ejecutará", fill.ConsolidadoFile.ShownMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(await context.Settings.SaveAsync());
    }

    /// <summary>
    /// Escribe las dos rutas, elige las dos hojas y vuelve a validar cada campo, que es lo que hace la pantalla
    /// cuando el analista elige una hoja en el desplegable.
    /// </summary>
    private static async Task SelectAsync(
        FillSettingsViewModel fill,
        string consolidado,
        string planilla,
        string consolidadoSheet,
        string planillaSheet)
    {
        fill.ConsolidadoFile.Value = consolidado;
        await fill.ConsolidadoFile.PendingValidation;
        await fill.PendingSheetReload;

        fill.PlanillaFile.Value = planilla;
        await fill.PlanillaFile.PendingValidation;
        await fill.PendingSheetReload;

        fill.ConsolidatedSheet = consolidadoSheet;
        fill.PlanillaSheet = planillaSheet;

        await fill.ConsolidadoFile.RevalidateAsync();
        await fill.PlanillaFile.RevalidateAsync();
    }
}

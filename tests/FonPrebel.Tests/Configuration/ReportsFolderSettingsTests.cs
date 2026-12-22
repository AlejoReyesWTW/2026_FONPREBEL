using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S158 (spec 0.56, §2.9.1 y §2.12.2): la <b>ruta de informes</b> es un campo nuevo de la sección «Carpetas de
/// PDFs y Reportes de salida», junto a la carpeta de los PDFs; se valida como las demás rutas —la carpeta tiene
/// que existir y poder escribirse— y su ausencia se avisa porque el informe de notificaciones no se genera.
/// </summary>
public sealed class ReportsFolderSettingsTests
{
    private const string ReportsLabel = "Carpeta de informes (Excel de notificaciones)";

    /// <summary>S158: la clave está registrada y nace vacía: ningún valor por defecto inventado (§2.9.1).</summary>
    [Fact]
    public void The_reports_folder_key_is_registered_and_has_no_invented_default()
    {
        Assert.Equal("Output.ReportsFolder", AppConfigurationKeys.ReportsFolder);
        Assert.Contains(AppConfigurationKeys.ReportsFolder, AppConfigurationKeys.Registered);
        Assert.Null(AppConfigurationKeys.ConfirmedInitialValue(AppConfigurationKeys.ReportsFolder));
        Assert.True(AppConfigurationKeys.IsRegistered(AppConfigurationKeys.ReportsFolder));
    }

    /// <summary>S158: tras el primer arranque el campo queda vacío y el analista lo llena.</summary>
    [Fact]
    public async Task The_reports_folder_starts_empty_after_the_first_start()
    {
        using ConfigurationTestContext context = new();

        await context.ConfigurationStore.EnsureDefaultsAsync();
        await context.LoadAsync();

        Assert.Equal(string.Empty, context.Settings.Output.Reports.Value);
        Assert.Null((await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ReportsFolder)).Value);
    }

    /// <summary>
    /// S158: el campo nuevo vive en la <b>misma tarjeta</b> que la carpeta de los PDFs —la sección «Carpetas de
    /// PDFs y Reportes de salida»—, para que el analista vea de un vistazo las dos rutas de salida.
    /// </summary>
    [Fact]
    public async Task The_reports_folder_lives_in_the_same_card_as_the_pdf_output_folder()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel[] outputFields = context.Settings.Output.Fields.ToArray();

        Assert.Contains(outputFields, field => field.Label == FileRouteValidation.OutputFolderParameter);
        Assert.Contains(outputFields, field => field.Label == ReportsLabel);
        Assert.Equal("Carpetas de PDFs y Reportes de salida", context.Settings.Output.Title);

        // La tarjeta de salida es la única que lo muestra: no hay una tarjeta aparte para los informes.
        SettingsSectionViewModel[] otherCards = context.Settings.Cards
            .Where(card => !ReferenceEquals(card, context.Settings.Output))
            .ToArray();

        Assert.DoesNotContain(
            otherCards.SelectMany(card => card.Fields),
            field => field.Label == ReportsLabel);
        Assert.DoesNotContain(otherCards, card => card.Title.Contains("informe", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// S158 y S28: una ruta de informes que no existe deja el campo inválido con el mismo aviso que las demás
    /// rutas, el guardado se rechaza y no se escribe nada.
    /// </summary>
    [Fact]
    public async Task A_missing_reports_folder_leaves_the_field_invalid_and_the_save_is_rejected()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();
        int writes = context.WriteCount;

        ValidatedFieldViewModel reports = context.Settings.Output.Reports;
        string missing = Path.Combine(context.Database.Paths.Root, "informes-que-no-existe");

        reports.BeginEditCommand.Execute(null);
        reports.Value = missing;
        await reports.PendingValidation;

        Assert.False(
            reports.IsValid,
            $"valor={reports.Value}|mensaje={reports.Message}|validando={reports.IsValidating}|resultado={reports.LastResult.IsValid}");
        // La ruta de informes es opcional: el campo escribe inválido en amarillo —no en rojo— y bloquea el guardado.
        Assert.True(reports.ShowsWarning);
        Assert.True(reports.IsBlocking);
        Assert.Contains(FileRouteValidation.ReportsFolderParameter, reports.Message, StringComparison.Ordinal);
        Assert.Contains("no existe una carpeta en esa ruta", reports.Message, StringComparison.Ordinal);

        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved);
        Assert.Equal(writes, context.WriteCount);
        Assert.NotEqual(missing, (await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ReportsFolder)).Value);
    }

    /// <summary>S158 y S28: una ruta de informes que es un archivo tampoco vale, y lo dice con esas palabras.</summary>
    [Fact]
    public async Task A_reports_folder_that_is_a_file_is_rejected_with_its_reason()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel reports = context.Settings.Output.Reports;
        string file = Path.Combine(context.Database.Paths.Root, "informe-suelto.xlsx");
        File.WriteAllText(file, "no es una carpeta");

        reports.BeginEditCommand.Execute(null);
        reports.Value = file;
        await reports.PendingValidation;

        Assert.False(reports.IsValid);
        Assert.Contains("esa ruta es un archivo y esta ruta pide una carpeta", reports.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// S29 y S158: vacío no es inválido. Sin ruta de informes la configuración se puede guardar (las fases 1 a 4
    /// corren igual) y la tarjeta lo avisa: el informe de notificaciones no se genera.
    /// </summary>
    [Fact]
    public async Task An_empty_reports_folder_is_valid_and_the_card_warns_that_no_report_is_generated()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.True(context.Settings.Output.Reports.IsValid);
        Assert.True(context.Settings.Output.ShowsReportsFolderWarning);
        Assert.Contains(
            "no se genera el informe de notificaciones",
            context.Settings.Output.ReportsFolderWarning,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>S158: una carpeta de informes que existe y se puede escribir queda válida, se guarda y se relee.</summary>
    [Fact]
    public async Task A_configured_reports_folder_is_validated_saved_and_read_back()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel reports = context.Settings.Output.Reports;

        reports.BeginEditCommand.Execute(null);
        reports.Value = context.ReportsFolder;
        await reports.PendingValidation;

        Assert.True(reports.IsValid);
        Assert.DoesNotContain(FileRouteValidation.ReportsFolderParameter, reports.Message, StringComparison.Ordinal);
        Assert.False(context.Settings.Output.ShowsReportsFolderWarning);

        Assert.True(await context.Settings.SaveAsync());
        Assert.Equal(
            context.ReportsFolder,
            (await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ReportsFolder)).Value);

        using ConfigurationTestContext reloaded = new();

        await reloaded.ConfigurationStore.WriteTextAsync(AppConfigurationKeys.ReportsFolder, context.ReportsFolder);
        await reloaded.LoadAsync();

        Assert.Equal(context.ReportsFolder, reloaded.Settings.Output.Reports.Value);
        Assert.False(reloaded.Settings.Output.ShowsReportsFolderWarning);
    }

    /// <summary>
    /// S158: la ruta de informes es opcional (amarillo): ni el gate de INICIAR ni el guardado la exigen, porque las
    /// fases 1 a 4 corren sin ella; lo que no se genera, y se avisa, es el informe de la fase 5.
    /// </summary>
    [Fact]
    public async Task The_reports_folder_is_optional_for_the_start_gate()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.FillValidValues();
        context.Settings.Output.Reports.Value = string.Empty;
        await context.Settings.Output.Reports.PendingValidation;

        Assert.True(await context.Settings.SaveAsync());
        Assert.False(context.Settings.Output.Reports.IsRequirementActive);
    }
}

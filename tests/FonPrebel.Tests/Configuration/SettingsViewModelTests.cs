using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Application.Validation;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Security;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S18 y Anexo D: el botón INICIAR sólo se habilita con toda la configuración obligatoria válida, el
/// aviso literal aparece cuando está incompleta y el gate se vuelve a cerrar si un valor se invalida.
/// S6: ningún parámetro se muestra con un valor inventado.
/// </summary>
public sealed class SettingsViewModelTests
{
    [Fact]
    public async Task The_start_gate_is_closed_with_an_incomplete_configuration()
    {
        using ConfigurationTestContext context = new();

        await context.LoadAsync();

        Assert.False(context.Execution.CanStart);
        Assert.True(context.Execution.ShowsIncompleteConfigurationWarning);
        Assert.Equal(
            "Completa todos los campos obligatorios de Configuración para habilitar el inicio del proceso.",
            context.Execution.IncompleteConfigurationWarningText);
        Assert.False(context.Gate.IsConfigurationComplete);
    }

    [Fact]
    public async Task The_start_gate_opens_when_all_mandatory_configuration_is_valid_and_saved()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        await context.FillAndSaveAsync();

        Assert.True(context.Execution.CanStart);
        Assert.False(context.Execution.ShowsIncompleteConfigurationWarning);
        Assert.Equal(SettingsViewModel.SavedMessage, context.Settings.StatusMessage);
        Assert.False(context.Settings.HasStatusError);
    }

    [Fact]
    public async Task The_start_gate_closes_again_when_a_value_is_invalidated()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        Assert.True(context.Execution.CanStart);

        // S42 (A50): el campo que cierra el inicio es la ruta de un libro, el único requisito inicial.
        // Se vacía la de la BASE, que es obligatoria.
        context.Settings.Fill.ConsolidadoFile.Value = string.Empty;
        await context.Settings.Fill.ConsolidadoFile.PendingValidation;

        Assert.False(context.Execution.CanStart);
        Assert.True(context.Execution.ShowsIncompleteConfigurationWarning);
    }

    [Fact]
    public async Task An_invalid_field_message_contains_the_parameter_name()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.Settings.Email.Account.Value = "no-es-un-correo";
        await context.Settings.Email.Account.PendingValidation;

        Assert.False(context.Settings.Email.Account.IsValid);
        // S34: el correo es opcional, así que un valor escrito inválido se marca en amarillo y nunca en rojo;
        // sigue impidiendo guardarlo.
        Assert.True(context.Settings.Email.Account.ShowsWarning);
        Assert.False(context.Settings.Email.Account.ShowsError);
        Assert.True(context.Settings.Email.Account.IsBlocking);
        Assert.Contains(EmailSettingsValidation.AccountParameter, context.Settings.Email.Account.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saving_with_an_invalid_value_neither_persists_nor_reports_success()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.FillValidValues();

        // Un valor escrito que no pasa su comprobación: se escribe una carpeta donde la PLANILLA pide un
        // archivo. Bloquea el guardado y nombra el campo (§2.9.2 r16-r17).
        context.Settings.Fill.PlanillaFile.Value = context.Database.Paths.Root;

        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved);
        Assert.StartsWith(SettingsViewModel.SaveBlockedHeader, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(FileRouteValidation.PlanillaInputParameter, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("esa ruta es una carpeta", context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.True(context.Settings.HasStatusError);

        ConfigurationReadResult<EmailSettings> stored = await context.EmailStore.ReadAsync();

        Assert.Null(stored.Value?.Account);
        Assert.Null((await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.PlanillaPath)).Value);
        Assert.False(context.Execution.CanStart);
    }

    [Fact]
    public async Task Only_the_confirmed_values_are_shown_after_the_first_start()
    {
        using ConfigurationTestContext context = new();
        await context.ConfigurationStore.EnsureDefaultsAsync();

        await context.LoadAsync();

        Assert.Equal("2", context.Settings.Intervals.AutoCheckMinutes.Value);
        Assert.Equal(string.Empty, context.Settings.Email.Account.Value);
        Assert.DoesNotContain(
            context.Settings.AllFields,
            field => field.Label is "Tenant ID" or "Client ID");
        Assert.Equal(string.Empty, context.Settings.Fill.ConsolidadoFile.Value);
        Assert.Equal(string.Empty, context.Settings.Fill.PlanillaFile.Value);
        Assert.Equal(string.Empty, context.Settings.Output.Folder.Value);
        Assert.False(context.Settings.Proxy.IsProxyEnabled);
        Assert.Equal(string.Empty, context.Settings.Proxy.ProxyText.Value);
    }

    [Fact]
    public async Task Saving_persists_the_values_in_sqlite()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        Assert.Equal("2", (await context.ConfigurationStore.ReadIntAsync(AppConfigurationKeys.AutoCheckMinutes)).Value?.ToString());
        Assert.Equal(
            "seguros.fonprebel@ejemplo.test",
            (await context.EmailStore.ReadAsync()).Value?.Account);
        Assert.Equal(
            context.ConsolidadoInputFile,
            (await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ConsolidadoPath)).Value);
        Assert.Equal(
            context.PlanillaInputFile,
            (await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.PlanillaPath)).Value);
        Assert.Equal(
            context.OutputFolder,
            (await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.OutputFolder)).Value);
        Assert.False(AppConfigurationKeys.IsRegistered("SharePoint.TenantId"));
        Assert.False(AppConfigurationKeys.IsRegistered("SharePoint.ClientId"));
        // La clave del tiempo de espera sigue registrada aunque la pantalla ya no tenga su campo (§2.9.3 r5).
        Assert.True(AppConfigurationKeys.IsRegistered(AppConfigurationKeys.SendTimeoutSeconds));
        Assert.Null((await context.ConfigurationStore.ReadIntAsync(AppConfigurationKeys.SendTimeoutSeconds)).Value);
    }

    /// <summary>
    /// S34 (A41) y S35 (A42): el correo salió del gate. Con los dos obligatorios cargados y guardados, INICIAR
    /// se habilita aunque no haya ningún correo activo: sin correo no hay envío, pero el proceso corre
    /// (§2.9.3 r2).
    /// </summary>
    [Fact]
    public async Task The_start_gate_does_not_need_an_active_email()
    {
        using ConfigurationTestContext context = new();

        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Email.Account.Value = string.Empty;
        context.Settings.Email.Password.Value = string.Empty;

        Assert.True(await context.Settings.SaveAsync());
        Assert.Equal(EmailSettings.Empty, (await context.EmailStore.ReadAsync()).Value);
        Assert.False(context.Settings.HasActiveEmail);
        Assert.True(context.Gate.IsConfigurationComplete);
        Assert.True(context.Execution.CanStart);
    }

    /// <summary>
    /// S34 (A41): un campo opcional vacío se muestra en amarillo, nunca en rojo, y no bloquea INICIAR.
    /// </summary>
    [Fact]
    public async Task An_empty_optional_field_is_yellow_and_does_not_block_the_start()
    {
        using ConfigurationTestContext context = new();

        await context.LoadAsync();
        context.FillValidValues();

        ValidatedFieldViewModel host = context.Settings.Email.Account;
        host.BeginEditCommand.Execute(null);
        host.Value = string.Empty;
        await WaitForValidationsAsync(context.Settings);

        Assert.False(host.IsRequired);
        Assert.True(host.ShowsWarning, "un opcional vacío se muestra en amarillo.");
        Assert.False(host.ShowsError, "un opcional vacío nunca se pinta en rojo.");
        Assert.False(host.IsBlocking, "un opcional vacío no impide guardar.");
        Assert.Equal(ValidatedFieldViewModel.OptionalPendingMessage, host.ShownMessage);

        Assert.True(await context.Settings.SaveAsync());
        Assert.True(context.Execution.CanStart, "sin correo el primer proceso puede arrancar.");
    }

    /// <summary>
    /// S34 (A41) y S42 (A50): un campo obligatorio vacío sigue en rojo y sigue cerrando el inicio. Sigue sin
    /// bloquear el guardado parcial (§2.9.2 r16). El obligatorio es la ruta de la PLANILLA: el correo y la
    /// carpeta de PDFs ya no lo son.
    /// </summary>
    [Fact]
    public async Task An_empty_required_field_stays_red_and_blocks_the_start()
    {
        using ConfigurationTestContext context = new();

        await context.LoadAsync();
        context.FillValidValues();

        ValidatedFieldViewModel planilla = context.Settings.Fill.PlanillaFile;
        planilla.BeginEditCommand.Execute(null);
        planilla.Value = string.Empty;
        await WaitForValidationsAsync(context.Settings);

        Assert.True(planilla.IsRequired);
        Assert.True(planilla.ShowsError, "un obligatorio vacío sigue en rojo.");
        Assert.False(planilla.ShowsWarning);
        Assert.False(planilla.IsBlocking, "vacío no bloquea el guardado parcial (§2.9.2 r16).");

        Assert.True(await context.Settings.SaveAsync());
        Assert.False(context.Execution.CanStart, "un obligatorio vacío cierra INICIAR.");
        Assert.True(context.Execution.ShowsIncompleteConfigurationWarning);
    }

    [Fact]
    public async Task Turning_the_proxy_off_clears_and_disables_the_text()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.Settings.Proxy.IsProxyEnabled = true;
        context.Settings.Proxy.ProxyText.Value = "http://proxy.ejemplo.test:8080";

        Assert.True(context.Settings.Proxy.ProxyText.IsEnabled);
        Assert.True((await ValidateProxyAsync(context.Settings)).IsValid);

        context.Settings.Proxy.IsProxyEnabled = false;

        Assert.False(context.Settings.Proxy.ProxyText.IsEnabled);
        Assert.Equal(string.Empty, context.Settings.Proxy.ProxyText.Value);
        Assert.True((await ValidateProxyAsync(context.Settings)).IsValid);
    }

    [Fact]
    public async Task An_inaccessible_database_is_shown_as_an_error_instead_of_throwing()
    {
        ThrowingContextFactory factory = new();
        ConfigurationReadinessGate gate = new();

        // S162: la pantalla necesita el punto único de la ruta de la bitácora; esta prueba no lo lee, así que
        // basta un proveedor sobre rutas de prueba (el constructor no crea carpetas ni toca la base).
        LogPathProvider logPaths = new(
            Path.GetTempPath(),
            Path.Combine(Path.GetTempPath(), "FonPrebel"),
            new AppConfigurationStore(factory, NullLogger<AppConfigurationStore>.Instance),
            TimeSpan.Zero);

        SettingsViewModel settings = new(
            new AppConfigurationStore(factory, NullLogger<AppConfigurationStore>.Instance),
            new EmailSettingsStore(factory, new DpapiCredentialProvider(), NullLogger<EmailSettingsStore>.Instance),
            gate,
            new FakeConnectionMonitor(),
            new FakeConfirmationDialog(),
            new FonPrebel.Infrastructure.Excel.OpenXmlWorkbookReader(),
            logPaths,
            NullLogger<SettingsViewModel>.Instance);

        await settings.LoadAsync();

        Assert.True(settings.HasStorageError);
        Assert.Equal(SettingsViewModel.StorageErrorMessage, settings.StatusMessage);
        Assert.True(settings.HasStatusError);
        Assert.False(gate.IsConfigurationComplete);
    }

    private static async Task<ValidationResult> ValidateProxyAsync(SettingsViewModel settings)
    {
        await settings.Proxy.ProxyText.PendingValidation;

        return settings.Proxy.ProxyText.LastResult;
    }

    /// <summary>Espera a que terminen todas las comprobaciones disparadas por los valores recién escritos.</summary>
    private static async Task WaitForValidationsAsync(SettingsViewModel settings)
    {
        foreach (ValidatedFieldViewModel field in settings.AllFields)
        {
            await field.PendingValidation;
        }
    }
}

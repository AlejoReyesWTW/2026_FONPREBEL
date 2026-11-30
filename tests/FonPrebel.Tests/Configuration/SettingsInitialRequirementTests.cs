using FonPrebel.Application.Validation;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S42 (A50): el requisito inicial real son las dos rutas de insumo. SharePoint —tenant ID y client ID—,
/// el correo, el proxy y la carpeta de PDFs son opcionales en esta etapa, porque las rutas todavía son
/// locales y SharePoint se conecta después: con sólo la BASE y la PLANILLA cargadas y válidas, INICIAR
/// queda habilitado y un guardado no pide confirmación de configuración incompleta.
/// </summary>
public sealed class SettingsInitialRequirementTests
{
    [Fact]
    public async Task The_start_gate_opens_with_only_the_two_paths_valid()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        await FillOnlyTheTwoPathsAsync(context);

        // Ningún otro campo tiene valor: ni SharePoint, ni correo, ni proxy, ni carpeta de PDFs.
        Assert.Equal(string.Empty, context.Settings.SharePoint.TenantId.Value);
        Assert.Equal(string.Empty, context.Settings.SharePoint.ClientId.Value);
        Assert.Equal(string.Empty, context.Settings.Email.Host.Value);
        Assert.Equal(string.Empty, context.Settings.Output.Folder.Value);
        Assert.False(context.Settings.Proxy.IsProxyEnabled);

        Assert.True(context.Gate.IsConfigurationComplete, "sólo las dos rutas son obligatorias (S42).");
        Assert.True(context.Execution.CanStart);
        Assert.False(context.Execution.ShowsIncompleteConfigurationWarning);
    }

    [Fact]
    public async Task Saving_with_only_the_two_paths_does_not_ask_for_confirmation()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        await FillOnlyTheTwoPathsAsync(context);

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved);
        Assert.Equal(0, context.ConfirmationDialog.RequestCount);
        Assert.Equal(SettingsViewModel.SavedMessage, context.Settings.StatusMessage);
        Assert.True(context.Execution.CanStart);
    }

    [Fact]
    public async Task Only_the_two_paths_are_required_and_the_rest_is_yellow()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.Equal(
            new[]
            {
                FileRouteValidation.ConsolidadoInputParameter,
                FileRouteValidation.PlanillaInputParameter,
            },
            context.Settings.RequiredFields.Select(field => field.Label).ToArray());

        ValidatedFieldViewModel[] optional =
        [
            context.Settings.SharePoint.TenantId,
            context.Settings.SharePoint.ClientId,
            context.Settings.Email.Host,
            context.Settings.Email.Port,
            context.Settings.Email.Security,
            context.Settings.Email.Sender,
            context.Settings.Email.Account,
            context.Settings.Email.SendTimeout,
            context.Settings.Proxy.ProxyText,
            context.Settings.Output.Folder,
        ];

        Assert.All(optional, field => Assert.False(field.IsRequired, $"«{field.Label}» ya no es obligatorio (S42)."));
        Assert.All(optional, field => Assert.False(field.ShowsError, $"«{field.Label}» no puede pintarse en rojo."));
        Assert.All(optional, field => Assert.True(field.ShowsWarning, $"«{field.Label}» vacío se muestra en amarillo."));
        Assert.All(optional, field => Assert.False(field.IsBlocking, $"«{field.Label}» vacío no impide guardar."));
    }

    [Fact]
    public async Task The_gate_stays_closed_with_only_one_of_the_two_paths()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.Settings.Fill.ConsolidadoFile.Value = context.ConsolidadoInputFile;
        await WaitForValidationsAsync(context.Settings);

        Assert.True(context.Settings.Fill.ConsolidadoFile.IsValid);
        Assert.False(context.Gate.IsConfigurationComplete, "sin la PLANILLA el proceso no arranca.");
        Assert.False(context.Execution.CanStart);
        Assert.True(context.Execution.ShowsIncompleteConfigurationWarning);
    }

    /// <summary>
    /// §2.9.2 r7 sigue vigente dentro de Correo (A45): con el interruptor encendido el texto del proxy vuelve
    /// a ser obligatorio y cierra INICIAR, pero se sigue mostrando en amarillo porque no es requisito del
    /// primer proceso (S34).
    /// </summary>
    [Fact]
    public async Task The_proxy_text_is_required_again_while_the_switch_is_on()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        await FillOnlyTheTwoPathsAsync(context);
        Assert.True(context.Gate.IsConfigurationComplete);

        context.Settings.Proxy.IsProxyEnabled = true;
        await WaitForValidationsAsync(context.Settings);

        Assert.False(context.Settings.Proxy.ProxyText.IsValid);
        Assert.False(context.Gate.IsConfigurationComplete, "con el proxy encendido su texto es obligatorio.");
        Assert.False(context.Settings.Proxy.ProxyText.ShowsError, "sigue en amarillo: no es requisito del primer proceso.");

        context.Settings.Proxy.ProxyText.Value = "http://proxy.ejemplo.test:8080";
        await WaitForValidationsAsync(context.Settings);

        Assert.True(context.Gate.IsConfigurationComplete);
    }

    private static async Task FillOnlyTheTwoPathsAsync(ConfigurationTestContext context)
    {
        context.Settings.Fill.ConsolidadoFile.Value = context.ConsolidadoInputFile;
        context.Settings.Fill.PlanillaFile.Value = context.PlanillaInputFile;

        await WaitForValidationsAsync(context.Settings);
    }

    /// <summary>Espera a que terminen las comprobaciones disparadas por los valores recién escritos.</summary>
    private static async Task WaitForValidationsAsync(SettingsViewModel settings)
    {
        foreach (ValidatedFieldViewModel field in settings.AllFields)
        {
            await field.PendingValidation;
        }
    }
}

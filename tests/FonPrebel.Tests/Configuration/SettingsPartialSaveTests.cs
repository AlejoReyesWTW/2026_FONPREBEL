using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S29 (§2.9.2 r16-r17): un obligatorio vacío no es un valor inválido. Vacío no impide guardar —cuenta
/// como configuración incompleta y dispara el aviso del punto 12—, un valor escrito que no pasa su
/// comprobación sí bloquea y nunca se persiste, y el rechazo nombra los campos que lo causan con su
/// motivo. El gate de INICIAR sigue exigiendo todos los obligatorios completos y válidos, y desde S42 (A50)
/// los únicos obligatorios son las dos rutas de insumo: SharePoint, el correo, el proxy y la carpeta de PDFs
/// son opcionales y no lo cierran.
/// </summary>
public sealed class SettingsPartialSaveTests
{
    [Fact]
    public async Task Saving_with_only_the_optional_fields_filled_asks_for_confirmation_and_persists()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        // El escenario del analista: completa el correo y deja vacíos los obligatorios de verdad —la BASE y la
        // PLANILLA—. SharePoint y la carpeta de PDFs también quedan vacíos, pero son opcionales (S42).
        context.Settings.Email.Host.Value = "smtp.ejemplo.test";
        context.Settings.Email.Port.Value = "587";
        context.Settings.Email.Security.Value = "StartTls";
        context.Settings.Email.Sender.Value = "seguros@ejemplo.test";
        context.Settings.Email.SendTimeout.Value = "30";
        await WaitForValidationsAsync(context.Settings);

        Assert.All(
            new[]
            {
                context.Settings.Fill.ConsolidadoFile,
                context.Settings.Fill.PlanillaFile,
                context.Settings.SharePoint.TenantId,
                context.Settings.SharePoint.ClientId,
                context.Settings.Output.Folder,
            },
            required => Assert.Equal(string.Empty, required.Value));

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved, "un obligatorio vacío no puede bloquear el guardado (§2.9.2 r16).");
        Assert.Equal(1, context.ConfirmationDialog.RequestCount);
        Assert.Equal(SettingsViewModel.IncompleteSaveTitle, context.ConfirmationDialog.LastTitle);
        Assert.Equal("smtp.ejemplo.test", (await context.EmailStore.ReadAsync()).Value?.Host);
        Assert.Equal(587, (await context.EmailStore.ReadAsync()).Value?.Port);
        Assert.Null((await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ConsolidadoPath)).Value);
        Assert.Equal(SettingsViewModel.SavedMessage, context.Settings.StatusMessage);
        Assert.False(context.Settings.HasStatusError);
    }

    [Fact]
    public async Task A_written_route_that_does_not_exist_blocks_the_save_and_the_message_names_it()
    {
        using ConfigurationTestContext context = new();
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();
        context.FillValidValues();

        string missing = Path.Combine(context.Database.Paths.Root, "base-inexistente.xlsx");
        context.Settings.Fill.ConsolidadoFile.BeginEditCommand.Execute(null);
        context.Settings.Fill.ConsolidadoFile.Value = missing;
        await context.Settings.Fill.ConsolidadoFile.PendingValidation;

        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved, "un valor escrito inválido sí impide guardar (§2.9.2 r16).");
        Assert.Equal(0, context.WriteCount);
        Assert.Equal(0, context.ConfirmationDialog.RequestCount);
        Assert.True(context.Settings.HasStatusError);
        Assert.Contains(FileRouteValidation.ConsolidadoInputParameter, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("no existe un archivo en esa ruta", context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(FileRouteValidation.PlanillaInputParameter, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Null((await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.ConsolidadoPath)).Value);
    }

    [Fact]
    public async Task An_empty_required_field_does_not_block_the_save_and_is_never_green()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel basePath = context.Settings.Fill.ConsolidadoFile;

        Assert.False(basePath.IsValid);
        Assert.True(basePath.IsRequired);
        Assert.False(basePath.IsBlocking, "un obligatorio vacío no impide guardar (§2.9.2 r16).");
        Assert.True(basePath.ShowsError, "un obligatorio vacío se señala en rojo.");
        Assert.False(basePath.ShowsWarning, "el rojo es de los obligatorios.");
        Assert.False(basePath.ShowsSuccess, "un campo vacío nunca se muestra en verde.");
        Assert.Contains("obligatoria", basePath.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Lo que reportó el analista: editaba, borraba lo escrito y el campo quedaba en verde. Vacío no
    /// bloquea el guardado, pero se señala en rojo como incompleto.
    /// </summary>
    [Fact]
    public async Task Clearing_a_field_after_editing_leaves_it_red_and_never_green()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel basePath = context.Settings.Fill.ConsolidadoFile;
        basePath.BeginEditCommand.Execute(null);
        basePath.Value = context.ConsolidadoInputFile;
        await basePath.PendingValidation;

        basePath.Value = string.Empty;
        await basePath.PendingValidation;

        Assert.True(basePath.ShowsError, "un campo vacío se señala en rojo como incompleto.");
        Assert.False(basePath.ShowsSuccess, "un campo vacío nunca se muestra en verde.");
        Assert.False(basePath.IsBlocking, "pero no impide guardar.");
    }

    [Fact]
    public async Task The_start_gate_keeps_requiring_every_required_field_filled_and_valid()
    {
        using ConfigurationTestContext context = new();
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Fill.PlanillaFile.Value = string.Empty;
        await WaitForValidationsAsync(context.Settings);

        Assert.True(await context.Settings.SaveAsync(), "Vaciar una ruta no impide guardar el resto.");
        Assert.False(
            context.Gate.IsConfigurationComplete,
            "Con un obligatorio vacío el aplicativo no puede ejecutarse: INICIAR sigue cerrado.");

        context.Settings.Fill.PlanillaFile.Value = context.PlanillaInputFile;
        await WaitForValidationsAsync(context.Settings);

        Assert.True(await context.Settings.SaveAsync());
        Assert.True(context.Gate.IsConfigurationComplete);
    }

    [Fact]
    public async Task A_save_waits_for_a_field_that_is_still_validating_instead_of_rejecting()
    {
        using ConfigurationTestContext context = new(TimeSpan.FromMilliseconds(80));
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();
        context.FillValidValues();
        await WaitForValidationsAsync(context.Settings);

        context.Settings.Email.Host.Value = "smtp.otro.test";
        Assert.True(context.Settings.Email.Host.IsValidating);

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved);
        Assert.Equal(0, context.ConfirmationDialog.RequestCount);
        Assert.True(context.Settings.Email.Host.IsValid);
        Assert.Equal("smtp.otro.test", (await context.EmailStore.ReadAsync()).Value?.Host);
    }

    private static async Task WaitForValidationsAsync(SettingsViewModel settings)
    {
        foreach (ValidatedFieldViewModel field in settings.AllFields)
        {
            await field.PendingValidation;
        }
    }
}

using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S46 (A55): un guardado exitoso deja un aviso modal de una sola acción que dice que la información quedó
/// guardada y que ya se puede empezar con la fase 1, y que nombra los datos opcionales que faltan —la
/// carpeta de los PDFs de salida y los datos del correo— sin bloquear el guardado. Cuando no falta ninguno,
/// el aviso lo dice en positivo en vez de enumerar ausencias.
/// </summary>
public sealed class SettingsSavedNoticeTests
{
    [Fact]
    public async Task A_successful_save_leaves_a_single_action_notice_saying_the_first_phase_can_start()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved);
        Assert.Equal(1, context.ConfirmationDialog.AcknowledgeCount);
        Assert.Equal("Configuración guardada", context.ConfirmationDialog.LastAcknowledgeTitle);

        string notice = context.ConfirmationDialog.LastAcknowledgeMessage;

        Assert.Contains("quedó guardada", notice, StringComparison.Ordinal);
        Assert.Contains("fase 1", notice, StringComparison.Ordinal);
        Assert.Contains("BASE", notice, StringComparison.Ordinal);
        Assert.Contains("PLANILLA", notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_notice_names_the_missing_pdf_folder_and_does_not_mention_the_email()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Output.Folder.Value = string.Empty;

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved);

        string notice = context.ConfirmationDialog.LastAcknowledgeMessage;

        Assert.Contains("carpeta de los PDFs de salida", notice, StringComparison.Ordinal);
        Assert.Contains("no se generan los PDFs", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("correo", notice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_notice_names_the_missing_email_data_and_does_not_mention_the_pdf_folder()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();

        // Sin servidor de correo ni remitente no hay con qué enviar: es el grupo que falta.
        context.Settings.Email.Host.Value = string.Empty;
        context.Settings.Email.Sender.Value = string.Empty;

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved);

        string notice = context.ConfirmationDialog.LastAcknowledgeMessage;

        Assert.Contains("datos del correo", notice, StringComparison.Ordinal);
        Assert.Contains("no se envían los correos", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("PDF", notice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_notice_says_everything_is_complete_when_no_optional_data_is_missing()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();

        await context.Settings.SaveAsync();

        string notice = context.ConfirmationDialog.LastAcknowledgeMessage;

        Assert.DoesNotContain("falta", notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ya están completos", notice, StringComparison.Ordinal);
        Assert.Contains("los PDFs se van a generar", notice, StringComparison.Ordinal);
        Assert.Contains("los correos se van a enviar", notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_optional_never_blocks_the_save_and_the_notice_names_both_groups()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        // S42: sólo las dos rutas de los libros son obligatorias; el resto queda vacío a propósito.
        context.Settings.Fill.ConsolidadoFile.Value = context.ConsolidadoInputFile;
        context.Settings.Fill.PlanillaFile.Value = context.PlanillaInputFile;

        bool saved = await context.Settings.SaveAsync();

        Assert.True(saved);
        Assert.True(context.WriteCount > 0);
        Assert.Equal(SettingsViewModel.SavedMessage, context.Settings.StatusMessage);
        Assert.Equal(1, context.ConfirmationDialog.AcknowledgeCount);

        string notice = context.ConfirmationDialog.LastAcknowledgeMessage;

        Assert.Contains("carpeta de los PDFs de salida", notice, StringComparison.Ordinal);
        Assert.Contains("datos del correo", notice, StringComparison.Ordinal);
        Assert.Contains("el proceso corre igual", notice, StringComparison.Ordinal);
    }
}

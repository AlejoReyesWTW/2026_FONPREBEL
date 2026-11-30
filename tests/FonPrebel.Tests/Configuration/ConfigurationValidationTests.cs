using System.IO;
using FonPrebel.Application.Validation;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S6 y §2.9.2: una prueba por regla de validación de la configuración, incluido el puerto obligatorio
/// siempre, la condición del proxy y las rutas con comprobación real de existencia y escritura.
/// </summary>
public sealed class ConfigurationValidationTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("58,7")]
    public void The_email_port_is_required_and_must_be_between_1_and_65535(string value)
    {
        ValidationResult result = EmailSettingsValidation.ValidatePort(value);

        Assert.False(result.IsValid);
        Assert.Contains(EmailSettingsValidation.PortParameter, result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("25")]
    [InlineData("587")]
    [InlineData("65535")]
    public void A_valid_email_port_is_accepted(string value)
    {
        Assert.True(EmailSettingsValidation.ValidatePort(value).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void The_email_host_and_security_are_required(string value)
    {
        ValidationResult host = EmailSettingsValidation.ValidateHost(value);
        ValidationResult security = EmailSettingsValidation.ValidateSecurity(value);

        Assert.False(host.IsValid);
        Assert.Contains(EmailSettingsValidation.HostParameter, host.Message, StringComparison.Ordinal);
        Assert.False(security.IsValid);
        Assert.Contains(EmailSettingsValidation.SecurityParameter, security.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no-es-un-correo")]
    [InlineData("seguros@")]
    [InlineData("seguros@@ejemplo.test")]
    [InlineData("seguros ejemplo")]
    public void The_sender_must_have_an_address_format(string value)
    {
        ValidationResult result = EmailSettingsValidation.ValidateSender(value);

        Assert.False(result.IsValid);
        Assert.Contains(EmailSettingsValidation.SenderParameter, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_valid_sender_address_is_accepted()
    {
        Assert.True(EmailSettingsValidation.ValidateSender("seguros.fonprebel@ejemplo.test").IsValid);
    }

    [Fact]
    public void The_account_is_not_required_while_the_authentication_protocol_is_pending()
    {
        Assert.True(EmailSettingsValidation.ValidateAccount(string.Empty, requiredByProtocol: false).IsValid);
        Assert.True(EmailSettingsValidation.ValidateAccount(null, requiredByProtocol: false).IsValid);

        ValidationResult required = EmailSettingsValidation.ValidateAccount(string.Empty, requiredByProtocol: true);

        Assert.False(required.IsValid);
        Assert.Contains(EmailSettingsValidation.AccountParameter, required.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_send_timeout_must_be_a_positive_integer()
    {
        Assert.True(EmailSettingsValidation.ValidateSendTimeout("30").IsValid);
        Assert.False(EmailSettingsValidation.ValidateSendTimeout("0").IsValid);
        Assert.False(EmailSettingsValidation.ValidateSendTimeout(string.Empty).IsValid);
    }

    [Fact]
    public void The_proxy_text_is_optional_when_the_switch_is_off()
    {
        Assert.True(ProxySettingsValidation.ValidateText(enabled: false, text: string.Empty).IsValid);
        Assert.True(ProxySettingsValidation.ValidateText(enabled: false, text: null).IsValid);
    }

    [Fact]
    public void The_proxy_text_is_required_when_the_switch_is_on()
    {
        ValidationResult empty = ProxySettingsValidation.ValidateText(enabled: true, text: "  ");

        Assert.False(empty.IsValid);
        Assert.Contains(ProxySettingsValidation.ProxyTextParameter, empty.Message, StringComparison.Ordinal);
        Assert.True(ProxySettingsValidation.ValidateText(enabled: true, text: "http://proxy.ejemplo.test:8080").IsValid);
    }

    [Fact]
    public void The_two_inputs_are_required_files_and_the_output_folder_is_optional()
    {
        ValidationResult basePath = FileRouteValidation.ValidateConsolidadoInput(string.Empty);
        ValidationResult planillaPath = FileRouteValidation.ValidatePlanillaInput(null);

        Assert.False(basePath.IsValid);
        Assert.Contains(FileRouteValidation.ConsolidadoInputParameter, basePath.Message, StringComparison.Ordinal);
        Assert.False(planillaPath.IsValid);
        Assert.Contains(FileRouteValidation.PlanillaInputParameter, planillaPath.Message, StringComparison.Ordinal);

        // S34: la carpeta de salida es opcional, así que vacía es un valor aceptable.
        Assert.True(FileRouteValidation.ValidateOutputFolder(string.Empty).IsValid);
        Assert.True(FileRouteValidation.ValidateOutputFolder(null).IsValid);
    }

    [Fact]
    public void A_route_that_does_not_exist_is_invalid()
    {
        using TempDirectory temp = new();
        string missingFile = Path.Combine(temp.Path, "no-existe.xlsx");
        string missingFolder = Path.Combine(temp.Path, "no-existe");

        Assert.False(FileRouteValidation.ValidateConsolidadoInput(missingFile).IsValid);
        Assert.False(FileRouteValidation.ValidatePlanillaInput(missingFile).IsValid);
        Assert.False(FileRouteValidation.ValidateOutputFolder(missingFolder).IsValid);
    }

    [Fact]
    public void The_existing_routes_with_write_permission_are_valid()
    {
        using TempDirectory temp = new();
        string basePath = Path.Combine(temp.Path, "base.xlsx");
        string planillaPath = Path.Combine(temp.Path, "planilla.xlsx");
        string output = Path.Combine(temp.Path, "salida");

        File.WriteAllText(basePath, "base");
        File.WriteAllText(planillaPath, "planilla");
        Directory.CreateDirectory(output);

        Assert.True(FileRouteValidation.ValidateConsolidadoInput(basePath).IsValid);
        Assert.True(FileRouteValidation.ValidatePlanillaInput(planillaPath).IsValid);
        Assert.True(FileRouteValidation.ValidateOutputFolder(output).IsValid);
        Assert.Empty(Directory.GetFiles(output));
    }

    [Fact]
    public void The_planilla_must_be_writable()
    {
        using TempDirectory temp = new();
        string planillaPath = Path.Combine(temp.Path, "planilla.xlsx");
        File.WriteAllText(planillaPath, "planilla");
        File.SetAttributes(planillaPath, FileAttributes.ReadOnly);

        try
        {
            ValidationResult result = FileRouteValidation.ValidatePlanillaInput(planillaPath);

            Assert.False(result.IsValid);
            Assert.Contains(FileRouteValidation.PlanillaInputParameter, result.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.SetAttributes(planillaPath, FileAttributes.Normal);
        }
    }

    [Fact]
    public void The_output_folder_must_be_writable_when_it_has_a_value()
    {
        using TempDirectory temp = new();
        string existingFile = Path.Combine(temp.Path, "salida.txt");
        File.WriteAllText(existingFile, "x");

        ValidationResult result = FileRouteValidation.ValidateOutputFolder(existingFile);

        Assert.False(result.IsValid);
        Assert.Contains(FileRouteValidation.OutputFolderParameter, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sharepoint_access_data_is_required()
    {
        ValidationResult tenant = SharePointSettingsValidation.ValidateTenantId(string.Empty);
        ValidationResult client = SharePointSettingsValidation.ValidateClientId("   ");

        Assert.False(tenant.IsValid);
        Assert.Contains(SharePointSettingsValidation.TenantIdParameter, tenant.Message, StringComparison.Ordinal);
        Assert.False(client.IsValid);
        Assert.Contains(SharePointSettingsValidation.ClientIdParameter, client.Message, StringComparison.Ordinal);

        Assert.True(SharePointSettingsValidation.ValidateTenantId("11111111-1111-1111-1111-111111111111").IsValid);
        Assert.True(SharePointSettingsValidation.ValidateClientId("22222222-2222-2222-2222-222222222222").IsValid);
    }

    [Fact]
    public void The_auto_check_interval_is_a_positive_integer()
    {
        Assert.True(ConcurrencySettingsValidation.ValidateAutoCheckMinutes("2").IsValid);
        Assert.False(ConcurrencySettingsValidation.ValidateAutoCheckMinutes("0").IsValid);
        Assert.False(ConcurrencySettingsValidation.ValidateAutoCheckMinutes(string.Empty).IsValid);
    }

    [Fact]
    public void The_credential_edit_mode_requires_three_matching_fields()
    {
        ValidationResult missingPrevious = CredentialValidation.ValidateAll(string.Empty, "nueva", "nueva");
        ValidationResult missingNew = CredentialValidation.ValidateAll("anterior", string.Empty, string.Empty);
        ValidationResult mismatch = CredentialValidation.ValidateAll("anterior", "nueva", "otra");

        Assert.False(missingPrevious.IsValid);
        Assert.Contains(CredentialValidation.PreviousParameter, missingPrevious.Message, StringComparison.Ordinal);
        Assert.False(missingNew.IsValid);
        Assert.Contains(CredentialValidation.NewParameter, missingNew.Message, StringComparison.Ordinal);
        Assert.False(mismatch.IsValid);
        Assert.Contains(CredentialValidation.ConfirmationParameter, mismatch.Message, StringComparison.Ordinal);
        Assert.True(CredentialValidation.ValidateAll("anterior", "nueva", "nueva").IsValid);
    }

    [Fact]
    public void Every_invalid_message_starts_with_the_parameter_name()
    {
        (string Parameter, ValidationResult Result)[] invalid =
        {
            (EmailSettingsValidation.HostParameter, EmailSettingsValidation.ValidateHost(null)),
            (EmailSettingsValidation.PortParameter, EmailSettingsValidation.ValidatePort(null)),
            (EmailSettingsValidation.SecurityParameter, EmailSettingsValidation.ValidateSecurity(null)),
            (EmailSettingsValidation.SenderParameter, EmailSettingsValidation.ValidateSender(null)),
            (EmailSettingsValidation.SendTimeoutParameter, EmailSettingsValidation.ValidateSendTimeout(null)),
            (ProxySettingsValidation.ProxyTextParameter, ProxySettingsValidation.ValidateText(true, null)),
            (FileRouteValidation.ConsolidadoInputParameter, FileRouteValidation.ValidateConsolidadoInput(null)),
            (FileRouteValidation.PlanillaInputParameter, FileRouteValidation.ValidatePlanillaInput(null)),
            (SharePointSettingsValidation.TenantIdParameter, SharePointSettingsValidation.ValidateTenantId(null)),
            (SharePointSettingsValidation.ClientIdParameter, SharePointSettingsValidation.ValidateClientId(null)),
            (ConcurrencySettingsValidation.AutoCheckParameter, ConcurrencySettingsValidation.ValidateAutoCheckMinutes(null)),
        };

        Assert.All(invalid, entry =>
        {
            Assert.False(entry.Result.IsValid);
            Assert.StartsWith($"{entry.Parameter}:", entry.Result.Message, StringComparison.Ordinal);
        });
    }
}

using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.FileStorage;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14: la sonda de archivos sólo afirma lo que comprobó, y desde A39 y A42 (S32 y S35) trabaja con las
/// tres rutas que quedaron registradas —la BASE, la PLANILLA y la carpeta de salida—, no con las cuatro del
/// servidor de archivos. Sin rutas configuradas no hay verde ni rojo; con una ruta que responde hay verde;
/// con una que no existe hay rojo con el motivo.
/// </summary>
public sealed class FileServerConnectionProbeTests
{
    [Fact]
    public async Task Without_configured_routes_the_state_is_unknown_and_never_green_or_red()
    {
        using ConnectionProbeTestContext context = new();
        FileServerConnectionProbe probe = context.CreateFileProbe();

        ConnectionProbeResult result = await probe.ProbeAsync();

        Assert.Equal(FileServerConnectionProbe.DisplayName, result.TargetName);
        Assert.Equal(ConnectionHosting.Local, result.Hosting);
        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal("sin configurar", result.Reason);
        Assert.Contains("sin configurar", result.Message);
        Assert.Null(result.DurationMilliseconds);
        Assert.NotEqual(ConnectionProbeStatus.Online, result.Status);
        Assert.NotEqual(ConnectionProbeStatus.Offline, result.Status);
        Assert.False(result.Responded);
    }

    [Fact]
    public async Task One_good_input_path_is_enough_to_respond_and_it_says_one_of_three()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));

        ConnectionProbeResult result = await context.CreateFileProbe().ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Equal(ConnectionHosting.Local, result.Hosting);
        Assert.True(result.Responded);
        Assert.NotNull(result.DurationMilliseconds);
        Assert.Null(result.Reason);
        Assert.Contains("1 de 3", result.Message);
    }

    [Fact]
    public async Task The_three_configured_routes_that_respond_leave_the_state_green()
    {
        using ConnectionProbeTestContext context = new();

        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));
        await context.SetRouteAsync(AppConfigurationKeys.PlanillaPath, context.CreateFile("planilla.xlsx"));
        await context.SetRouteAsync(AppConfigurationKeys.OutputFolder, context.CreateFolder("salida"));

        ConnectionProbeResult result = await context.CreateFileProbe().ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Contains("3 de 3", result.Message);
    }

    [Fact]
    public async Task The_probe_always_reports_local_even_with_old_sharepoint_rows_in_the_database()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));
        await context.SetLegacyRowAsync("SharePoint.TenantId", "tenant-viejo");
        await context.SetLegacyRowAsync("SharePoint.ClientId", "client-viejo");

        ConnectionProbeResult result = await context.CreateFileProbe().ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Equal(ConnectionHosting.Local, result.Hosting);
    }

    [Fact]
    public async Task A_missing_input_file_does_not_respond_and_reports_the_reason()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.MissingPath("no-existe.xlsx"));

        ConnectionProbeResult result = await context.CreateFileProbe().ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        Assert.False(result.Responded);
        Assert.NotNull(result.Reason);
        Assert.Contains("no existe", result.Reason);
        Assert.Contains("Ruta de la BASE", result.Message);
        Assert.NotNull(result.DurationMilliseconds);
    }

    [Fact]
    public async Task A_missing_output_folder_does_not_respond_and_reports_the_reason()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.OutputFolder, context.MissingPath("salida-que-no-existe"));

        ConnectionProbeResult result = await context.CreateFileProbe().ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        Assert.Contains("Carpeta de salida", result.Reason!);
        Assert.Contains("no existe", result.Reason);
    }

    [Fact]
    public async Task One_missing_route_makes_the_whole_check_red_and_names_every_failure()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));
        await context.SetRouteAsync(AppConfigurationKeys.PlanillaPath, context.MissingPath("planilla.xlsx"));

        ConnectionProbeResult result = await context.CreateFileProbe().ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        Assert.Contains("Ruta de la PLANILLA", result.Reason!);
        Assert.DoesNotContain("Ruta de la BASE", result.Reason);
    }
}

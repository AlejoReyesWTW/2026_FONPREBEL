using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// Base SQLite temporal, bitácoras reales en carpeta temporal y el servicio de envío de la fase 4 con el
/// navegador y la sesión doblados: ningún envío abre Edge y lo que se afirma se lee con un contexto nuevo.
/// </summary>
internal sealed class EmailSendingFixture : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly TempDirectory _logs = new();
    private readonly TempDirectory _files = new();
    private readonly ServiceProvider _provider;
    private readonly Serilog.Core.Logger _serilog;

    public EmailSendingFixture(IOutlookProfileLock? profileLock = null)
    {
        _database.Migrate();
        Paths = new AppPaths(_logs.Path);
        _serilog = FonPrebelLogging.CreateConfiguration(Paths).CreateLogger();

        ServiceCollection services = new();
        services.AddLogging(builder => builder.AddSerilog(_serilog, dispose: false));
        services.AddFonPrebelBatches();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(_database.Factory);
        _provider = services.BuildServiceProvider();

        Store = new EmailSettingsStore(
            _database.Factory,
            new DpapiCredentialProvider(),
            _provider.GetRequiredService<ILogger<EmailSettingsStore>>());
        Batches = _provider.GetRequiredService<IBatchService>();
        Recipients = _provider.GetRequiredService<IBatchRecipientService>();
        Session = new FakeOutlookSessionService();
        Browsers = new FakeOutlookBrowserFactory(Browser);
        ProfileLock = profileLock ?? new OutlookProfileLock();
        Service = new EmailSendingService(
            Store,
            Session,
            Browsers,
            Recipients,
            ProfileLock,
            _provider.GetRequiredService<ILogger<EmailSendingService>>());
    }

    public AppPaths Paths { get; }

    public EmailSettingsStore Store { get; }

    public IBatchService Batches { get; }

    public IBatchRecipientService Recipients { get; }

    public FakeOutlookBrowser Browser { get; } = new();

    public FakeOutlookBrowserFactory Browsers { get; }

    public FakeOutlookSessionService Session { get; }

    /// <summary>Arriendo del perfil de Edge de Outlook: uno solo a la vez (S69).</summary>
    public IOutlookProfileLock ProfileLock { get; }

    public EmailSendingService Service { get; }

    private DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>Deja un correo activo guardado como lo deja la tarjeta «Correo y credenciales».</summary>
    public async Task SetActiveEmailAsync(
        string account = "seguros.fonprebel@ejemplo.test",
        string? password = "Clave-De-Prueba-2026",
        string? cc = null)
    {
        ConfigurationWriteResult result = await Store.WriteAsync(account, password, cc);

        Assert.True(result.Succeeded, "El correo de la prueba debe guardarse en la base temporal.");
    }

    /// <summary>Crea un lote con sus destinatarios ya registrados y con el PDF y el envío que pida cada uno.</summary>
    public async Task<int> CreateBatchAsync(params RecipientSeed[] seeds)
    {
        BatchOperationResult<BatchCreated> created = await Batches.CreateAsync(
            new BatchCreationRequest(2026, 11, Environment.UserName));

        Assert.True(created.Succeeded, created.Detail);

        int batchId = created.Value!.BatchId;

        BatchOperationResult registered = await Recipients.RegisterAsync(
            batchId,
            [.. seeds.Select(seed => new RecipientRegistration(
                seed.Cedula,
                "Jubilado " + seed.Cedula,
                seed.Email))]);

        Assert.True(registered.Succeeded, registered.Detail);

        foreach (RecipientSeed seed in seeds)
        {
            string path = seed.PdfPath ?? Path.Combine(_files.Path, "Jubilado " + seed.Cedula + ".pdf");

            if (seed.PdfStatus != PdfStatus.PENDIENTE)
            {
                BatchOperationResult pdf = await Recipients.UpdatePdfStatusAsync(
                    new RecipientPdfUpdate(
                        batchId,
                        seed.Cedula,
                        seed.PdfStatus,
                        seed.PdfStatus == PdfStatus.GENERADO ? path : null));

                Assert.True(pdf.Succeeded, pdf.Detail);
            }

            if (seed.SendStatus is SendStatus status)
            {
                DateTime? confirmed = status == SendStatus.ENVIADO ? DateTime.UtcNow : null;
                BatchOperationResult send = await Recipients.UpdateSendStatusAsync(
                    new RecipientSendUpdate(batchId, seed.Cedula, status, confirmed));

                Assert.True(send.Succeeded, send.Detail);
            }
        }

        return batchId;
    }

    /// <summary>Lee un destinatario con contexto nuevo: lo que se afirma es lo que quedó en la base.</summary>
    public async Task<BatchRecipient> ReadRecipientAsync(int batchId, string cedula)
    {
        await using AppDbContext context = await _database.Factory.CreateDbContextAsync();

        return await context.BatchRecipients.SingleAsync(
            row => row.BatchId == batchId && row.Cedula == cedula);
    }

    /// <summary>Lee un destinatario de forma sincrónica, para mirar la base dentro del envío.</summary>
    public BatchRecipient ReadRecipient(int batchId, string cedula)
    {
        using AppDbContext context = _database.CreateContext();

        return context.BatchRecipients.Single(row => row.BatchId == batchId && row.Cedula == cedula);
    }

    public string[] ExecutionLogLines() => [.. LogFileReader.ReadLastLines(Paths.ExecutionLogPath(Today), 300)];

    public string[] ErrorLogLines() => [.. LogFileReader.ReadLastLines(Paths.ErrorLogPath(Today), 300)];

    public string[] InconsistencyLogLines() => [.. LogFileReader.ReadLastLines(Paths.InconsistencyLogPath(Today), 300)];

    public void Dispose()
    {
        _provider.Dispose();
        _serilog.Dispose();
        _database.Dispose();
        _files.Dispose();
        _logs.Dispose();
    }
}

/// <summary>Destinatario que arma una prueba de envío: su correo, su PDF y el estado de envío de partida.</summary>
internal sealed record RecipientSeed(
    string Cedula,
    string? Email,
    PdfStatus PdfStatus = PdfStatus.GENERADO,
    SendStatus? SendStatus = null,
    string? PdfPath = null);

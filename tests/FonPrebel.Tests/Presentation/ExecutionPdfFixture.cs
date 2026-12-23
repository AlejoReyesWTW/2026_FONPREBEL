using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Pdf;
using FonPrebel.Infrastructure.Security;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Excel;
using FonPrebel.Tests.Outlook;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Corrida real de la fase 3 (T1, S12) sobre una base temporal y dos libros de Excel escritos con OpenXml:
/// la PLANILLA arranca sin cuotas ni totales, la fase 2 la completa con la calculadora y el escritor de
/// verdad, y la fase 3 vuelve a leerla para armar un PDF por jubilado.
/// </summary>
/// <remarks>
/// <para>
/// Los jubilados son dos: uno completo —una póliza de dos filas y un concepto, todos con su total escrito en
/// la hoja— y uno cuya póliza no está en la BASE, así que la fase 2 deja su cuota como estaba y la fase 3 no
/// le genera documento. Ningún libro se abre con un doble: el lector, la calculadora, el escritor y el
/// generador de PDF son los del producto.
/// </para>
/// <para>
/// La bitácora de la aplicación es global, así que el armado la redirige a su carpeta temporal y las pruebas
/// que la usan viven en la colección sin paralelismo (<see cref="LogCollection"/>).
/// </para>
/// </remarks>
internal sealed partial class ExecutionPdfFixture : IDisposable
{
    /// <summary>Hoja de la BASE que lee la fase 1.</summary>
    internal const string BaseSheet = "AGOSTO";

    /// <summary>Hoja de la PLANILLA que la fase 2 escribe y la fase 3 vuelve a leer.</summary>
    internal const string PlanillaSheet = "AGOSTO 2026";

    /// <summary>Jubilado con todas sus filas completas: tiene documento.</summary>
    internal const string CompleteCedula = "8123456";

    /// <summary>Nombre del jubilado completo en la PLANILLA: el nombre del archivo de su PDF.</summary>
    internal const string CompleteFullName = "JUBILADO COMPLETO";

    /// <summary>Jubilado cuya póliza no está en la BASE: se queda sin cuota y sin documento.</summary>
    internal const string IncompleteCedula = "7654321";

    /// <summary>Póliza del jubilado completo, presente en los dos archivos.</summary>
    internal const string Policy = "91000110359";

    /// <summary>Póliza del jubilado sin datos, que la BASE no trae.</summary>
    internal const string MissingPolicy = "555";

    private readonly ServiceProvider _provider;
    private readonly TempDirectory _files = new();
    private readonly TempDirectory _logs = new();
    private readonly TestDatabase _database = new();
    private readonly Serilog.ILogger _previousLogger;
    private bool _seeded;
    private readonly bool _withIncompleteRetiree;
    private readonly string? _planillaEmail;
    private readonly string _planillaSheet;

    /// <param name="withOutputFolder">Indica si la corrida configura la carpeta de salida (§2.24.1).</param>
    /// <param name="reports">
    /// Generador de PDFs de la corrida. Nulo usa el del producto; una prueba puede envolverlo para observar o
    /// disparar algo en medio de la fase 3, por ejemplo una cancelación pedida por el analista.
    /// </param>
    /// <param name="planillaEmail">
    /// Correo que trae la columna <c>CORREO ELECTRÓNICO</c> de la PLANILLA (Anexo B). Nulo deja la hoja sin esa
    /// columna, como la traían las pruebas de la fase 3 antes de leer el correo del jubilado.
    /// </param>
    /// <param name="wrapBatches">Envuelve el servicio real de lotes para las pruebas que necesitan simular un fallo al cerrar.</param>
    /// <param name="notificationReport">
    /// S145: servicio del informe que la corrida usa. Nulo usa el del producto; una prueba puede doblarlo para
    /// observar en qué paso va la fase 5 o para retenerla mientras comprueba lo que la pantalla muestra.
    /// </param>
    internal ExecutionPdfFixture(
        bool withOutputFolder = true,
        IPdfReportBuilder? reports = null,
        bool withIncompleteRetiree = true,
        string? planillaEmail = null,
        string planillaSheet = PlanillaSheet,
        Func<IBatchService, IBatchService>? wrapBatches = null,
        INotificationReportService? notificationReport = null,
        bool withReportsFolder = true)
    {
        _withIncompleteRetiree = withIncompleteRetiree;
        _planillaEmail = planillaEmail;
        _planillaSheet = planillaSheet;
        WithReportsFolder = withReportsFolder;
        Reports = reports ?? new PdfReportBuilder();

        _database.Migrate();

        BasePath = WorkbookFile.Create(Path.Combine(_files.Path, "BASE ASEGURADOS 2026.xlsx"), BasePlan());
        PlanillaPath = WorkbookFile.Create(
            Path.Combine(_files.Path, "PLANILLA DE COBROS 2026.xlsx"),
            AddEmailColumn,
            PlanillaPlan());
        OutputFolder = Path.Combine(_files.Path, "salida");
        ReportsFolder = Path.Combine(_files.Path, "Informes");

        if (withReportsFolder)
        {
            Directory.CreateDirectory(ReportsFolder);
        }

        OriginalPlanillaHash = Hash(PlanillaPath);

        Paths = new AppPaths(_logs.Path);
        _previousLogger = Log.Logger;
        Log.Logger = FonPrebelLogging.CreateConfiguration(Paths).CreateLogger();

        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelBatches();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(_database.Factory);

        _provider = services.BuildServiceProvider();

        Store = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);

        Recipients = _provider.GetRequiredService<IBatchRecipientService>();
        State = _provider.GetRequiredService<IBatchStateQuery>();
        Batches = _provider.GetRequiredService<IBatchService>();

        EmailStore = new EmailSettingsStore(
            _database.Factory,
            new DpapiCredentialProvider(),
            NullLogger<EmailSettingsStore>.Instance);
        EmailSession = new FakeOutlookSessionService();
        EmailBrowsers = new FakeOutlookBrowserFactory(EmailBrowser);
        EmailSender = new EmailSendingService(
            EmailStore,
            EmailSession,
            EmailBrowsers,
            Recipients,
            new OutlookProfileLock(),
            NullLogger<EmailSendingService>.Instance);

        Execution = new ExecutionViewModel(
            Gate,
            stateQuery: _provider.GetRequiredService<IBatchStateQuery>(),
            configurationStore: Store,
            workbookReader: Reader,
            fillCalculator: Calculator,
            workbookWriter: Writer,
            confirmationDialog: Dialog,
            batchService: wrapBatches is null
                ? Batches
                : wrapBatches(Batches),
            fingerprintService: _provider.GetRequiredService<IInputFingerprintService>(),
            phaseExecutionService: _provider.GetRequiredService<IPhaseExecutionService>(),
            pdfReportBuilder: Reports,
            recipientService: _provider.GetRequiredService<IBatchRecipientService>(),
            discardService: _provider.GetRequiredService<IBatchDiscardService>(),
            paths: Paths,
            emailSender: EmailSender,
            emailSettings: EmailStore,
            outlookSession: EmailSession,
            notificationReportService: notificationReport);

        WithOutputFolder = withOutputFolder;
    }

    /// <summary>Ruta del libro de la BASE.</summary>
    internal string BasePath { get; }

    /// <summary>Ruta del libro de la PLANILLA.</summary>
    internal string PlanillaPath { get; }

    /// <summary>Raíz de salida configurada; los PDF van en su subcarpeta «PDFs» (S158).</summary>
    internal string OutputFolder { get; }

    /// <summary>
    /// S158 (§2.12.2): ruta de informes configurada, donde la fase 5 escribe el Excel de notificaciones con la
    /// misma estructura del lote y fuera de la carpeta del lote.
    /// </summary>
    internal string ReportsFolder { get; }

    /// <summary>Indica si la corrida configura la ruta de informes (S158).</summary>
    internal bool WithReportsFolder { get; }

    /// <summary>S164: ruta exacta del respaldo del lote más reciente —el nombre del archivo original con el código del lote al final— dentro de la subcarpeta «Respaldo» de la raíz de salida.</summary>
    internal string BackupPath
    {
        get
        {
            using AppDbContext context = Context();
            FonPrebel.Domain.Entities.Batch batch = context.Batches.OrderBy(row => row.Id).Last();

            return BatchFolderResolver.BackupPath(
                OutputFolder,
                batch.CreatedAtUtc.ToLocalTime(),
                batch.Code,
                Path.GetFileName(PlanillaPath));
        }
    }

    /// <summary>S164: el nombre del archivo de la PLANILLA sin su extensión; con él se arma el nombre del respaldo.</summary>
    internal string OriginalPlanillaFileNameWithoutExtension => Path.GetFileNameWithoutExtension(PlanillaPath);

    /// <summary>S158 y S164: ruta exacta del informe de un lote —dentro de la subcarpeta «Reportes» de la ruta de informes configurada—.</summary>
    internal string ReportPathFor(string batchCode)
    {
        using AppDbContext context = Context();
        FonPrebel.Domain.Entities.Batch batch = context.Batches.Single(row => row.Code == batchCode);

        return Path.Combine(
            BatchFolderResolver.ReportBatchFolder(
                Path.Combine(ReportsFolder, BatchFolderResolver.ReportsFolderName),
                batch.CreatedAtUtc.ToLocalTime(),
                batch.Code),
            $"Informe de notificaciones {batch.Code}.xlsx");
    }

    /// <summary>Ruta exacta del informe del lote más reciente (S158).</summary>
    internal string ReportPath => ReportPathFor(BatchCode);

    /// <summary>
    /// S143 y S158: carpeta del lote más reciente —<c>&lt;raíz&gt;\PDFs\AAAA\MES\DÍA\CÓDIGO</c>—, la de sus PDFs.
    /// La resuelve el resolvedor del producto con la fecha de creación del lote.
    /// </summary>
    internal string BatchFolder
    {
        get
        {
            using AppDbContext context = Context();
            return BatchFolderFor(context.Batches.OrderBy(batch => batch.Id).Last());
        }
    }

    /// <summary>Carpeta del lote de un lote guardado, con su fecha de creación y su código.</summary>
    internal string BatchFolderFor(FonPrebel.Domain.Entities.Batch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        return BatchFolderResolver.BatchFolder(OutputFolder, batch.CreatedAtUtc.ToLocalTime(), batch.Code);
    }

    /// <summary>Raíz de la carpeta de descartados de la corrida: la configurada o la subcarpeta de descartados
    /// dentro de la carpeta de los PDFs (S163, estructura corregida del analista).</summary>
    internal string DiscardedRoot =>
        !string.IsNullOrWhiteSpace(DiscardedFolder)
            ? DiscardedFolder
            : BatchFolderResolver.DiscardRoot(OutputFolder, Path.Combine(Paths.Root, AppPaths.SalidaFolderName))
                ?? Path.Combine(OutputFolder, BatchFolderResolver.PdfFolderName, BatchFolderResolver.DiscardedFolderName);

    /// <summary>
    /// S143: carpeta del lote más reciente dentro de los descartados,
    /// <c>&lt;Descartados&gt;\AAAA\MES\DÍA\CÓDIGO</c>, con la fecha de creación del lote.
    /// </summary>
    internal string DiscardedBatchFolder
    {
        get
        {
            using AppDbContext context = Context();
            return BatchFolderResolver.DiscardedBatchFolder(
                DiscardedRoot,
                context.Batches.OrderBy(item => item.Id).Last().CreatedAtUtc.ToLocalTime(),
                BatchCode);
        }
    }

    /// <summary>Código del lote más reciente: el que nombra su carpeta.</summary>
    internal string BatchCode
    {
        get
        {
            using AppDbContext context = Context();
            return context.Batches.OrderBy(batch => batch.Id).Last().Code;
        }
    }

    /// <summary>Nombre del archivo del PDF según el jubilado del fixture.</summary>
    internal static string PdfFileNameFor(string cedula) => cedula switch
    {
        CompleteCedula => CompleteFullName + ".pdf",
        IncompleteCedula => "JUBILADO SIN DATOS.pdf",
        _ => "JUBILADO " + cedula + ".pdf",
    };

    /// <summary>Ruta del PDF de un jubilado dentro de la carpeta del lote.</summary>
    internal string PdfPathFor(string cedula) => Path.Combine(BatchFolder, PdfFileNameFor(cedula));

    /// <summary>Rutas de las bitácoras de la corrida.</summary>
    internal AppPaths Paths { get; }

    /// <summary>Indica si la corrida configura la carpeta de salida (§2.24.1).</summary>
    internal bool WithOutputFolder { get; }

    internal ConfigurationReadinessGate Gate { get; } = new();

    internal AppConfigurationStore Store { get; }

    internal OpenXmlWorkbookReader Reader { get; } = new();

    internal PlanillaFillCalculator Calculator { get; } = new();

    internal OpenXmlWorkbookWriter Writer { get; } = new();

    /// <summary>Generador de PDFs de la corrida: el del producto o el que la prueba haya envuelto.</summary>
    internal IPdfReportBuilder Reports { get; }

    /// <summary>Destinatarios del lote con los servicios reales: es la superficie con la que se lee la base.</summary>
    internal IBatchRecipientService Recipients { get; }

    /// <summary>Consulta del estado persistido, para preguntar por la restauración guardada.</summary>
    internal IBatchStateQuery State { get; }

    /// <summary>Ciclo de vida del lote, para reanudar o cerrar en las pruebas.</summary>
    internal IBatchService Batches { get; }

    /// <summary>Almacén real del correo activo sobre la base temporal (§2.9.3).</summary>
    internal EmailSettingsStore EmailStore { get; }

    /// <summary>Doble del motor de sesión de Outlook: responde activa por omisión.</summary>
    internal FakeOutlookSessionService EmailSession { get; }

    /// <summary>Doble del navegador que envía los correos.</summary>
    internal FakeOutlookBrowser EmailBrowser { get; } = new();

    /// <summary>Fábrica de mentira que entrega <see cref="EmailBrowser"/>.</summary>
    internal FakeOutlookBrowserFactory EmailBrowsers { get; }

    /// <summary>Servicio real de envío de la fase 4 con el navegador y la sesión doblados.</summary>
    internal EmailSendingService EmailSender { get; }

    /// <summary>
    /// Carpeta de PDFs descartados que la corrida configura (§2.28 regla 12). Nula deja el campo vacío, que es lo
    /// que usa la subcarpeta por omisión.
    /// </summary>
    internal string? DiscardedFolder { get; set; }

    /// <summary>Huella del archivo con el que la PLANILLA arranca: es contra ella que se mide la restauración.</summary>
    internal string OriginalPlanillaHash { get; }

    /// <summary>Nombre original de la PLANILLA: la restauración devuelve el archivo con este mismo nombre.</summary>
    internal string OriginalPlanillaFileName => Path.GetFileName(PlanillaPath);

    internal RunBatchConfirmation Dialog { get; } = new();

    internal ExecutionViewModel Execution { get; }

    /// <summary>Corre las fases 1, 2 y 3 como lo hace el botón INICIAR de la pantalla.</summary>
    internal async Task RunAsync()
    {
        await SeedAsync();

        Gate.Report(true);

        await Execution.StartCommand.ExecuteAsync(null);
    }

    /// <summary>Contexto nuevo: lo que se lee viene de la base, no de la memoria de la corrida.</summary>
    internal AppDbContext Context() => _database.CreateContext();

    /// <summary>Deja un correo activo guardado como lo deja la tarjeta «Correo y credenciales».</summary>
    internal async Task SetActiveEmailAsync(
        string account = "seguros.fonprebel@ejemplo.test",
        string? password = "Clave-De-Prueba-2026")
    {
        ConfigurationWriteResult result = await EmailStore.WriteAsync(account, password);

        Assert.True(result.Succeeded, "El correo de la prueba debe guardarse en la base temporal.");
    }

    /// <summary>Fija el correo de un destinatario ya registrado para los escenarios de envío.</summary>
    internal void SetRecipientEmail(string cedula, string? email)
    {
        using AppDbContext context = Context();
        FonPrebel.Domain.Entities.BatchRecipient recipient = context.BatchRecipients
            .Single(row => row.Cedula == cedula);

        recipient.Email = email;
        context.SaveChanges();
    }

    public void Dispose()
    {
        Execution.Dispose();
        _provider.Dispose();
        _database.Dispose();

        Log.CloseAndFlush();
        Log.Logger = _previousLogger;

        _files.Dispose();
        _logs.Dispose();
    }

    private async Task SeedAsync()
    {
        if (_seeded)
        {
            return;
        }

        await Store.WriteTextAsync(AppConfigurationKeys.ConsolidadoPath, BasePath);
        await Store.WriteTextAsync(AppConfigurationKeys.PlanillaPath, PlanillaPath);
        await Store.WriteTextAsync(AppConfigurationKeys.ConsolidatedSheet, BaseSheet);
        await Store.WriteTextAsync(AppConfigurationKeys.PlanillaSheet, _planillaSheet);

        if (WithOutputFolder)
        {
            await Store.WriteTextAsync(AppConfigurationKeys.OutputFolder, OutputFolder);
        }

        if (WithReportsFolder)
        {
            await Store.WriteTextAsync(AppConfigurationKeys.ReportsFolder, ReportsFolder);
        }

        if (!string.IsNullOrWhiteSpace(DiscardedFolder))
        {
            await Store.WriteTextAsync(AppConfigurationKeys.DiscardedFolder, DiscardedFolder);
        }

        _seeded = true;
    }

    /// <summary>Huella SHA-256 de un archivo: es la forma de decir «byte a byte» sin comparar contenidos a ojo.</summary>
    internal static string Hash(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    /// <summary>
    /// La BASE: la póliza del jubilado completo con sus dos cuotas. El jubilado sin datos no tiene ninguna
    /// fila acá, que es lo que deja su grupo sin tocar en la fase 2.
    /// </summary>
    private static SheetPlan BasePlan() => SheetPlan.With(
        BaseSheet,
        BaseRow(2, Policy, "1000"),
        BaseRow(3, Policy, "2000"));

    /// <summary>La PLANILLA antes de la fase 2: las cuotas y el total de la póliza están sin escribir.</summary>
    private SheetPlan PlanillaPlan()
    {
        RowPlan[] rows = _withIncompleteRetiree
            ? [
                PolicyRow(2, CompleteCedula, "JUBILADO COMPLETO", Policy),
                PolicyRow(3, CompleteCedula, "JUBILADO COMPLETO", Policy),
                ConceptRow(4, CompleteCedula, "JUBILADO COMPLETO"),
                PolicyRow(5, IncompleteCedula, "JUBILADO SIN DATOS", MissingPolicy),
            ]
            : [
                PolicyRow(2, CompleteCedula, "JUBILADO COMPLETO", Policy),
                PolicyRow(3, CompleteCedula, "JUBILADO COMPLETO", Policy),
                ConceptRow(4, CompleteCedula, "JUBILADO COMPLETO"),
            ];

        return SheetPlan.With(_planillaSheet, rows);
    }

    private static RowPlan BaseRow(uint row, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", CompleteCedula),
        CellPlan.Text("C", "JUBILADO COMPLETO"),
        CellPlan.Text("D", "PENSIÓN"),
        CellPlan.Text("E", "SURA"),
        CellPlan.Text("F", "PRIMA PÓLIZA SALUD"),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));

    private static RowPlan PolicyRow(uint row, string cedula, string nombre, string poliza) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("C", nombre),
        CellPlan.Text("D", "PENSIÓN"),
        CellPlan.Text("E", "SURA"),
        CellPlan.Text("F", "PRIMA PÓLIZA SALUD"),
        CellPlan.Text("G", poliza));

    /// <summary>Fila de concepto: no trae póliza y su total lo llena el analista, no la fase 2.</summary>
    private static RowPlan ConceptRow(uint row, string cedula, string nombre) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("C", nombre),
        CellPlan.Text("D", "PENSIÓN"),
        CellPlan.Text("E", "SURA"),
        CellPlan.Text("F", "FONDO NAVIDEÑO"),
        CellPlan.Number("H", "148703"),
        CellPlan.Number("I", "148703"));
}

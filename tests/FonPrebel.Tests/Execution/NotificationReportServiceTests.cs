using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// T67/S119 y T79: datos del informe de notificaciones y nombre/ruta del archivo. Un enviado confirmado va a
/// «Notificados»; fallidos, inciertos, pendientes y omitidos van a «No notificados» con estado y motivo. El
/// informe son esas dos tablas y nada más: el bloque de fases que alimentaba la hoja «Fases» ya no existe.
/// </summary>
public sealed class NotificationReportServiceTests
{
    private static readonly DateTime Confirmed = new(2026, 8, 15, 12, 0, 0, DateTimeKind.Local);
    private static readonly DateTime Generated = new(2026, 8, 17, 10, 45, 0, DateTimeKind.Local);

    [Fact]
    public void The_report_splits_recipients_into_notified_and_not_notified_with_their_status_and_reason()
    {
        NotificationReport report = NotificationReportData.Build(
            "2026-08-001",
            [
                Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed),
                Recipient("2", "LUIS GOMEZ", "luis@ejemplo.test", SendStatus.FALLIDO, "Outlook rechazó el envío."),
                Recipient("3", "MARIA DIAZ", "maria@ejemplo.test", SendStatus.INCIERTO, "quedó a medias."),
                Recipient("4", "PEDRO RUIZ", "pedro@ejemplo.test", SendStatus.PENDIENTE),
                Recipient("5", "SIN CORREO", null, SendStatus.PENDIENTE),
            ]);

        Assert.Equal("2026-08-001", report.BatchCode);

        NotificationReportNotifiedRow notified = Assert.Single(report.Notified);
        Assert.Equal("1", notified.Cedula);
        Assert.Equal("ANA PEREZ", notified.FullName);
        Assert.Equal("ana@ejemplo.test", notified.Email);
        Assert.Equal("15/08/2026 12:00", notified.SentAt);

        Assert.Equal(4, report.NotNotified.Count);

        NotificationReportNotNotifiedRow failed = report.NotNotified.Single(row => row.Cedula == "2");
        Assert.Equal("Fallido", failed.Estado);
        Assert.Contains("Outlook rechazó", failed.Motivo, StringComparison.Ordinal);

        NotificationReportNotNotifiedRow uncertain = report.NotNotified.Single(row => row.Cedula == "3");
        Assert.Equal("Incierto", uncertain.Estado);
        Assert.Contains("quedó a medias", uncertain.Motivo, StringComparison.Ordinal);

        NotificationReportNotNotifiedRow pending = report.NotNotified.Single(row => row.Cedula == "4");
        Assert.Equal("Pendiente", pending.Estado);
        Assert.Equal(NotificationReportData.NoReason, pending.Motivo);

        NotificationReportNotNotifiedRow omitted = report.NotNotified.Single(row => row.Cedula == "5");
        Assert.Equal("Omitido", omitted.Estado);
        Assert.Contains("correo", omitted.Motivo, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_sent_status_without_confirmation_is_not_reported_as_notified()
    {
        NotificationReport report = NotificationReportData.Build(
            "2026-08-001",
            [Recipient("1", "SIN CONFIRMACION", "ana@ejemplo.test", SendStatus.ENVIADO)]);

        Assert.Empty(report.Notified);
        NotificationReportNotNotifiedRow row = Assert.Single(report.NotNotified);

        Assert.Equal("1", row.Cedula);
        Assert.Contains("confirmación", row.Motivo, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// S143 y S158 (§2.12.2): el informe va en la <b>ruta de informes</b> configurada, con la estructura del lote
    /// —año, mes en letras y día de la fecha de creación del lote, y su código—, fuera de la carpeta del lote.
    /// </summary>
    [Fact]
    public void The_file_name_and_path_use_the_reports_folder_of_the_creation_date()
    {
        using TempDirectory folder = new();
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);
        DateTime createdAt = new(2026, 11, 22, 9, 30, 0, DateTimeKind.Local);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "LOT-048",
            2026,
            11,
            folder.Path,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)],
            createdAt));

        Assert.Equal("Informe de notificaciones LOT-048.xlsx", service.FileName("LOT-048"));
        Assert.True(result.Written);
        Assert.Equal("Informe de notificaciones LOT-048.xlsx", result.FileName);

        string expected = Path.Combine(
            folder.Path,
            "2026",
            "NOVIEMBRE",
            "22",
            "LOT-048",
            "Informe de notificaciones LOT-048.xlsx");

        Assert.Equal(expected, result.Path);
        Assert.Equal(expected, writer.Path);
        Assert.True(Directory.Exists(Path.GetDirectoryName(expected)));
        Assert.NotNull(writer.Report);
        Assert.Single(writer.Report!.Notified);
    }

    /// <summary>
    /// S143: el informe se guarda en la carpeta del día en que se creó el lote aunque se escriba en enero del año
    /// siguiente; el período que muestra sigue siendo el del lote.
    /// </summary>
    [Fact]
    public void The_report_written_in_january_stays_in_the_december_folder_of_the_batch()
    {
        using TempDirectory folder = new();
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);
        DateTime createdAt = new(2026, 12, 31, 23, 50, 0, DateTimeKind.Local);
        DateTime writtenAt = new(2027, 1, 1, 0, 15, 0, DateTimeKind.Local);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "LOT-007",
            2026,
            12,
            folder.Path,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)],
            createdAt,
            writtenAt));

        Assert.Equal(
            Path.Combine(folder.Path, "2026", "DICIEMBRE", "31", "LOT-007", "Informe de notificaciones LOT-007.xlsx"),
            result.Path);
        Assert.Equal("diciembre de 2026", result.Report.PeriodLabel);
        Assert.Equal("01/01/2027 00:15", result.Report.GeneratedAt);
    }

    /// <summary>
    /// S158 (§2.12.2): sin ruta de informes configurada el informe no se escribe y el resultado lo dice con un
    /// motivo claro: la aplicación nunca falla en silencio.
    /// </summary>
    [Fact]
    public void Without_a_reports_folder_the_report_is_returned_with_its_reason_and_no_file_is_written()
    {
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "2026-08-001",
            2026,
            8,
            ReportsFolder: null,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)],
            new DateTime(2026, 8, 15, 12, 0, 0, DateTimeKind.Local)));

        Assert.False(result.Written);
        Assert.Null(result.Path);
        Assert.Equal("Informe de notificaciones 2026-08-001.xlsx", result.FileName);
        Assert.Equal(NotificationReportService.MissingReportsFolderReason, result.Reason);
        Assert.Contains("carpeta de informes", result.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Single(result.Report.Notified);
        Assert.Equal(0, writer.Calls);

        // Nada del negocio en el motivo: se puede mostrar en pantalla y escribir en la bitácora.
        Assert.DoesNotContain("ANA PEREZ", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-08-001", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// S158: la búsqueda del informe ya escrito también usa la ruta de informes: sin ella no encuentra nada y con
    /// ella devuelve el archivo del lote cuando existe.
    /// </summary>
    [Fact]
    public void The_existing_report_is_looked_up_in_the_reports_folder_only()
    {
        using TempDirectory reports = new();
        using TempDirectory pdfs = new();
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);
        DateTime createdAt = new(2026, 11, 22, 9, 30, 0, DateTimeKind.Local);

        Assert.Null(service.FindExistingPath("LOT-048", createdAt, reportsFolder: null));

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "LOT-048",
            2026,
            11,
            reports.Path,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)],
            createdAt));

        // El escritor de la prueba no toca el disco: se deja el archivo donde el servicio lo escribió para poder
        // comprobar que la búsqueda lo encuentra en la ruta de informes.
        File.WriteAllText(result.Path!, "informe");

        Assert.Equal(result.Path, service.FindExistingPath("LOT-048", createdAt, reports.Path));

        // En la carpeta de los PDFs no hay ningún informe que encontrar.
        Assert.Null(service.FindExistingPath("LOT-048", createdAt, pdfs.Path));
    }

    [Fact]
    public void The_report_identifies_the_batch_with_its_period_and_its_generation_time()
    {
        NotificationReport report = NotificationReportData.Build(
            "2026-08-001",
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)],
            2026,
            8,
            Generated);

        Assert.Equal("2026-08-001", report.BatchCode);
        Assert.Equal("agosto de 2026", report.PeriodLabel);
        Assert.Equal("17/08/2026 10:45", report.GeneratedAt);
    }

    [Fact]
    public void The_service_passes_the_period_and_the_generation_time_to_the_report()
    {
        using TempDirectory folder = new();
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "2026-08-001",
            2026,
            8,
            folder.Path,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)],
            new DateTime(2026, 8, 15, 12, 0, 0, DateTimeKind.Local),
            GeneratedAt: Generated));

        Assert.Equal("agosto de 2026", result.Report.PeriodLabel);
        Assert.Equal("17/08/2026 10:45", result.Report.GeneratedAt);

        // T79: el informe son las dos tablas y nada más; el servicio no arma ningún bloque de fases.
        Assert.Single(result.Report.Notified);
        Assert.Empty(result.Report.NotNotified);
        Assert.Equal("17/08/2026 10:45", writer.Report!.GeneratedAt);
    }

    [Fact]
    public void The_service_passes_the_batch_duration_to_the_report()
    {
        using TempDirectory folder = new();
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "2026-08-001",
            2026,
            8,
            folder.Path,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)],
            new DateTime(2026, 8, 15, 12, 0, 0, DateTimeKind.Local),
            GeneratedAt: Generated,
            Duration: new TimeSpan(0, 4, 12)));

        Assert.Equal(new TimeSpan(0, 4, 12), result.Report.Duration);
        Assert.Equal(new TimeSpan(0, 4, 12), writer.Report!.Duration);
    }

    private static BatchRecipient Recipient(
        string cedula,
        string? fullName,
        string? email,
        SendStatus sendStatus,
        string? errorMessage = null,
        DateTime? confirmedAt = null) =>
        new()
        {
            Cedula = cedula,
            FullName = fullName,
            Email = email,
            PdfStatus = PdfStatus.GENERADO,
            SendStatus = sendStatus,
            LastErrorMessage = errorMessage,
            ConfirmedAtUtc = confirmedAt,
        };

    private sealed class RecordingWriter : INotificationReportWriter
    {
        internal int Calls { get; private set; }

        internal string? Path { get; private set; }

        internal NotificationReport? Report { get; private set; }

        public void Write(string path, NotificationReport report)
        {
            Calls++;
            Path = path;
            Report = report;
        }
    }
}

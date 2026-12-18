using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// T67/S119: datos del informe de notificaciones y nombre/ruta del archivo. Un enviado confirmado va a
/// «Notificados»; fallidos, inciertos, pendientes y omitidos van a «No notificados» con estado y motivo.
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

    [Fact]
    public void The_file_name_and_path_use_the_batch_folder_in_the_configured_output_folder()
    {
        using TempDirectory folder = new();
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "2026-08-001",
            2026,
            8,
            folder.Path,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)]));

        Assert.Equal("Informe de notificaciones 2026-08-001.xlsx", service.FileName("2026-08-001"));
        Assert.True(result.Written);
        Assert.Equal("Informe de notificaciones 2026-08-001.xlsx", result.FileName);

        string expected = Path.Combine(
            folder.Path,
            "2026",
            "08",
            "2026-08-001",
            "Informe de notificaciones 2026-08-001.xlsx");

        Assert.Equal(expected, result.Path);
        Assert.Equal(expected, writer.Path);
        Assert.True(Directory.Exists(Path.GetDirectoryName(expected)));
        Assert.NotNull(writer.Report);
        Assert.Single(writer.Report!.Notified);
    }

    [Fact]
    public void Without_an_output_folder_the_report_is_returned_but_no_file_is_written()
    {
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "2026-08-001",
            2026,
            8,
            OutputFolder: null,
            [Recipient("1", "ANA PEREZ", "ana@ejemplo.test", SendStatus.ENVIADO, confirmedAt: Confirmed)]));

        Assert.False(result.Written);
        Assert.Null(result.Path);
        Assert.Equal("Informe de notificaciones 2026-08-001.xlsx", result.FileName);
        Assert.Single(result.Report.Notified);
        Assert.Equal(0, writer.Calls);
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
        Assert.Empty(report.Phases);
    }

    [Fact]
    public void The_report_builds_the_five_phases_with_their_status_and_the_reason_of_the_omitted_one()
    {
        NotificationReport report = NotificationReportData.Build(
            "2026-08-001",
            [],
            2026,
            8,
            Generated,
            [
                new NotificationReportPhaseSource(1, PhaseStatus.COMPLETADA),
                new NotificationReportPhaseSource(2, PhaseStatus.COMPLETADA),
                new NotificationReportPhaseSource(
                    3,
                    PhaseStatus.CANCELADA,
                    Omitted: true,
                    Reason: "Omitida: no hay carpeta de salida configurada en Configuración."),
                new NotificationReportPhaseSource(4, PhaseStatus.FALLIDA, Reason: "Outlook rechazó al destinatario"),
            ]);

        Assert.Equal(5, report.Phases.Count);

        NotificationReportPhaseRow reading = report.Phases[0];
        Assert.Equal(1, reading.Number);
        Assert.Equal("Lectura", reading.Name);
        Assert.Equal("Completada", reading.Status);
        Assert.Equal(string.Empty, reading.Reason);

        NotificationReportPhaseRow pdfs = report.Phases[2];
        Assert.Equal("PDFs", pdfs.Name);
        Assert.Equal("Omitida", pdfs.Status);
        Assert.Equal("No hay carpeta de salida configurada en Configuración.", pdfs.Reason);

        // S132: la fase fallida dice su motivo aunque no se haya omitido.
        NotificationReportPhaseRow emails = report.Phases[3];
        Assert.Equal("Correos", emails.Name);
        Assert.Equal("Fallida", emails.Status);
        Assert.Equal("Outlook rechazó al destinatario", emails.Reason);

        NotificationReportPhaseRow last = report.Phases[4];
        Assert.Equal("Informe", last.Name);
        Assert.Equal("Pendiente", last.Status);
        Assert.Equal(string.Empty, last.Reason);
    }

    [Fact]
    public void An_omitted_phase_without_a_known_reason_is_reported_as_omitted_with_a_dash()
    {
        IReadOnlyList<NotificationReportPhaseRow> phases = NotificationReportData.BuildPhases(
            [new NotificationReportPhaseSource(3, PhaseStatus.CANCELADA, Omitted: true)]);

        NotificationReportPhaseRow pdfs = phases.Single(row => row.Number == 3);

        Assert.Equal("Omitida", pdfs.Status);
        Assert.Equal(NotificationReportData.NoReason, pdfs.Reason);
    }

    /// <summary>
    /// S132(5): la fase que falló toma su motivo del detalle persistido —el mensaje del último error y, si no
    /// quedó, su código— y una fase que no dejó ninguno se lee con el guion del informe.
    /// </summary>
    [Fact]
    public void S132_a_failed_phase_takes_its_motive_from_the_persisted_detail_or_a_dash()
    {
        NotificationReport report = NotificationReportData.Build(
            "2026-08-001",
            [],
            2026,
            8,
            Generated,
            NotificationReportData.PhaseSources(
            [
                new PhaseSnapshot(1, PhaseStatus.COMPLETADA, 5, 5),
                new PhaseSnapshot(
                    2,
                    PhaseStatus.FALLIDA,
                    0,
                    127,
                    LastErrorCode: "COLUMNAS",
                    LastErrorMessage: "Faltan columnas obligatorias en la PLANILLA."),
                new PhaseSnapshot(3, PhaseStatus.FALLIDA, 0, 5, LastErrorCode: "CARPETA"),
                new PhaseSnapshot(4, PhaseStatus.CANCELADA, 0, 61),
                new PhaseSnapshot(5, PhaseStatus.PENDIENTE, 0, null),
            ]));

        NotificationReportPhaseRow completing = report.Phases[1];
        Assert.Equal("Fallida", completing.Status);
        Assert.Equal("Faltan columnas obligatorias en la PLANILLA.", completing.Reason);

        NotificationReportPhaseRow pdfs = report.Phases[2];
        Assert.Equal("Fallida", pdfs.Status);
        Assert.Equal("CARPETA", pdfs.Reason);

        NotificationReportPhaseRow emails = report.Phases[3];
        Assert.Equal("Cancelada", emails.Status);
        Assert.Equal(NotificationReportData.NoReason, emails.Reason);

        Assert.Equal(string.Empty, report.Phases[0].Reason);
        Assert.Equal(string.Empty, report.Phases[4].Reason);
    }

    [Fact]
    public void The_phase_sources_take_the_persisted_status_and_mark_the_omitted_ones_with_their_reason()
    {
        IReadOnlyList<NotificationReportPhaseSource> sources = NotificationReportData.PhaseSources(
            [
                new PhaseSnapshot(1, PhaseStatus.COMPLETADA, 5, 5),
                new PhaseSnapshot(2, PhaseStatus.COMPLETADA, 8, 8),
                new PhaseSnapshot(3, PhaseStatus.CANCELADA, 0, null),
                new PhaseSnapshot(4, PhaseStatus.COMPLETADA, 1, 1),
            ],
            new Dictionary<int, string> { [3] = "Omitida: la PLANILLA no trae jubilados." });

        Assert.Equal(5, sources.Count);
        Assert.False(sources[0].Omitted);
        Assert.Equal(PhaseStatus.COMPLETADA, sources[0].Status);

        Assert.True(sources[2].Omitted);
        Assert.Equal("Omitida: la PLANILLA no trae jubilados.", sources[2].Reason);

        Assert.Equal(PhaseStatus.PENDIENTE, sources[4].Status);
        Assert.False(sources[4].Omitted);
    }

    [Fact]
    public void The_service_passes_the_phases_and_the_generation_time_to_the_report()
    {
        using TempDirectory folder = new();
        RecordingWriter writer = new();
        NotificationReportService service = new(writer);

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            "2026-08-001",
            2026,
            8,
            folder.Path,
            [],
            [
                new NotificationReportPhaseSource(1, PhaseStatus.COMPLETADA),
                new NotificationReportPhaseSource(2, PhaseStatus.COMPLETADA),
                new NotificationReportPhaseSource(
                    3,
                    PhaseStatus.CANCELADA,
                    Omitted: true,
                    Reason: "Omitida: no hay carpeta de salida configurada en Configuración."),
                new NotificationReportPhaseSource(4, PhaseStatus.COMPLETADA),
                new NotificationReportPhaseSource(5, PhaseStatus.COMPLETADA),
            ],
            Generated));

        Assert.Equal("agosto de 2026", result.Report.PeriodLabel);
        Assert.Equal("17/08/2026 10:45", result.Report.GeneratedAt);

        NotificationReportPhaseRow pdfs = result.Report.Phases.Single(row => row.Number == 3);
        Assert.Equal("Omitida", pdfs.Status);
        Assert.Equal("No hay carpeta de salida configurada en Configuración.", pdfs.Reason);
        Assert.Equal(5, writer.Report!.Phases.Count);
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

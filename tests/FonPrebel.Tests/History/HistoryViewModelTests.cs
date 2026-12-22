using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.Navigation;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Tests.Batches;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S85 (§2.31): la pantalla del Historial. Una fila por lote con la fecha, el estado con el mismo texto y
/// color que el resto de la aplicación, los correos y los PDFs; la búsqueda filtra por código de lote o por
/// el correo de alguna persona; cada fila se expande y se colapsa por su cuenta y arranca colapsada.
/// </summary>
public sealed class HistoryViewModelTests
{
    [Fact]
    public void The_section_is_named_historial_y_reportes_in_the_catalog_and_in_the_header()
    {
        SectionDefinition section = Assert.Single(
            SectionCatalog.Sections,
            item => item.Key == "history");

        Assert.Equal("Historial y reportes", section.Title);
        Assert.True(section.IsEnabled);

        StubHistoryQuery query = new(() => []);

        using HistoryViewModel viewModel = new(query);

        // S121: la clave de navegación no cambia; lo que cambia es el nombre visible de la sección.
        Assert.Equal("history", viewModel.SectionKey);
        Assert.Equal("Historial y reportes", viewModel.Title);
        Assert.Equal(section.Title, viewModel.Title);
        Assert.Contains("informe", viewModel.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Each_row_shows_the_code_date_status_emails_and_pdfs_of_its_batch()
    {
        DateTime date = new(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        StubHistoryQuery query = new(() =>
        [
            Entry(
                7,
                "FP-2026-11-003",
                BatchStatus.CANCELADO_POR_ANALISTA,
                2026,
                11,
                date,
                pdfGenerated: 3,
                totalRecipients: 4,
                emails: Emails(sent: 1, pending: 2, sending: 1, failed: 3, uncertain: 1)),
        ]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.Equal("FP-2026-11-003", row.Code);
        Assert.Equal(ExecutionLabels.Date(date), row.DateText);
        Assert.Equal("Cancelado por el analista", row.StatusText);
        Assert.Equal(ExecutionLabels.BatchStatusColor(BatchStatus.CANCELADO_POR_ANALISTA), row.StatusColor);
        Assert.Equal("Noviembre de 2026", row.PeriodText);
        Assert.Equal("1 enviado · 2 pendientes · 3 fallidos · 1 incierto · 1 en envío", row.EmailsText);
        Assert.Equal("3 de 4 PDFs", row.PdfsText);

        Assert.Contains("FP-2026-11-003", row.SummaryText, StringComparison.Ordinal);
        Assert.Contains("Noviembre de 2026", row.SummaryText, StringComparison.Ordinal);
        Assert.Contains("Cancelado por el analista", row.SummaryText, StringComparison.Ordinal);
        Assert.Contains(row.EmailsText, row.SummaryText, StringComparison.Ordinal);
        Assert.Contains(row.PdfsText, row.SummaryText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Zero_sends_and_pdfs_are_shown_as_real_zeros()
    {
        StubHistoryQuery query = new(() => [Entry(1, "FP-2026-11-001")]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.Equal("Completado", row.StatusText);
        Assert.Equal(ExecutionLabels.BatchStatusColor(BatchStatus.COMPLETADO), row.StatusColor);
        Assert.Equal("0 enviados · 0 pendientes", row.EmailsText);
        Assert.Equal("0 de 0 PDFs", row.PdfsText);
    }

    [Fact]
    public async Task The_people_of_the_batch_keep_the_app_labels_their_color_and_their_reason()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(
                1,
                "FP-2026-11-001",
                recipients:
                [
                    new BatchHistoryRecipient("8123456", "Ana María", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
                    new BatchHistoryRecipient("8123457", "Luis Gómez", "luis@ejemplo.test", PdfStatus.GENERADO, SendStatus.FALLIDO, "No se pudo agregar la copia (CC) en Outlook."),
                    new BatchHistoryRecipient("8123458", "Marta Ruiz", "marta@ejemplo.test", PdfStatus.GENERADO, SendStatus.INCIERTO, "Sin confirmación del envío."),
                    new BatchHistoryRecipient("8123459", "Pedro Díaz", "pedro@ejemplo.test", PdfStatus.DESCARTADO, SendStatus.PENDIENTE, null),
                ]),
        ]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);
        row.IsExpanded = true;
        await WaitUntilAsync(() => row.Recipients.Count == 4);

        IReadOnlyList<HistoryRecipientRow> people = row.Recipients;

        Assert.Equal(4, people.Count);

        Assert.Equal("Ana María", people[0].DisplayName);
        Assert.Equal("8123456", people[0].Cedula);
        Assert.Equal("ana@ejemplo.test", people[0].Email);
        Assert.Equal("Pendiente", people[0].StatusLabel);
        Assert.Equal(ExecutionLabels.PendingColor, people[0].StatusColor);
        Assert.False(people[0].HasReason);

        Assert.Equal("Fallido", people[1].StatusLabel);
        Assert.Equal(ExecutionLabels.FailedColor, people[1].StatusColor);
        Assert.Equal("No se pudo agregar la copia (CC) en Outlook.", people[1].Reason);
        Assert.True(people[1].HasReason);

        Assert.Equal("Incierto", people[2].StatusLabel);
        Assert.Equal(ExecutionLabels.WaitingColor, people[2].StatusColor);
        Assert.Equal("Sin confirmación del envío.", people[2].Reason);

        Assert.Equal("Descartado", people[3].StatusLabel);
        Assert.Equal(ExecutionLabels.CancelledColor, people[3].StatusColor);
        Assert.Equal("El PDF se descartó: no se envía.", people[3].Reason);
    }

    [Fact]
    public async Task The_search_filters_by_batch_code_or_by_the_email_of_any_person()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(
                2,
                "FP-2026-11-002",
                recipients:
                [
                    new BatchHistoryRecipient("8123456", "Ana María", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.ENVIADO, null),
                ]),
            Entry(
                1,
                "FP-2026-10-001",
                recipients:
                [
                    new BatchHistoryRecipient("7000001", "Carlos Ruiz", "carlos@otro.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
                ]),
        ]);

        using HistoryViewModel viewModel = new(query);
        viewModel.SearchDebounce = TimeSpan.FromMilliseconds(20);
        await RefreshAsync(viewModel);

        Assert.Equal(2, viewModel.Batches.Count);

        viewModel.SearchText = "2026-11";

        await WaitUntilAsync(() => Codes(viewModel).SequenceEqual(new[] { "FP-2026-11-002" }));

        viewModel.SearchText = "OTRO.test";

        await WaitUntilAsync(() => Codes(viewModel).SequenceEqual(new[] { "FP-2026-10-001" }));

        viewModel.SearchText = "ana@EJEMPLO";

        await WaitUntilAsync(() => Codes(viewModel).SequenceEqual(new[] { "FP-2026-11-002" }));

        viewModel.SearchText = "   ";

        await WaitUntilAsync(() => viewModel.Batches.Count == 2);

        viewModel.SearchText = "no-existe";

        await WaitUntilAsync(() => viewModel.HasNoResults);

        Assert.Empty(viewModel.Batches);
        Assert.True(viewModel.HasNoResults);
        Assert.False(viewModel.IsEmpty);
        Assert.False(viewModel.HasVisibleBatches);
        Assert.Contains("Ningún lote coincide", viewModel.NoResultsText, StringComparison.Ordinal);

        viewModel.SearchText = string.Empty;

        await WaitUntilAsync(() => viewModel.Batches.Count == 2);
        Assert.False(viewModel.HasNoResults);
        Assert.True(viewModel.HasVisibleBatches);
    }

    [Fact]
    public async Task Rows_start_collapsed_and_each_one_expands_and_collapses_on_its_own()
    {
        StubHistoryQuery query = new(() => [Entry(2, "FP-2026-11-002"), Entry(1, "FP-2026-10-001")]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        Assert.All(viewModel.Batches, row => Assert.False(row.IsExpanded));

        viewModel.Batches[0].IsExpanded = true;

        Assert.True(viewModel.Batches[0].IsExpanded);
        Assert.False(viewModel.Batches[1].IsExpanded);

        viewModel.Batches[1].IsExpanded = true;
        viewModel.Batches[0].IsExpanded = false;

        Assert.False(viewModel.Batches[0].IsExpanded);
        Assert.True(viewModel.Batches[1].IsExpanded);
    }

    [Fact]
    public async Task Without_batches_the_original_empty_state_is_shown_and_no_results_state_stays_hidden()
    {
        StubHistoryQuery query = new(() => []);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        Assert.True(viewModel.IsEmpty);
        Assert.False(viewModel.HasNoResults);
        Assert.False(viewModel.HasVisibleBatches);
        Assert.Empty(viewModel.Batches);
    }

    [Fact]
    public async Task Opening_the_section_again_brings_the_batches_created_since_the_last_read()
    {
        using BatchTestContext context = new();
        BatchCreated first = await context.CreateAsync(2026, 11);

        using HistoryViewModel viewModel = new(context.History);
        await WaitUntilIdleAsync(viewModel);

        Assert.Equal(new[] { first.Code }, Codes(viewModel));

        BatchCreated second = await context.CreateAsync(2026, 12);

        viewModel.Activate();
        await WaitUntilIdleAsync(viewModel);

        Assert.Equal(new[] { second.Code, first.Code }, Codes(viewModel));
    }

    /// <summary>S130: «Cancelar lote» se ofrece en toda fila no terminal y se oculta en las terminales.</summary>
    [Theory]
    [InlineData(BatchStatus.LISTO, true)]
    [InlineData(BatchStatus.LISTO_PARA_REANUDAR, true)]
    [InlineData(BatchStatus.EJECUTANDO, true)]
    [InlineData(BatchStatus.PAUSADO_POR_INCONSISTENCIA, true)]
    [InlineData(BatchStatus.VALIDANDO_RECUPERACION, true)]
    [InlineData(BatchStatus.COMPLETADO, false)]
    [InlineData(BatchStatus.CANCELADO, false)]
    [InlineData(BatchStatus.CANCELADO_POR_ANALISTA, false)]
    [InlineData(BatchStatus.TERMINADO_POR_ANALISTA, false)]
    public async Task S130_the_cancel_action_is_offered_only_for_non_terminal_batches(
        BatchStatus status,
        bool expected)
    {
        StubHistoryQuery query = new(() => [Entry(7, "FP-2026-11-003", status)]);

        using HistoryViewModel viewModel = new(query, confirmation: new RecordingConfirmationDialog());
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.Equal(status, row.Status);
        Assert.Equal(expected, row.CanCancel);
        Assert.Equal("Cancelar lote", row.CancelActionText);
    }

    /// <summary>S130: cancelar un lote LISTO desde el Historial lo cierra sin mover archivos y refresca la fila.</summary>
    [Fact]
    public async Task S130_cancelling_a_listo_batch_from_history_closes_it_without_touching_files_and_refreshes()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync(2026, 11);
        string planilla = context.WriteFile("PLANILLA.xlsx", "planilla escrita");
        string pdfFolder = Path.Combine(context.Files.Path, "2026", "11", created.Code);
        Directory.CreateDirectory(pdfFolder);
        string pdf = Path.Combine(pdfFolder, "8123456.pdf");
        File.WriteAllText(pdf, "pdf cifrado");

        Assert.Equal(BatchStatus.LISTO, (await context.State.GetActiveBatchAsync())!.Status);

        RecordingConfirmationDialog confirmation = new() { Answer = true };

        using HistoryViewModel viewModel = new(
            context.History,
            configuration: new StubConfigurationStore(),
            notificationReport: new StubNotificationReportService(),
            folderOpener: new RecordingFolderOpener(),
            recipients: context.Recipients,
            stateQuery: context.State,
            batches: context.Batches,
            liveRuns: new StubLiveRunRegistry(),
            confirmation: confirmation);

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.True(row.CanCancel);

        await row.CancelBatchCommand!.ExecuteAsync(null);

        BatchStateSnapshot snapshot = (await context.State.GetBatchAsync(created.BatchId))!;

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, snapshot.Status);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, snapshot.LastExecution!.Status);
        Assert.NotNull(snapshot.LastExecution.FinishedAtUtc);
        Assert.Equal("planilla escrita", await File.ReadAllTextAsync(planilla));
        Assert.Equal("pdf cifrado", await File.ReadAllTextAsync(pdf));
        Assert.Contains(
            "CANCELADO_POR_ANALISTA",
            Assert.Single(confirmation.Acknowledged).Message,
            StringComparison.Ordinal);

        HistoryBatchRow refreshed = Assert.Single(viewModel.Batches);

        Assert.False(refreshed.CanCancel);
        Assert.Equal("Cancelado por el analista", refreshed.StatusText);

        // S130: eliminado el lote LISTO, el arranque siguiente ya no tiene lote activo que cargar.
        Assert.Null(await context.State.GetActiveBatchAsync());
    }

    /// <summary>
    /// S139 (T85): el refresco automático reutiliza la fila del lote y la fila de la persona —misma instancia— y
    /// actualiza en el sitio los valores que cambiaron; la fila que no cambió no emite ningún cambio, así que la
    /// colección visible no se rehace y la selección y el foco sobreviven. S147 (T94): la lectura de personas de
    /// cada vuelta se retiene hasta que la prueba cambió la base, de modo que la página de esa vuelta se lee
    /// antes del cambio y las personas después —el orden que volvía intermitente esta prueba— y se espera a que
    /// la fila y su persona cuenten lo mismo, en vez de dar por bueno el primer ciclo.
    /// </summary>
    [Fact]
    public async Task S139_an_automatic_refresh_reuses_the_batch_and_person_rows_and_updates_their_values()
    {
        BatchHistoryEntry[] data =
        [
            Entry(
                8,
                "FP-2026-11-008",
                BatchStatus.COMPLETADO,
                pdfGenerated: 1,
                totalRecipients: 1,
                emails: Emails(sent: 1),
                recipients:
                [
                    new BatchHistoryRecipient("8111111", "Luis Gómez", "luis@ejemplo.test", PdfStatus.GENERADO, SendStatus.ENVIADO, null, null, 12_400),
                ]),
            Entry(
                7,
                "FP-2026-11-007",
                BatchStatus.LISTO,
                pdfGenerated: 0,
                totalRecipients: 1,
                emails: Emails(pending: 1),
                recipients:
                [
                    new BatchHistoryRecipient("8123456", "Ana María", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
                ]),
        ];
        StubHistoryQuery query = new(() => data);
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await RefreshAsync(viewModel);

        HistoryBatchRow stableRow = viewModel.Batches.Single(row => row.BatchId == 8);
        HistoryBatchRow changingRow = viewModel.Batches.Single(row => row.BatchId == 7);
        stableRow.IsExpanded = true;
        changingRow.IsExpanded = true;
        HistoryRecipientRow stablePerson = Assert.Single(stableRow.Recipients);
        HistoryRecipientRow changingPerson = Assert.Single(changingRow.Recipients);

        List<string?> stableChanges = new();
        RecordPropertyChanges(stableRow, stableChanges);
        RecordPropertyChanges(stablePerson, stableChanges);
        List<NotifyCollectionChangedAction> batchListChanges = new();
        RecordCollectionChanges(viewModel.Batches, batchListChanges);

        // S147: la consulta de personas de cada vuelta queda retenida hasta que la prueba cambie la base. Cuando
        // el refresco entra aquí ya leyó la página —con el lote 7 todavía en LISTO—, así que la página de esta
        // vuelta es anterior al cambio y sus personas posteriores: el estado mezclado que se veía en la suite.
        TaskCompletionSource<bool> recipientsEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseRecipients = new(TaskCreationOptions.RunContinuationsAsynchronously);
        query.RecipientHandler = async (batchId, _) =>
        {
            recipientsEntered.TrySetResult(true);
            await releaseRecipients.Task.ConfigureAwait(false);
            return data.Single(item => item.BatchId == batchId).Recipients;
        };

        viewModel.Activate();

        await recipientsEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // La base cambia para el lote 7: su persona pasó a ENVIANDO con el cronómetro corriendo.
        data[1] = data[1] with
        {
            Status = BatchStatus.EJECUTANDO,
            PdfGeneratedCount = 1,
            Emails = Emails(sending: 1),
            Recipients =
            [
                new BatchHistoryRecipient(
                    "8123456",
                    "Ana María",
                    "ana@ejemplo.test",
                    PdfStatus.GENERADO,
                    SendStatus.ENVIANDO,
                    null,
                    DateTime.UtcNow.AddSeconds(-5.0),
                    null),
            ],
        };

        releaseRecipients.TrySetResult(true);

        // S147: se espera a que la fila y su persona se pongan de acuerdo. La vuelta que trajo la página de
        // antes del cambio deja el estado viejo en la fila, y la siguiente lo corrige; lo que no puede pasar es
        // que la prueba dé por bueno ese estado mezclado.
        await WaitUntilAsync(
            () => changingRow.StatusText == ExecutionLabels.BatchStatusLabel(BatchStatus.EJECUTANDO)
                && changingRow.Recipients[0].StatusLabel == "Enviando",
            timeoutMilliseconds: 3000);

        Assert.Same(changingRow, viewModel.Batches.Single(row => row.BatchId == 7));
        Assert.Same(changingPerson, changingRow.Recipients[0]);
        Assert.Same(stableRow, viewModel.Batches.Single(row => row.BatchId == 8));
        Assert.Same(stablePerson, stableRow.Recipients[0]);

        // La fila que cambió se actualizó en el sitio: estado, PDFs, correos y el cronómetro vivo de la persona.
        Assert.Equal(ExecutionLabels.BatchStatusLabel(BatchStatus.EJECUTANDO), changingRow.StatusText);
        Assert.Equal(ExecutionLabels.BatchStatusColor(BatchStatus.EJECUTANDO), changingRow.StatusColor);
        Assert.Equal("1 de 1 PDFs", changingRow.PdfsText);
        Assert.Contains("1 en envío", changingRow.EmailsText, StringComparison.Ordinal);
        Assert.Contains(changingRow.PdfsText, changingRow.SummaryText, StringComparison.Ordinal);
        Assert.Equal("Enviando", changingPerson.StatusLabel);
        Assert.EndsWith(" s", changingPerson.DurationText, StringComparison.Ordinal);

        // La fila del lote 8 no cambió: mismas instancias, ni un PropertyChanged y ninguna sacudida de la lista.
        Assert.Empty(stableChanges);
        Assert.Empty(batchListChanges);

        viewModel.Deactivate();
    }

    /// <summary>
    /// S147 (T94): el refresco lee la página y las personas en dos consultas de momentos distintos, así que una
    /// vuelta puede traer la página anterior al cambio y las personas posteriores: la fila conserva el estado
    /// viejo mientras sus personas ya muestran el nuevo. La vuelta siguiente —que ya lee una página a la altura
    /// de sus personas— deja la fila de acuerdo sin rehacerla, y la persona sigue siendo la misma instancia.
    /// </summary>
    [Fact]
    public async Task S147_a_refresh_whose_page_is_older_than_its_recipients_converges_on_the_next_refresh()
    {
        BatchHistoryEntry oldEntry = Entry(
            7,
            "FP-2026-11-007",
            BatchStatus.LISTO,
            pdfGenerated: 0,
            totalRecipients: 1,
            emails: Emails(pending: 1),
            recipients:
            [
                new BatchHistoryRecipient("8123456", "Ana María", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
            ]);
        BatchHistoryEntry newEntry = oldEntry with
        {
            Status = BatchStatus.EJECUTANDO,
            PdfGeneratedCount = 1,
            Emails = Emails(sending: 1),
            Recipients =
            [
                new BatchHistoryRecipient(
                    "8123456",
                    "Ana María",
                    "ana@ejemplo.test",
                    PdfStatus.GENERADO,
                    SendStatus.ENVIANDO,
                    null,
                    DateTime.UtcNow.AddSeconds(-5.0),
                    null),
            ],
        };
        BatchHistoryEntry[] data = [oldEntry];
        StubHistoryQuery query = new(() => data);
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromHours(1);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);
        row.IsExpanded = true;
        HistoryRecipientRow person = Assert.Single(row.Recipients);

        Assert.Equal("Pendiente", person.StatusLabel);

        // La base cambia; la página de esta vuelta es todavía la de antes del cambio, como cuando la consulta
        // de la página adelanta a la de personas.
        query.PageHandler = (_, _) => new BatchHistoryPage([oldEntry], 1, 1, BatchHistoryPage.DefaultPageSize);
        data[0] = newEntry;

        await RefreshAsync(viewModel);

        Assert.Same(row, Assert.Single(viewModel.Batches));
        Assert.Same(person, row.Recipients[0]);
        Assert.Equal("Enviando", person.StatusLabel);
        Assert.Equal(ExecutionLabels.BatchStatusLabel(BatchStatus.LISTO), row.StatusText);

        // La vuelta siguiente ya lee la página nueva: la fila alcanza a sus personas sin cambiar de instancia.
        query.PageHandler = null;

        await RefreshAsync(viewModel);

        Assert.Same(row, Assert.Single(viewModel.Batches));
        Assert.Same(person, row.Recipients[0]);
        Assert.Equal(ExecutionLabels.BatchStatusLabel(BatchStatus.EJECUTANDO), row.StatusText);
        Assert.Equal(ExecutionLabels.BatchStatusColor(BatchStatus.EJECUTANDO), row.StatusColor);
        Assert.Equal("1 de 1 PDFs", row.PdfsText);
        Assert.Contains("1 en envío", row.EmailsText, StringComparison.Ordinal);
        Assert.Equal("Enviando", person.StatusLabel);
    }

    /// <summary>
    /// S139 (T85): si el valor de una celda no cambió, el refresco no emite PropertyChanged para ella; así el
    /// TextBox de la celda no se vuelve a escribir y la selección de texto y el foco sobreviven al refresco.
    /// </summary>
    [Fact]
    public async Task S139_a_refresh_without_changes_emits_no_PropertyChanged_for_the_rows_or_their_people()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(
                7,
                "FP-2026-11-007",
                BatchStatus.LISTO,
                pdfGenerated: 1,
                totalRecipients: 1,
                emails: Emails(pending: 1),
                recipients:
                [
                    new BatchHistoryRecipient("8123456", "Ana María", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.FALLIDO, "No se pudo agregar la copia (CC) en Outlook.", null, 12_400),
                ]),
        ]);
        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);
        row.IsExpanded = true;
        HistoryRecipientRow person = Assert.Single(row.Recipients);

        List<string?> rowChanges = new();
        List<string?> personChanges = new();
        RecordPropertyChanges(row, rowChanges);
        RecordPropertyChanges(person, personChanges);
        List<NotifyCollectionChangedAction> batchListChanges = new();
        RecordCollectionChanges(viewModel.Batches, batchListChanges);

        await RefreshAsync(viewModel);

        Assert.Same(row, Assert.Single(viewModel.Batches));
        Assert.Same(person, row.Recipients[0]);
        Assert.Empty(rowChanges);
        Assert.Empty(personChanges);
        Assert.Empty(batchListChanges);
        Assert.Equal("Fallido", person.StatusLabel);
        Assert.Equal("12.4 s", person.DurationText);
        Assert.Equal("No se pudo agregar la copia (CC) en Outlook.", person.Reason);
    }

    private static string[] Codes(HistoryViewModel viewModel) =>
        viewModel.Batches.Select(row => row.Code).ToArray();

    /// <summary>Anota cada PropertyChanged que emita el objeto; se recibe como object para no exigir la interfaz.</summary>
    private static void RecordPropertyChanges(object target, List<string?> sink)
    {
        if (target is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged += (_, args) => sink.Add(args.PropertyName);
        }
    }

    /// <summary>Anota cada cambio de la colección enlazada a la vista.</summary>
    private static void RecordCollectionChanges(object collection, List<NotifyCollectionChangedAction> sink)
    {
        if (collection is INotifyCollectionChanged notifier)
        {
            notifier.CollectionChanged += (_, args) => sink.Add(args.Action);
        }
    }
}

/// <summary>Almacén de configuración de mentira: sólo guarda los textos que la prueba le carga.</summary>
internal sealed class StubConfigurationStore : IAppConfigurationStore
{
    internal Dictionary<string, string?> Text { get; } = new(StringComparer.Ordinal);

    internal List<string> Reads { get; } = new();

    public Task<ConfigurationReadResult<string>> ReadTextAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        Reads.Add(key);
        Text.TryGetValue(key, out string? value);

        return Task.FromResult(ConfigurationReadResult<string>.Ok(value));
    }

    public Task<ConfigurationIntResult> ReadIntAsync(string key, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ConfigurationBoolResult> ReadBoolAsync(string key, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ConfigurationDurationResult> ReadDurationAsync(
        string key,
        ConfigurationTimeUnit unit,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ConfigurationWriteResult> WriteTextAsync(
        string key,
        string? value,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ConfigurationWriteResult> WriteIntAsync(
        string key,
        int? value,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ConfigurationWriteResult> WriteBoolAsync(
        string key,
        bool? value,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ConfigurationWriteResult> WriteDurationAsync(
        string key,
        TimeSpan? value,
        ConfigurationTimeUnit unit,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ConfigurationWriteResult> EnsureDefaultsAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

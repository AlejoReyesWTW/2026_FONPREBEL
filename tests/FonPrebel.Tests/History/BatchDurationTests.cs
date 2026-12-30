using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Batches;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S182 (T130): el tiempo general de la corrida y la duración por lote. La duración sale del inicio y del fin
/// guardados de la última ejecución del lote, se formatea como hh:mm:ss y, si el lote viejo no tiene fin, se
/// muestra «—» sin inventar nada.
/// </summary>
public sealed class BatchDurationTests
{
    private static readonly DateTime Start = new(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_duration_comes_from_start_and_end_and_formats_as_hours_minutes_and_seconds()
    {
        TimeSpan? duration = ElapsedTimeText.Between(Start, Start.AddMinutes(4).AddSeconds(12));

        Assert.Equal(TimeSpan.FromMinutes(4).Add(TimeSpan.FromSeconds(12)), duration);
        Assert.Equal("00:04:12", ElapsedTimeText.Format(duration));
        Assert.Equal("00:00:00", ElapsedTimeText.Format(TimeSpan.Zero));
        Assert.Equal("01:02:03", ElapsedTimeText.Format(new TimeSpan(1, 2, 3)));
    }

    [Fact]
    public void Without_an_end_or_with_an_incoherent_end_the_duration_is_absent_and_shown_as_a_dash()
    {
        Assert.Null(ElapsedTimeText.Between(Start, null));
        Assert.Null(ElapsedTimeText.Between(null, Start));
        Assert.Null(ElapsedTimeText.Between(Start, Start.AddSeconds(-1)));
        Assert.Equal("—", ElapsedTimeText.Format(null));
    }

    [Fact]
    public void The_history_row_shows_its_batch_duration_and_a_dash_for_an_old_batch_without_end()
    {
        BatchHistoryEntry finished = EntryWithDuration(TimeSpan.FromMinutes(4).Add(TimeSpan.FromSeconds(12)));
        BatchHistoryEntry old = EntryWithDuration(null);

        Assert.Equal("00:04:12", new HistoryBatchRow(finished).DurationText);
        Assert.Equal("—", new HistoryBatchRow(old).DurationText);
    }

    [Fact]
    public async Task The_history_query_computes_the_duration_of_the_last_execution_and_leaves_it_null_without_finish()
    {
        using BatchTestContext context = new();
        BatchCreated finished = await context.CreateAsync(2026, 11);
        BatchCreated open = await context.CreateAsync(2026, 10);

        using (AppDbContext db = context.Database.CreateContext())
        {
            BatchExecution finishedExecution = await db.BatchExecutions
                .SingleAsync(execution => execution.BatchId == finished.BatchId);
            finishedExecution.StartedAtUtc = Start;
            finishedExecution.FinishedAtUtc = Start.AddMinutes(4).AddSeconds(12);

            BatchExecution openExecution = await db.BatchExecutions
                .SingleAsync(execution => execution.BatchId == open.BatchId);
            openExecution.StartedAtUtc = Start;
            openExecution.FinishedAtUtc = null;

            await db.SaveChangesAsync();
        }

        IReadOnlyList<BatchHistoryEntry> entries = await context.History.ListBatchesAsync();
        BatchHistoryPage page = await context.History.QueryPageAsync(1);

        foreach (BatchHistoryEntry entry in new[]
                 {
                     entries.Single(item => item.BatchId == finished.BatchId),
                     page.Entries.Single(item => item.BatchId == finished.BatchId),
                 })
        {
            Assert.Equal(TimeSpan.FromMinutes(4).Add(TimeSpan.FromSeconds(12)), entry.Duration);
        }

        foreach (BatchHistoryEntry entry in new[]
                 {
                     entries.Single(item => item.BatchId == open.BatchId),
                     page.Entries.Single(item => item.BatchId == open.BatchId),
                 })
        {
            Assert.Null(entry.Duration);
        }
    }

    [Fact]
    public async Task The_history_view_shows_the_duration_column_of_each_batch()
    {
        BatchHistoryEntry finished = EntryWithDuration(TimeSpan.FromMinutes(4).Add(TimeSpan.FromSeconds(12)));
        BatchHistoryEntry old = EntryWithDuration(null);
        StubHistoryQuery query = new(() => [finished, old]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Assert.Contains(VisualTreeSearch.Find<TextBlock>(view), text => text.Text == "Duración");
            Assert.Contains(
                VisualTreeSearch.Find<TextBox>(view),
                box => BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path
                    == nameof(HistoryBatchRow.DurationText)
                    && box.Text == "00:04:12");
            Assert.Contains(
                VisualTreeSearch.Find<TextBox>(view),
                box => BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path
                    == nameof(HistoryBatchRow.DurationText)
                    && box.Text == "—");
        });
    }

    private static BatchHistoryEntry EntryWithDuration(TimeSpan? duration) =>
        new(
            1,
            "LOT-001",
            Start,
            BatchStatus.COMPLETADO,
            2026,
            11,
            0,
            0,
            Emails(),
            [],
            duration);
}

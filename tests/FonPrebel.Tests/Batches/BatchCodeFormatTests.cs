using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FonPrebel.Tests.Batches;

/// <summary>
/// S143: el código del lote es <c>LOT-</c> más el número consecutivo de tres dígitos —<c>LOT-048</c>—, sin año
/// ni mes; el número es único entre todos los lotes guardados y continúa desde el mayor ya usado, también cuando
/// el lote anterior tiene el formato viejo (<c>2026-11-045</c>).
/// </summary>
public sealed class BatchCodeFormatTests
{
    [Fact]
    public async Task Two_batches_in_a_row_get_consecutive_numbers_with_the_lot_prefix()
    {
        using BatchTestContext context = new();

        BatchCreated first = await context.CreateAsync(2026, 11);
        BatchCreated second = await context.CreateAsync(2026, 11);

        Assert.Equal("LOT-001", first.Code);
        Assert.Equal("LOT-002", second.Code);
    }

    [Fact]
    public async Task The_number_does_not_restart_when_the_month_changes()
    {
        using BatchTestContext context = new();

        BatchCreated november = await context.CreateAsync(2026, 11);
        BatchCreated december = await context.CreateAsync(2026, 12);
        BatchCreated january = await context.CreateAsync(2027, 1);

        Assert.Equal("LOT-001", november.Code);
        Assert.Equal("LOT-002", december.Code);
        Assert.Equal("LOT-003", january.Code);
    }

    [Fact]
    public async Task The_code_has_no_year_and_no_month()
    {
        using BatchTestContext context = new();

        BatchCreated created = await context.CreateAsync(2026, 12);

        Assert.Equal("LOT-001", created.Code);
        Assert.DoesNotContain("2026", created.Code, StringComparison.Ordinal);
        Assert.DoesNotContain("12", created.Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_number_has_three_digits_with_leading_zeros()
    {
        using BatchTestContext context = new();

        await StoreLegacyBatchAsync(context, "LOT-006", 2026, 11);

        BatchCreated created = await context.CreateAsync(2026, 11);

        Assert.Equal("LOT-007", created.Code);
        Assert.Equal(BatchCodeGenerator.SequenceWidth, created.Code.Length - BatchCodeGenerator.Prefix.Length);
    }

    [Fact]
    public async Task The_number_continues_after_a_batch_with_the_old_format()
    {
        using BatchTestContext context = new();

        await StoreLegacyBatchAsync(context, "2026-11-045", 2026, 11);

        BatchCreated created = await context.CreateAsync(2026, 11);

        Assert.Equal("LOT-046", created.Code);
    }

    /// <summary>
    /// La unicidad es absoluta: el número nuevo es mayor que cualquier número ya usado, también cuando el mayor
    /// está en un código viejo de otro periodo o en un código que no tiene el formato del periodo.
    /// </summary>
    [Fact]
    public async Task The_number_continues_from_the_highest_used_even_across_old_formats_and_periods()
    {
        using BatchTestContext context = new();

        await StoreLegacyBatchAsync(context, "2026-10-012", 2026, 10);
        await StoreLegacyBatchAsync(context, "2026-12-047", 2026, 12);
        await StoreLegacyBatchAsync(context, "2026-NOV-040", 2026, 11);

        BatchCreated created = await context.CreateAsync(2027, 1);

        Assert.Equal("LOT-048", created.Code);
    }

    [Fact]
    public async Task Two_batches_never_share_a_code()
    {
        using BatchTestContext context = new();

        BatchCreated[] created =
        [
            await context.CreateAsync(2026, 11),
            await context.CreateAsync(2026, 11),
            await context.CreateAsync(2026, 12),
            await context.CreateAsync(2027, 2),
        ];

        Assert.Equal(created.Length, created.Select(batch => batch.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(["LOT-001", "LOT-002", "LOT-003", "LOT-004"], created.Select(batch => batch.Code));
    }

    [Fact]
    public async Task The_code_is_stored_in_the_database_as_it_is_shown()
    {
        using BatchTestContext context = new();

        BatchCreated created = await context.CreateAsync(2026, 11);

        using AppDbContext database = context.Database.CreateContext();
        Batch stored = await database.Batches.SingleAsync();

        Assert.Equal(created.Code, stored.Code);
        Assert.Equal("LOT-001", stored.Code);
    }

    [Fact]
    public void The_generator_formats_the_code_in_one_place()
    {
        BatchCodeGenerator generator = new();

        Assert.Equal("LOT-001", generator.Generate(1));
        Assert.Equal("LOT-048", generator.Generate(48));
        Assert.Equal("LOT-1234", generator.Generate(1234));
    }

    [Fact]
    public void The_generator_rejects_a_sequence_below_one()
    {
        BatchCodeGenerator generator = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate(-3));
    }

    [Fact]
    public void The_generator_reads_the_number_of_its_own_codes_and_of_the_old_format()
    {
        BatchCodeGenerator generator = new();

        Assert.True(generator.TryReadSequence("LOT-048", out int fromNew));
        Assert.Equal(48, fromNew);

        Assert.True(generator.TryReadSequence("2026-11-045", out int fromOld));
        Assert.Equal(45, fromOld);

        Assert.True(generator.TryReadSequence("2026-NOV-040", out int fromOldLetters));
        Assert.Equal(40, fromOldLetters);

        Assert.False(generator.TryReadSequence("otro-formato", out _));
        Assert.False(generator.TryReadSequence("LOT-", out _));
        Assert.False(generator.TryReadSequence(string.Empty, out _));
        Assert.False(generator.TryReadSequence(null!, out _));
    }

    private static async Task StoreLegacyBatchAsync(
        BatchTestContext context,
        string code,
        int periodYear,
        int periodMonth)
    {
        using AppDbContext database = context.Database.CreateContext();

        database.Batches.Add(new Batch
        {
            Code = code,
            PeriodYear = periodYear,
            PeriodMonth = periodMonth,
            Status = FonPrebel.Domain.Enums.BatchStatus.COMPLETADO,
            CreatedAtUtc = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc),
            CreatedBy = "analista",
        });

        await database.SaveChangesAsync();
    }
}

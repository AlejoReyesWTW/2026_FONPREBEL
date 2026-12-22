using System.IO;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S12, §2.28 regla 12 y S143: la carpeta de PDFs descartados. Vacía significa una subcarpeta <c>Descartados</c>
/// dentro de la carpeta de salida y, si tampoco hay carpeta de salida, dentro de la carpeta local de la aplicación.
/// Nunca se dejan los descartados mezclados con los válidos. La estructura de cada lote —año, mes en letras, día y
/// código— la calcula <see cref="BatchFolderResolver"/>, igual que la de salida.
/// </summary>
public sealed class DiscardedFolderPolicyTests
{
    /// <summary>Con el campo vacío y carpeta de salida configurada, los descartados van dentro de la de salida.</summary>
    [Fact]
    public void An_empty_field_uses_the_default_subfolder_inside_the_output_folder()
    {
        string output = Path.Combine(Path.GetTempPath(), "salida");

        string resolved = DiscardedFolderPolicy.Resolve(null, output, Path.GetTempPath());

        Assert.Equal(Path.Combine(output, DiscardedFolderPolicy.DefaultFolderName), resolved);
    }

    /// <summary>Con el campo vacío y sin carpeta de salida, el último lugar es la carpeta local de la aplicación.</summary>
    [Fact]
    public void An_empty_field_without_output_folder_uses_the_local_application_folder()
    {
        string local = Path.Combine(Path.GetTempPath(), "FonPrebel");

        string resolved = DiscardedFolderPolicy.Resolve("   ", outputFolder: null, local);

        Assert.Equal(Path.Combine(local, DiscardedFolderPolicy.DefaultFolderName), resolved);
    }

    /// <summary>Con un valor configurado se usa ese valor, sin subcarpetas agregadas.</summary>
    [Fact]
    public void A_configured_folder_wins_over_the_default()
    {
        string configured = Path.Combine(Path.GetTempPath(), "descartados");

        string resolved = DiscardedFolderPolicy.Resolve(
            $"  {configured}  ",
            Path.Combine(Path.GetTempPath(), "salida"),
            Path.Combine(Path.GetTempPath(), "FonPrebel"));

        Assert.Equal(configured, resolved);
    }

    /// <summary>
    /// S143 (§2.28 r9): los descartados de un lote van en <c>&lt;Descartados&gt;\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>,
    /// la misma estructura que la salida, con el mes en letras y el día sin ceros de la fecha de creación del lote.
    /// </summary>
    [Fact]
    public void The_discarded_batch_folder_is_year_month_in_letters_day_and_code()
    {
        string root = Path.Combine(Path.GetTempPath(), "descartados");

        Assert.Equal(
            Path.Combine(root, "2026", "NOVIEMBRE", "22", "LOT-048"),
            BatchFolderResolver.DiscardedBatchFolder(root, new DateTime(2026, 11, 22, 9, 30, 0), "LOT-048"));
        Assert.Equal(
            Path.Combine(root, "2026", "ENERO", "7", "LOT-002"),
            BatchFolderResolver.DiscardedBatchFolder(root, new DateTime(2026, 1, 7, 0, 5, 0), "LOT-002"));
    }

    /// <summary>
    /// §2.28 r9: la carpeta del día ya no se enumera con <c> (1)</c>, <c> (2)</c>… Cada lote tiene su código y su
    /// día, así que dos descartes distintos caen en carpetas distintas y el mismo lote cae siempre en la suya.
    /// </summary>
    [Fact]
    public void Two_discarded_batches_have_their_own_folder_without_enumerating_the_day()
    {
        string root = Path.Combine(Path.GetTempPath(), "descartados");
        DateTime created = new(2026, 11, 22, 9, 30, 0);

        string first = BatchFolderResolver.DiscardedBatchFolder(root, created, "LOT-048");
        string second = BatchFolderResolver.DiscardedBatchFolder(root, created, "LOT-049");
        string again = BatchFolderResolver.DiscardedBatchFolder(root, created, "LOT-048");

        Assert.NotEqual(first, second);
        Assert.Equal(first, again);
        Assert.DoesNotContain("(1)", first, StringComparison.Ordinal);
        Assert.DoesNotContain("(2)", second, StringComparison.Ordinal);
    }
}

using System.IO;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S12 y §2.28 regla 12: la carpeta de PDFs descartados. Vacía significa una subcarpeta <c>Descartados</c> dentro
/// de la carpeta de salida y, si tampoco hay carpeta de salida, dentro de la carpeta local de la aplicación. Nunca
/// se dejan los descartados mezclados con los válidos.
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

    /// <summary>§2.28 reglas 9 y 15: los descartados van en dos carpetas, año y mes en dos dígitos.</summary>
    [Fact]
    public void The_period_folder_is_year_then_two_digit_month()
    {
        string root = Path.Combine(Path.GetTempPath(), "descartados");

        Assert.Equal(
            Path.Combine(root, "2026", "12"),
            DiscardedFolderPolicy.PeriodFolder(root, 2026, 12));
        Assert.Equal(
            Path.Combine(root, "2026", "08"),
            DiscardedFolderPolicy.PeriodFolder(root, 2026, 8));
    }

    /// <summary>S112: los PDFs descartados van en la subcarpeta del código del lote dentro del período.</summary>
    [Fact]
    public void The_batch_subfolder_lives_inside_the_period_folder()
    {
        string period = Path.Combine(Path.GetTempPath(), "descartados", "2026", "12");

        Assert.Equal(
            Path.Combine(period, "2026-12-043"),
            DiscardedFolderPolicy.BatchFolder(period, "2026-12-043"));
    }

    /// <summary>Sin una carpeta previa del mes, el descarte usa la del año y el mes.</summary>
    [Fact]
    public void The_first_discard_of_a_month_uses_the_month_folder()
    {
        using TempDirectory temp = new();
        string root = Path.Combine(temp.Path, "descartados");

        Assert.Equal(Path.Combine(root, "2026", "12"), DiscardedFolderPolicy.NextPeriodFolder(root, 2026, 12));
    }

    /// <summary>
    /// §2.28 regla 9: si la carpeta del mes ya existe se usa la siguiente enumerada, empezando por <c>(1)</c>.
    /// </summary>
    [Fact]
    public void An_existing_month_folder_is_enumerated_starting_at_one()
    {
        using TempDirectory temp = new();
        string root = Path.Combine(temp.Path, "descartados");
        string month = Path.Combine(root, "2026", "12");

        Directory.CreateDirectory(month);

        Assert.Equal(month + " (1)", DiscardedFolderPolicy.NextPeriodFolder(root, 2026, 12));

        Directory.CreateDirectory(month + " (1)");

        Assert.Equal(month + " (2)", DiscardedFolderPolicy.NextPeriodFolder(root, 2026, 12));
    }
}

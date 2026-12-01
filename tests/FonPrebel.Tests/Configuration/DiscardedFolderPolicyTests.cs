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

    /// <summary>§2.28 regla 9: los descartados de un lote van en la subcarpeta de su código, no sueltos.</summary>
    [Fact]
    public void The_batch_folder_is_a_subfolder_named_with_the_batch_code()
    {
        string root = Path.Combine(Path.GetTempPath(), "descartados");

        Assert.Equal(Path.Combine(root, "2026-12-001"), DiscardedFolderPolicy.BatchFolder(root, "2026-12-001"));
    }
}

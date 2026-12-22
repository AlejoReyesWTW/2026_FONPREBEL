using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S163 (spec 0.59, limpieza del árbol confirmado por el analista): la política de la carpeta suelta de
/// descartados quedó obsoleta —los descartados se resuelven ahora en <see cref="BatchFolderResolver"/>,
/// <c>&lt;raíz&gt;\PDFs\Descartados\…</c>— y la tarjeta ya no describe una carpeta «Descartados» al lado de «PDFs».
/// </summary>
public sealed class OutputCardLegacyFolderTests
{
    /// <summary>S163: el tipo de la carpeta suelta de descartados ya no existe en la aplicación.</summary>
    [Fact]
    public void The_loose_discarded_folder_policy_type_no_longer_exists()
    {
        Type[] types = typeof(BatchFolderResolver).Assembly.GetTypes();

        Assert.DoesNotContain(types, type => type.Name == "DiscardedFolderPolicy");
    }

    /// <summary>S163: la ayuda del campo de descartados apunta <b>dentro</b> de la carpeta de los PDFs, no al lado.</summary>
    [Fact]
    public async Task The_discarded_folder_hint_points_inside_the_pdfs_folder_and_not_next_to_it()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string hint = context.Settings.Output.Discarded.Hint;

        Assert.Contains("dentro de la carpeta de los PDFs", hint, StringComparison.Ordinal);
        Assert.DoesNotContain("dentro de la carpeta de salida", hint, StringComparison.Ordinal);
    }
}

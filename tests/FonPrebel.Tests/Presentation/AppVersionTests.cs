using FonPrebel.Presentation.Navigation;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S141: la versión que se ve en el pie del menú lateral sale del ensamblado de la aplicación, no de una
/// constante escrita a mano; por eso se compara contra la versión real y no contra un número fijo.
/// </summary>
public sealed class AppVersionTests
{
    [Fact]
    public void The_version_comes_from_the_application_assembly()
    {
        Version? version = typeof(SectionCatalog).Assembly.GetName().Version;

        Assert.NotNull(version);

        string expected = version!.Revision > 0
            ? $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}"
            : $"{version.Major}.{version.Minor}.{version.Build}";

        Assert.Equal(expected, AppVersion.Current);
        Assert.Equal($"Fon Prebel {expected}", AppVersion.Label);
    }

    [Fact]
    public void The_version_drops_a_zero_revision_and_keeps_a_real_one()
    {
        Assert.Equal("0.2.0", AppVersion.Format(new Version(0, 2, 0, 0)));
        Assert.Equal("1.0.0", AppVersion.Format(new Version(1, 0, 0)));
        Assert.Equal("1.2.3.4", AppVersion.Format(new Version(1, 2, 3, 4)));
        Assert.Equal("0.0.0", AppVersion.Format(null));
    }
}

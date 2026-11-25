using FonPrebel.Application.Validation;
using Xunit;

namespace FonPrebel.Tests.Excel;

public sealed class ExcelColumnNormalizationTests
{
    [Theory]
    [InlineData("TOTAL MENSUAL PÓLIZA", "TOTAL MENSUAL POLIZA")]
    [InlineData("# PÓLIZA", "# POLIZA")]
    [InlineData("COMPAÑÍA", "COMPANIA")]
    [InlineData("CORREO ELECTRONICO", "CORREO ELECTRÓNICO")]
    public void El_encabezado_del_archivo_encuentra_el_requerido(string delArchivo, string requerido)
    {
        ExcelColumnResolution resolucion = ExcelColumnMap.Resolve([delArchivo], [requerido]);

        Assert.Equal(ExcelColumnMap.Normalize(delArchivo), ExcelColumnMap.Normalize(requerido));
        Assert.True(resolucion.IsComplete, $"no resolvio: '{ExcelColumnMap.Normalize(delArchivo)}' vs '{ExcelColumnMap.Normalize(requerido)}'");
    }
}

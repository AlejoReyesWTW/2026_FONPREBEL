using System.Globalization;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Importes del informe de la corrida (S54): pesos colombianos, con dos decimales y separador de miles, como
/// los lee un analista —«48.699,20» y no «48699.203000000001»—. Es sólo presentación: el valor que se compara
/// y el que se escribe en la PLANILLA no pasan por acá.
/// </summary>
/// <remarks>
/// La cultura del informe se decide en este único lugar: la de Colombia, con punto de miles y coma decimal.
/// </remarks>
internal static class MoneyText
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>
    /// Un número de celda tal como se muestra: dos decimales y separador de miles. Si el texto de la celda no
    /// es un número —una nota, un rótulo— se devuelve sin tocar, sin inventar un importe que el libro no tiene.
    /// </summary>
    internal static string Format(string value)
    {
        if (!decimal.TryParse(
                value,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal amount))
        {
            return value;
        }

        return amount.ToString("N2", Spanish);
    }

    /// <summary>Cifra con separador de miles, para los conteos del informe («1.234 filas»).</summary>
    internal static string Count(int value) => value.ToString("N0", Spanish);
}

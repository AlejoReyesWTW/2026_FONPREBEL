using System.Globalization;
using System.Text;

namespace FonPrebel.Application.Services;

/// <summary>
/// Lectura de importes escritos en una celda de Excel (tarea A73). Un solo lugar decide qué texto es un
/// número y cuánto vale, para que la comparación entre la BASE y la PLANILLA no dependa de cómo lo escribió
/// el analista ni de la cultura configurada en el equipo.
/// </summary>
/// <remarks>
/// <para>
/// El caso real que originó esta clase: la BASE trae importes escritos como texto en formato colombiano
/// —«48.699,20»— y la comparación invariante anterior los leía como «no es un número» y dejaba la fila sin
/// completar.
/// </para>
/// <para>
/// La lectura es una cadena explícita de formatos, en este orden, y el primero que encaja gana:
/// <list type="number">
/// <item><b>Número tal como lo guarda Excel</b> (punto decimal, sin separador de miles). Es el texto de una
/// celda numérica real y por eso va primero: «1.234» es mil doscientos treinta y cuatro con fracción, no
/// mil doscientos treinta y cuatro.</item>
/// <item><b>Formato colombiano</b> (punto de miles, coma decimal): «48.699,20», «1.234.567,89».</item>
/// <item><b>Formato con coma de miles y punto decimal</b>: «1,234.56».</item>
/// </list>
/// La cultura del equipo no se consulta nunca: el mismo texto da el mismo número en cualquier máquina.
/// </para>
/// <para>
/// Una celda cuyo texto empieza con <c>=</c> es una fórmula guardada como texto —el caso real de la fila
/// 212 de AGOSTO 2026, con <c>'=27711*2'</c>— y no se interpreta ni se evalúa: se detecta con
/// <see cref="IsTextFormula"/> para informarla.
/// </para>
/// </remarks>
public static class AmountText
{
    /// <summary>
    /// Tolerancia de la comparación de importes: una millonésima de peso. El resultado en caché de una
    /// fórmula lo calculó Excel en coma flotante de doble precisión y compararlo exacto contra una suma
    /// decimal marca diferencias en la decimoquinta cifra que no existen como diferencia de dinero.
    /// </summary>
    public const decimal Tolerance = 0.000001m;

    /// <summary>Indica si la celda contiene una fórmula guardada como texto, que no se evalúa nunca.</summary>
    public static bool IsTextFormula(string? value) =>
        value is not null && value.TrimStart().StartsWith('=');

    /// <summary>
    /// Interpreta el texto como importe. Devuelve <c>false</c> cuando el texto no es un número —una nota, un
    /// rótulo, una fórmula guardada como texto— sin inventar un valor.
    /// </summary>
    public static bool TryParse(string? value, out decimal amount)
    {
        amount = 0m;

        string digits = NumberCharacters(value);

        if (digits.Length == 0)
        {
            return false;
        }

        foreach (AmountFormat format in Chain)
        {
            if (TryParseWith(digits, format, out amount))
            {
                return true;
            }
        }

        amount = 0m;

        return false;
    }

    /// <summary>
    /// El texto del importe como número decimal tal como lo guarda Excel (punto decimal, sin separador de
    /// miles). Es lo que se escribe en la celda: el texto «48.699,20» dentro de una celda numérica estaría
    /// corrupto. Cuando el texto no es un número se devuelve intacto, sin inventar un valor.
    /// </summary>
    public static string Canonical(string? value) =>
        TryParse(value, out decimal amount)
            ? amount.ToString(CultureInfo.InvariantCulture)
            : value ?? string.Empty;

    /// <summary>
    /// Dos textos representan el mismo importe, dentro de la tolerancia. Cuando alguno no es un número se
    /// comparan tal cual: una diferencia de texto sigue siendo una diferencia que el analista tiene que ver.
    /// </summary>
    public static bool SameAmount(string? left, string? right) =>
        TryParse(left, out decimal a) && TryParse(right, out decimal b)
            ? Math.Abs(a - b) <= Tolerance
            : string.Equals(left, right, StringComparison.Ordinal);

    /// <summary>
    /// Los formatos que se prueban, en orden. El primero es el número tal como lo guarda Excel —punto decimal y
    /// sin separador de miles—, porque así se lee una celda numérica real; después el formato colombiano y por
    /// último el de coma de miles con punto decimal.
    /// </summary>
    private static readonly AmountFormat[] Chain =
    [
        new('.', '\0'),
        new(',', '.'),
        new('.', ','),
    ];

    /// <summary>Separadores de un formato: el decimal y el de miles (<c>'\0'</c> cuando no admite miles).</summary>
    private readonly record struct AmountFormat(char DecimalSeparator, char GroupSeparator);

    /// <summary>
    /// Se queda sólo con los caracteres de un número: dígitos, signo, punto y coma. El símbolo de peso y los
    /// espacios —también el de miles— se descartan; cualquier otro carácter hace que el texto no sea un importe,
    /// en vez de recortarlo hasta que parezca uno: «=27711*2» no vale doscientos setenta y siete mil.
    /// </summary>
    private static string NumberCharacters(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        StringBuilder digits = new(value.Length);

        foreach (char character in value)
        {
            if (char.IsAsciiDigit(character) || character is '+' or '-' or '.' or ',')
            {
                digits.Append(character);
                continue;
            }

            if (char.IsWhiteSpace(character) || character == '$')
            {
                continue;
            }

            return string.Empty;
        }

        return digits.ToString();
    }

    /// <summary>Interpreta el texto con un formato concreto, validando la forma de los grupos de miles.</summary>
    private static bool TryParseWith(string digits, AmountFormat format, out decimal amount)
    {
        amount = 0m;

        string body = digits;
        bool negative = false;

        if (body.StartsWith('-'))
        {
            negative = true;
            body = body[1..];
        }
        else if (body.StartsWith('+'))
        {
            body = body[1..];
        }

        if (body.Length == 0)
        {
            return false;
        }

        int separator = body.LastIndexOf(format.DecimalSeparator);
        string integerPart = body;
        string fractionPart = string.Empty;

        if (separator >= 0)
        {
            // Un segundo separador decimal hace que el texto no sea un número en este formato.
            if (body.IndexOf(format.DecimalSeparator) != separator)
            {
                return false;
            }

            integerPart = body[..separator];
            fractionPart = body[(separator + 1)..];

            if (fractionPart.Length == 0)
            {
                return false;
            }
        }

        if (!ReadInteger(integerPart, format.GroupSeparator, out string integerDigits))
        {
            return false;
        }

        string normalized = (negative ? "-" : string.Empty) +
                            integerDigits +
                            (fractionPart.Length > 0 ? "." + fractionPart : string.Empty);

        return decimal.TryParse(
            normalized,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out amount);
    }

    /// <summary>
    /// Lee la parte entera con su separador de miles. El separador de miles sólo se acepta si arma grupos de
    /// tres cifras después del primero: es lo que distingue «48.699,20» —cuarenta y ocho mil— de
    /// «48699.20», que es otra cosa.
    /// </summary>
    private static bool ReadInteger(string text, char groupSeparator, out string digits)
    {
        digits = text;

        if (text.Length == 0)
        {
            return false;
        }

        if (groupSeparator == '\0')
        {
            if (!text.All(char.IsAsciiDigit))
            {
                return false;
            }

            digits = text;

            return true;
        }

        string[] groups = text.Split(groupSeparator);
        string joined = string.Concat(groups);

        if (joined.Length == 0 || !joined.All(char.IsAsciiDigit))
        {
            return false;
        }

        if (groups.Length > 1)
        {
            if (groups[0].Length is 0 or > 3)
            {
                return false;
            }

            for (int index = 1; index < groups.Length; index++)
            {
                if (groups[index].Length != 3)
                {
                    return false;
                }
            }
        }

        digits = joined;

        return true;
    }
}

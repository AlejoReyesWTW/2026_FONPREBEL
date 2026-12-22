using System.Globalization;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// S143: identificador del lote —<c>LOT-048</c>—: el prefijo <see cref="Prefix"/> y el número consecutivo de tres
/// dígitos, sin año ni mes. El formato se arma <b>sólo acá</b>: cambiar el prefijo (por ejemplo a <c>LOTE-</c>) es
/// cambiar <see cref="Prefix"/>.
/// </summary>
public sealed class BatchCodeGenerator : IBatchCodeGenerator
{
    /// <summary>Prefijo del identificador del lote (S143: «LOT-048»).</summary>
    public const string Prefix = "LOT-";

    /// <summary>Ancho del número consecutivo: tres dígitos con ceros a la izquierda.</summary>
    public const int SequenceWidth = 3;

    /// <inheritdoc />
    public string Generate(int sequence)
    {
        if (sequence < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sequence),
                "La secuencia del lote empieza en 1.");
        }

        return string.Concat(
            Prefix,
            sequence.ToString("D" + SequenceWidth.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    public bool TryReadSequence(string code, out int sequence)
    {
        sequence = 0;

        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        // Sólo interesan los dígitos del final: el número consecutivo es lo último del código, tenga delante el
        // prefijo nuevo o el año y el mes de los lotes anteriores.
        string trimmed = code.Trim();
        int start = trimmed.Length;

        while (start > 0 && char.IsAsciiDigit(trimmed[start - 1]))
        {
            start--;
        }

        string tail = trimmed[start..];

        if (tail.Length == 0)
        {
            return false;
        }

        return int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out sequence);
    }
}

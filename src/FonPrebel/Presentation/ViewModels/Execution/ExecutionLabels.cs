using System.Globalization;
using System.Windows.Media;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Rótulos visibles de la pantalla Ejecución (ficha V1, §2.18): nombres de fase, etiquetas legibles de los
/// estados persistidos y colores de estado. Es el único lugar que traduce un estado del diseño a texto en
/// español: la vista no compone rótulos por su cuenta.
/// </summary>
/// <remarks>
/// Los nombres de fase son los del §3 del spec (fase 1 a fase 5). Los estados de <see cref="PhaseStatus"/> y
/// <see cref="BatchStatus"/> conservan su nombre en el dominio porque son literales del diseño; acá se
/// muestran con una etiqueta legible y se conserva el literal como texto alternativo en la vista.
/// </remarks>
internal static class ExecutionLabels
{
    /// <summary>Etiqueta de una fase cuando todavía no hay ninguna ejecución de la que leer su estado.</summary>
    internal const string NoBatchStatus = "Sin lote";

    /// <summary>
    /// §2.24 (0.25): etiqueta de una fase que la corrida no ejecutó y cerró por omisión. No es «Completada» —nadie
    /// hizo ese trabajo— ni «Pendiente» —no quedó esperando—.
    /// </summary>
    internal const string OmittedPhaseLabel = "Omitida";

    /// <summary>El literal de la fase omitida, que se conserva como texto alternativo en la vista.</summary>
    internal const string OmittedPhaseName = "OMITIDA";

    /// <summary>
    /// A92: lo que la tarjeta del detalle dice cuando la fase se cortó a la mitad y el estado guardado no registró
    /// cuáles pasos alcanzaron a cerrarse. No dice 0 %, porque eso afirmaría que no se hizo nada y no se sabe.
    /// </summary>
    internal const string InterruptedStepDetail =
        "Esta fase quedó a medias: el detalle de sus pasos no se guardó. No se puede saber cuáles alcanzaron a cerrarse.";

    /// <summary>§2.25.5: el estado de una fila de la tarjeta del detalle, en palabras.</summary>
    internal static string StepStateLabel(PhaseStepState state) => state switch
    {
        PhaseStepState.Closed => "Cerrado",
        PhaseStepState.InProgress => "En curso",
        PhaseStepState.Failed => "Fallido",
        PhaseStepState.Omitted => "Omitido",
        _ => "Pendiente",
    };

    /// <summary>Color de una fase pendiente: el punto va vacío, con el borde gris.</summary>
    internal const string PendingColor = "#8A8A8A";

    /// <summary>Color de una fase que está trabajando.</summary>
    internal const string RunningColor = "#0F6CBD";

    /// <summary>Color de una fase que espera la confirmación del analista.</summary>
    internal const string WaitingColor = "#9D5D00";

    /// <summary>Color de una fase completada.</summary>
    internal const string CompletedColor = "#107C10";

    /// <summary>Color de una fase fallida.</summary>
    internal const string FailedColor = "#C42B1C";

    /// <summary>El mismo color de error de la aplicación, listo para dibujar: §2.25.6 lo reserva al rojo de la fase en problemas.</summary>
    internal static Color FailedRingColor => (Color)ColorConverter.ConvertFromString(FailedColor)!;

    /// <summary>Color de una fase cancelada.</summary>
    internal const string CancelledColor = "#6B6B6B";

    private static readonly string[] PhaseNames =
    {
        "Consolidación",
        "Cruce y completado",
        "Generación de PDFs",
        "Envío por correo",
        "Informe de notificaciones",
    };

    /// <summary>
    /// §2.25.6: la rampa del anillo, gris → rojo vino → rojo → naranja → ámbar → verde claro → verde oscuro.
    /// <b>La muestra aprobada por el analista es el criterio de aceptación de estos colores</b>: si un valor
    /// de acá y la muestra no coinciden, gana la muestra y esta tabla se corrige, no al revés.
    /// </summary>
    private static readonly (double Stop, Color Color)[] ProgressRamp =
    [
        (0.0, Color.FromRgb(0xD9, 0xD9, 0xD9)),
        (0.1, Color.FromRgb(0xA6, 0x1E, 0x24)),
        (0.2, Color.FromRgb(0xC1, 0x27, 0x2D)),
        (0.3, Color.FromRgb(0xD1, 0x46, 0x2B)),
        (0.4, Color.FromRgb(0xE8, 0x7A, 0x30)),
        (0.5, Color.FromRgb(0xEF, 0xC2, 0x4E)),
        (0.6, Color.FromRgb(0xC7, 0xD6, 0x4B)),
        (0.7, Color.FromRgb(0x8F, 0xC6, 0x3F)),
        (0.8, Color.FromRgb(0x45, 0xA6, 0x49)),
        (0.9, Color.FromRgb(0x1C, 0x7A, 0x3D)),
        (1.0, Color.FromRgb(0x0E, 0x5A, 0x32)),
    ];

    /// <summary>§2.25.6: el ámbar de la muestra con el que se marcan las partes cerradas por omisión.</summary>
    internal static Color OmittedRingColor => ProgressRamp[5].Color;

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>Nombre de la fase, en el orden del §3 del spec.</summary>
    internal static string PhaseName(int phase) =>
        phase >= 1 && phase <= PhaseNames.Length ? PhaseNames[phase - 1] : $"Fase {phase}";

    /// <summary>Etiqueta legible del estado de una fase.</summary>
    internal static string PhaseStatusLabel(PhaseStatus status) => status switch
    {
        PhaseStatus.PENDIENTE => "Pendiente",
        PhaseStatus.EN_EJECUCION => "En ejecución",
        PhaseStatus.ESPERANDO_CONFIRMACION => "Esperando confirmación",
        PhaseStatus.COMPLETADA => "Completada",
        PhaseStatus.FALLIDA => "Fallida",
        PhaseStatus.CANCELADA => "Cancelada",
        _ => status.ToString(),
    };

    /// <summary>Etiqueta legible del estado del lote y de la ejecución (Anexo F.3).</summary>
    internal static string BatchStatusLabel(BatchStatus status) => status switch
    {
        BatchStatus.LISTO => "Listo",
        BatchStatus.EJECUTANDO => "En ejecución",
        BatchStatus.PAUSADO_POR_INCONSISTENCIA => "Pausado por inconsistencia",
        BatchStatus.VALIDANDO_RECUPERACION => "Validando recuperación",
        BatchStatus.LISTO_PARA_REANUDAR => "Listo para reanudar",
        BatchStatus.COMPLETADO => "Completado",
        BatchStatus.CANCELADO => "Cancelado",
        BatchStatus.CANCELADO_POR_ANALISTA => "Cancelado por el analista",
        BatchStatus.TERMINADO_POR_ANALISTA => "Terminado por el analista",
        _ => status.ToString(),
    };

    /// <summary>Color del estado de una fase: el mismo que usa su punto.</summary>
    internal static string PhaseStatusColor(PhaseStatus status) => status switch
    {
        PhaseStatus.EN_EJECUCION => RunningColor,
        PhaseStatus.ESPERANDO_CONFIRMACION => WaitingColor,
        PhaseStatus.COMPLETADA => CompletedColor,
        PhaseStatus.FALLIDA => FailedColor,
        PhaseStatus.CANCELADA => CancelledColor,
        _ => PendingColor,
    };

    /// <summary>Color del estado del lote. Un lote en curso y uno terminado se leen distinto.</summary>
    internal static string BatchStatusColor(BatchStatus status) => status switch
    {
        BatchStatus.EJECUTANDO => RunningColor,
        BatchStatus.VALIDANDO_RECUPERACION => RunningColor,
        BatchStatus.PAUSADO_POR_INCONSISTENCIA => WaitingColor,
        BatchStatus.LISTO_PARA_REANUDAR => WaitingColor,
        BatchStatus.COMPLETADO => CompletedColor,
        BatchStatus.CANCELADO => CancelledColor,
        BatchStatus.CANCELADO_POR_ANALISTA => CancelledColor,
        BatchStatus.TERMINADO_POR_ANALISTA => CompletedColor,
        _ => RunningColor,
    };

    /// <summary>Periodo del lote como "Noviembre de 2026".</summary>
    internal static string Period(int year, int month)
    {
        if (month is < 1 or > 12)
        {
            return $"{month:D2}/{year}";
        }

        string name = Spanish.DateTimeFormat.GetMonthName(month);

        return $"{char.ToUpper(name[0], Spanish)}{name[1..]} de {year}";
    }

    /// <summary>Fecha y hora local legible: la base guarda UTC y el analista lee su hora.</summary>
    internal static string Date(DateTime utcMoment) =>
        utcMoment.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Spanish);

    /// <summary>Hora local de la última lectura, para el pie de la pantalla.</summary>
    internal static string Time(DateTime moment) => moment.ToString("HH:mm:ss", Spanish);

    /// <summary>Cifra con separador de miles, para "1.234 de 4.500".</summary>
    internal static string Count(int value) => value.ToString("N0", Spanish);

    /// <summary>Porcentaje redondeado sin decimales, para "42 %".</summary>
    internal static string Percentage(double value) => Math.Round(value).ToString("0", Spanish) + " %";

    /// <summary>
    /// Spec 0.27, regla 2: el aviso que nombra el subproceso en curso al frente de la tarjeta, para que el analista
    /// sepa en qué fase y en qué subproceso quedó sin desplazar la lista.
    /// </summary>
    internal static string RunningStep(string name) => $"En curso: {name}";

    /// <summary>
    /// §2.25.6: el color del anillo y del número para el avance de la fase, interpolado en línea recta entre
    /// los topes de la muestra. Por debajo del primer rojo se camina desde el gris y por encima del último
    /// verde hasta el verde oscuro. Un avance que no es un número se lee gris en lugar de romper el anillo.
    /// </summary>
    internal static Color ProgressColor(double? fraction)
    {
        Color gray = ProgressRamp[0].Color;

        if (fraction is not double value || !double.IsFinite(value))
        {
            return gray;
        }

        double clamped = Math.Clamp(value, 0d, 1d);

        for (int index = 0; index < ProgressRamp.Length - 1; index++)
        {
            (double stop, Color from) = ProgressRamp[index];
            (double next, Color to) = ProgressRamp[index + 1];

            if (clamped <= next)
            {
                return Blend(from, to, (clamped - stop) / (next - stop));
            }
        }

        return ProgressRamp[^1].Color;
    }

    /// <summary>
    /// §2.25.3: el porcentaje del centro del anillo en texto español, con coma decimal y sin el símbolo:
    /// "12,5". Recibe la fracción y no las partes cerradas, porque el número sube con el llenado.
    /// </summary>
    internal static string PercentText(double fraction)
    {
        double value = double.IsFinite(fraction) ? Math.Clamp(fraction, 0d, 1d) : 0d;

        return Math.Round(value * 100d, 1).ToString("0.#", Spanish);
    }

    private static Color Blend(Color from, Color to, double amount) =>
        Color.FromRgb(
            Channel(from.R, to.R, amount),
            Channel(from.G, to.G, amount),
            Channel(from.B, to.B, amount));

    private static byte Channel(byte from, byte to, double amount) =>
        (byte)Math.Round(from + ((to - from) * amount), MidpointRounding.AwayFromZero);
}

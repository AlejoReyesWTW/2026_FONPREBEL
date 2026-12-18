using System.Globalization;
using FonPrebel.Presentation.ViewModels.Execution;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels.Metrics;

/// <summary>
/// Arma el tablero de la ficha V5 a partir de los contadores leídos de SQLite. Es el único lugar donde se
/// decide qué tarjeta se muestra, con qué numerador y denominador, y cuál queda marcada como pendiente.
/// </summary>
/// <remarks>
/// Regla del §2.22 y de la ficha V5: no se inventan indicadores. Las familias que la especificación deja
/// pendientes de definir se muestran igual, sin número, con la leyenda <see cref="PendingCaption"/> y el
/// motivo; es preferible a omitirlas en silencio. Un cero es un valor válido y se muestra como cero.
/// </remarks>
internal static class MetricsCardBuilder
{
    /// <summary>Leyenda de las familias que el §2.22 deja pendientes de definir.</summary>
    public const string PendingCaption = "Pendiente de definir";

    /// <summary>Valor visible cuando no corresponde calcular un número.</summary>
    public const string NoValue = "—";

    /// <summary>Tarjetas del tablero, en el orden en que se leen de izquierda a derecha.</summary>
    public static IReadOnlyList<MetricCard> Build(MetricsTotals totals, string scopeText)
    {
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeText);

        return new[]
        {
            BatchCard(totals),
            ExecutionCard(totals),
            RecipientCard(totals, scopeText),
            SendCard(totals),
            SendSuccessCard(totals),
            PdfCard(totals),
            ProcessSuccessCard(totals),
            FailureCauseCard(totals),
            AveragePhaseTimeCard(totals),
            PeriodComparisonCard(),
        };
    }

    /// <summary>Formatea un contador con el separador de miles de la cultura actual.</summary>
    public static string Count(int value) => value.ToString("N0", CultureInfo.CurrentCulture);

    private static MetricCard BatchCard(MetricsTotals totals) =>
        new(
            "Lotes registrados",
            SymbolRegular.FolderMultiple24,
            Count(totals.BatchCount),
            totals.BatchCount == 1 ? "Lote guardado en la base local" : "Lotes guardados en la base local",
            new[]
            {
                new MetricDetail("Lotes completados", Count(totals.CompletedBatchCount)),
                new MetricDetail("Lotes en ejecución", Count(totals.RunningBatchCount)),
                new MetricDetail("Lotes interrumpidos", Count(totals.InterruptedBatchCount)),
                new MetricDetail("Lotes listos para reanudar", Count(totals.ReadyBatchCount)),
                new MetricDetail("Lotes cancelados", Count(totals.CancelledBatchCount)),
                new MetricDetail("Lotes terminados por el analista", Count(totals.TerminatedBatchCount)),
            });

    // S120: «En curso» repetía «En ejecución» sin consultar las ejecuciones; no se muestra un número copiado.
    private static MetricCard ExecutionCard(MetricsTotals totals) =>
        new(
            "Ejecuciones",
            SymbolRegular.ArrowRepeatAll24,
            Count(totals.ExecutionCount),
            "Incluye las reanudaciones de cada lote",
            Array.Empty<MetricDetail>());

    private static MetricCard RecipientCard(MetricsTotals totals, string scopeText) =>
        new(
            "Destinatarios",
            SymbolRegular.People24,
            Count(totals.RecipientCount),
            $"Jubilados registrados de {scopeText}",
            new[]
            {
                new MetricDetail("Destinatarios con correo registrado", Count(totals.RecipientsWithEmail)),
                new MetricDetail("Destinatarios sin correo", Count(totals.RecipientsWithoutEmail)),
            },
            Note: UnreadBatchesNote(totals));

    /// <summary>
    /// S126 (R3-004): cuando la consulta masiva de destinatarios falló, la tarjeta dice cuántos lotes quedaron sin
    /// leer, para que nadie tome estos contadores parciales por el total.
    /// </summary>
    private static string? UnreadBatchesNote(MetricsTotals totals)
    {
        if (totals.FailedBatchReads == 0)
        {
            return null;
        }

        string batches = totals.FailedBatchReads == 1
            ? "1 lote"
            : $"{Count(totals.FailedBatchReads)} lotes";

        return $"No se pudieron leer los destinatarios de {batches}: los contadores de destinatarios, envíos y " +
            "PDFs no están completos.";
    }

    // S126 (spec 0.44): el número grande es el total de destinatarios considerados en el envío —la suma de su
    // desglose— y el desglose reparte a todos por su estado real de envío más los que no tienen correo válido: las
    // líneas no repiten ni pierden a nadie. Lo accionable quedó en su línea: «Pendientes de enviar» son los que
    // tienen correo válido y todavía no salieron.
    private static MetricCard SendCard(MetricsTotals totals)
    {
        int considered = totals.SendSent
            + totals.SendFailed
            + totals.SendUncertain
            + totals.SendSending
            + totals.SendPending
            + totals.SendWithoutEmail;

        return new MetricCard(
            "Envíos",
            SymbolRegular.Send24,
            Count(considered),
            "Destinatarios considerados en el envío",
            new[]
            {
                new MetricDetail("Correos enviados", Count(totals.SendSent)),
                new MetricDetail("Correos fallidos", Count(totals.SendFailed)),
                new MetricDetail("Correos inciertos", Count(totals.SendUncertain)),
                new MetricDetail("Correos en envío", Count(totals.SendSending)),
                new MetricDetail("Correos pendientes de enviar", Count(totals.SendPending)),
                new MetricDetail("Destinatarios sin correo", Count(totals.SendWithoutEmail)),
            });
    }

    /// <summary>
    /// Porcentaje de éxito de los envíos con numerador y denominador visibles. El denominador son los
    /// envíos con resultado —enviados, fallidos e inciertos—, así un envío incierto nunca cuenta como éxito.
    /// Sin envíos con resultado no hay porcentaje: se muestra <see cref="NoValue"/>, nunca un cero falso.
    /// </summary>
    private static MetricCard SendSuccessCard(MetricsTotals totals)
    {
        int resolved = totals.SendSent + totals.SendFailed + totals.SendUncertain;
        IReadOnlyList<MetricDetail> details = new[]
        {
            new MetricDetail("Envíos confirmados", Count(totals.SendSent)),
            new MetricDetail("Envíos con resultado", Count(resolved)),
        };

        if (resolved == 0)
        {
            return new MetricCard(
                "Éxito de los envíos",
                SymbolRegular.CheckmarkCircle24,
                NoValue,
                "Todavía no hay envíos con resultado: no se calcula el porcentaje.",
                details);
        }

        string value = $"{Count(totals.SendSent)} de {Count(resolved)} · {Percent(totals.SendSent, resolved)} %";

        return new MetricCard(
            "Éxito de los envíos",
            SymbolRegular.CheckmarkCircle24,
            value,
            "Envíos confirmados sobre envíos con resultado",
            details);
    }

    private static MetricCard PdfCard(MetricsTotals totals) =>
        new(
            "PDFs",
            SymbolRegular.DocumentPdf24,
            Count(totals.PdfGenerated),
            "PDFs generados",
            new[]
            {
                new MetricDetail("PDFs pendientes", Count(totals.PdfPending)),
                new MetricDetail("PDFs fallidos", Count(totals.PdfFailed)),
                new MetricDetail("PDFs descartados", Count(totals.PdfDiscarded)),
            });

    // S129 (spec 0.45): cada lote cerrado cae en uno de los cuatro grupos y el porcentaje muestra su numerador
    // (éxito total) y su denominador (lotes cerrados). Los lotes en curso quedan fuera y se dice.
    private static MetricCard ProcessSuccessCard(MetricsTotals totals)
    {
        int closed = totals.ClosedBatchCount;
        IReadOnlyList<MetricDetail> details = new[]
        {
            new MetricDetail("Lotes con éxito total", Count(totals.SuccessTotalBatchCount)),
            new MetricDetail("Lotes con éxito parcial", Count(totals.SuccessPartialBatchCount)),
            new MetricDetail("Lotes con fracaso", Count(totals.FailedBatchCount)),
            new MetricDetail("Lotes detenidos o descartados por el analista", Count(totals.AnalystStoppedBatchCount)),
            new MetricDetail("Lotes cerrados", Count(closed)),
        };

        if (closed == 0)
        {
            return new MetricCard(
                "Éxito de los procesos",
                SymbolRegular.DataBarVertical24,
                NoValue,
                "Todavía no hay lotes cerrados: no se calcula el porcentaje.",
                details,
                Note: "El porcentaje cuenta los lotes con éxito total sobre los lotes cerrados; un lote que sigue en curso no entra.");
        }

        int inProgress = totals.BatchCount - closed;
        string? note = inProgress switch
        {
            0 => null,
            1 => "El lote que sigue en curso no entra en el porcentaje.",
            _ => $"Los {Count(inProgress)} lotes que siguen en curso no entran en el porcentaje.",
        };

        return new MetricCard(
            "Éxito de los procesos",
            SymbolRegular.DataBarVertical24,
            $"{Count(totals.SuccessTotalBatchCount)} de {Count(closed)} · {Percent(totals.SuccessTotalBatchCount, closed)} %",
            "Lotes con éxito total sobre lotes cerrados",
            details,
            Note: note);
    }

    // S129: los fallos se agrupan por su causa y se muestran todas las categorías del §2.22 con su conteo; un
    // fallo que no cae en ninguna se cuenta en «otros», así ninguno se pierde.
    private static MetricCard FailureCauseCard(MetricsTotals totals)
    {
        int total = totals.FailureCount;
        IReadOnlyList<MetricDetail> details = Enum.GetValues<FailureCause>()
            .Select(cause => new MetricDetail(
                CauseLabel(cause),
                Count(totals.FailureCauses.FirstOrDefault(found => found.Cause == cause)?.Count ?? 0)))
            .ToArray();

        return new MetricCard(
            "Fallos por causa",
            SymbolRegular.ErrorCircle24,
            Count(total),
            total == 0
                ? "Sin fallos registrados: no hay causas que contar."
                : "Fallos registrados, agrupados por su motivo",
            details);
    }

    /// <summary>Rótulo de cada categoría de fallo, redactado para leerse solo (S129).</summary>
    private static string CauseLabel(FailureCause cause) => cause switch
    {
        FailureCause.MissingEmail => "Fallos por falta de correo",
        FailureCause.MissingPdf => "Fallos por falta de PDF",
        FailureCause.PdfAttachment => "Fallos al adjuntar el PDF",
        FailureCause.RecipientConfirmation => "Fallos al confirmar el destinatario",
        FailureCause.Subject => "Fallos al escribir el asunto",
        FailureCause.SendButton => "Fallos al pulsar «Enviar»",
        FailureCause.MailSession => "Fallos por sesión de correo caída",
        _ => "Fallos por otros motivos",
    };

    // S129: el promedio sale de las horas registradas de cada fase y dice en cuántas corridas se ejecutó. Una fase
    // que ninguna corrida ejecutó no se muestra: no se inventa.
    private static MetricCard AveragePhaseTimeCard(MetricsTotals totals)
    {
        if (totals.PhaseAverages.Count == 0)
        {
            return new MetricCard(
                "Tiempo medio por fase",
                SymbolRegular.Clock24,
                NoValue,
                "Todavía no hay fases con tiempo registrado: no se calcula el promedio.",
                Array.Empty<MetricDetail>(),
                Note: "El promedio sale de las fases con hora de inicio y de fin en la base local; una fase que ninguna corrida ejecutó no se muestra.");
        }

        int runs = totals.PhaseAverages.Sum(phase => phase.RunCount);
        double ticks = totals.PhaseAverages.Sum(phase => phase.Average.Ticks * (double)phase.RunCount) / runs;
        IReadOnlyList<MetricDetail> details = totals.PhaseAverages
            .Select(phase => new MetricDetail(
                $"Fase {phase.Phase} · {ExecutionLabels.PhaseName(phase.Phase)}",
                $"{Duration(phase.Average)} · {Count(phase.RunCount)} {(phase.RunCount == 1 ? "corrida" : "corridas")}"))
            .ToArray();

        return new MetricCard(
            "Tiempo medio por fase",
            SymbolRegular.Clock24,
            Duration(TimeSpan.FromTicks((long)Math.Round(ticks, MidpointRounding.AwayFromZero))),
            "Tiempo promedio de las fases ejecutadas",
            details);
    }

    /// <summary>Duración en palabras: segundos, minutos y horas, con la cultura de la pantalla (S129).</summary>
    public static string Duration(TimeSpan value)
    {
        if (value.TotalSeconds < 60)
        {
            return $"{value.TotalSeconds.ToString("0.#", CultureInfo.CurrentCulture)} s";
        }

        int minutes = (int)Math.Floor(value.TotalMinutes);
        int seconds = (int)Math.Round(value.TotalSeconds - (minutes * 60), MidpointRounding.AwayFromZero);

        if (seconds == 60)
        {
            minutes++;
            seconds = 0;
        }

        if (minutes < 60)
        {
            return seconds == 0 ? $"{minutes} min" : $"{minutes} min {seconds} s";
        }

        int hours = minutes / 60;
        int rest = minutes % 60;

        return rest == 0 ? $"{hours} h" : $"{hours} h {rest} min";
    }

    private static MetricCard PeriodComparisonCard() =>
        new(
            "Comparación entre periodos",
            SymbolRegular.ChartMultiple24,
            NoValue,
            PendingCaption,
            Array.Empty<MetricDetail>(),
            IsPending: true,
            Note: "Los periodos de comparación y los gráficos están pendientes de definir en el §2.22.");

    private static string Percent(int numerator, int denominator)
    {
        double value = Math.Round(numerator * 100d / denominator, 1, MidpointRounding.AwayFromZero);

        return value.ToString("0.#", CultureInfo.CurrentCulture);
    }
}

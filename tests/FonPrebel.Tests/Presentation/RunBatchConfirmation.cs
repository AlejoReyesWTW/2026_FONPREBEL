using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Confirmación que deja observar la pantalla justo cuando la corrida está a punto de escribir, que es el
/// momento en que el lote ya está creado y la ventana podría cerrarse.
/// </summary>
internal sealed class RunBatchConfirmation : IConfirmationDialog
{
    internal const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";

    internal bool Response { get; set; } = true;

    internal int RequestCount { get; private set; }

    internal string LastTitle { get; private set; } = string.Empty;

    internal string LastMessage { get; private set; } = string.Empty;

    internal Action? WhileConfirming { get; set; }

    /// <summary>Respuesta del modal propio de «Detener aquí» (T15, §2.27).</summary>
    internal bool StopResponse { get; set; }

    internal int StopRequestCount { get; private set; }

    internal string LastStopTitle { get; private set; } = string.Empty;

    internal string LastStopMessage { get; private set; } = string.Empty;

    internal string LastStopConfirmLabel { get; private set; } = string.Empty;

    internal string LastStopDeclineLabel { get; private set; } = string.Empty;

    /// <summary>Se ejecuta una sola vez dentro del modal de «Detener aquí».</summary>
    internal Action? WhileConfirmingStop { get; set; }

    public bool Confirm(string title, string message)
    {
        RequestCount++;
        LastTitle = title;
        LastMessage = message;
        WhileConfirming?.Invoke();

        return Response;
    }

    public bool Confirm(string title, string message, string confirmLabel, string declineLabel)
    {
        if (title == ExecutionViewModel.StopHereConfirmationTitle)
        {
            StopRequestCount++;
            LastStopTitle = title;
            LastStopMessage = message;
            LastStopConfirmLabel = confirmLabel;
            LastStopDeclineLabel = declineLabel;

            Action? stop = WhileConfirmingStop;
            WhileConfirmingStop = null;
            stop?.Invoke();

            return StopResponse;
        }

        return Confirm(title, message);
    }

    public void Acknowledge(string title, string message)
    {
    }
}

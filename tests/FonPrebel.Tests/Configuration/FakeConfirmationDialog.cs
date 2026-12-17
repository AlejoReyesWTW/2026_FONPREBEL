using FonPrebel.Application.Interfaces;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// Diálogo modal de prueba (§2.9.2 r12 y S46): registra cuántas veces se pidió confirmación y con qué texto,
/// y cuántas veces se mostró un aviso de una sola acción y con qué texto; responde lo que fije la prueba.
/// No abre ninguna ventana, así que las pruebas corren sin interfaz.
/// </summary>
internal sealed class FakeConfirmationDialog : IConfirmationDialog
{
    /// <summary>Respuesta que devuelve el diálogo; por defecto el analista confirma.</summary>
    public bool Response { get; set; } = true;

    /// <summary>Cantidad de veces que se pidió confirmación.</summary>
    public int RequestCount { get; private set; }

    /// <summary>Título del último aviso mostrado.</summary>
    public string LastTitle { get; private set; } = string.Empty;

    /// <summary>Mensaje del último aviso mostrado.</summary>
    public string LastMessage { get; private set; } = string.Empty;

    /// <summary>Se ejecuta dentro de la confirmación, para observar el estado de la pantalla mientras corre.</summary>
    public Action? WhileConfirming { get; set; }

    /// <summary>Cantidad de avisos informativos de una sola acción mostrados (S46).</summary>
    public int AcknowledgeCount { get; private set; }

    /// <summary>Título del último aviso informativo mostrado.</summary>
    public string LastAcknowledgeTitle { get; private set; } = string.Empty;

    /// <summary>Mensaje del último aviso informativo mostrado.</summary>
    public string LastAcknowledgeMessage { get; private set; } = string.Empty;

    public bool Confirm(string title, string message)
    {
        RequestCount++;
        LastTitle = title;
        LastMessage = message;

        Action? hook = WhileConfirming;
        WhileConfirming = null;
        hook?.Invoke();

        return Response;
    }

    public void Acknowledge(string title, string message)
    {
        AcknowledgeCount++;
        LastAcknowledgeTitle = title;
        LastAcknowledgeMessage = message;
    }
}

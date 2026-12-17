namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S109/T57: ampliaciones del doble de página para el resumen enfocado del compositor en el diagnóstico y para
/// el clic de Enviar que lanza excepción aunque el compositor ya se haya cerrado.
/// </summary>
public sealed partial class FakeOutlookPageState
{
    /// <summary>Líneas que devolvería el script del compositor al evaluarse sobre el DOM simulado.</summary>
    public string[] ComposerDiagnostics { get; set; } = [];

    /// <summary>Si es verdadero, la evaluación del diagnóstico del compositor lanza como una página caída.</summary>
    public bool ThrowOnComposerDiagnostic { get; set; }

    /// <summary>Asunto esperado que recibió el script del compositor en cada evaluación.</summary>
    public List<string> ComposerDiagnosticArguments { get; } = [];

    /// <summary>Selectores cuyo ClickAsync lanza una excepción de candidato.</summary>
    public HashSet<string> ClickFailsFor { get; } = new(StringComparer.Ordinal);

    /// <summary>Efecto lateral del clic fallido: por ejemplo, el compositor que se cierra tras Enviar.</summary>
    public Action<string>? OnClickFailure { get; set; }

    /// <summary>Distingue el script del compositor del de etiquetas en la evaluación falsa.</summary>
    public bool IsComposerDiagnosticScript(string expression) =>
        expression.Contains("s109-composer-diagnostic", StringComparison.Ordinal);
}

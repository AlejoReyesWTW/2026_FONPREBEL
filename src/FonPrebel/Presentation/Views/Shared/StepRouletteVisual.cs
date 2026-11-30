namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.25.5: cómo se ve un paso de la ruleta según su distancia al centro del tambor. El del centro va nítido,
/// a tamaño completo y opaco; los vecinos van más chicos, más apagados y desenfocados, como si giraran fuera
/// de foco. Los tres números viven acá y no dentro del control para que se puedan fijar en una prueba, en
/// lugar de perseguirlos píxel por píxel en una captura.
/// </summary>
/// <param name="Opacity">Opacidad del paso: 1 en el centro, menos en los vecinos.</param>
/// <param name="Scale">Tamaño relativo del texto: 1 en el centro, menos en los vecinos.</param>
/// <param name="BlurRadius">Desenfoque en píxeles: 0 en el centro y creciente con la distancia.</param>
internal readonly record struct StepRouletteVisual(double Opacity, double Scale, double BlurRadius)
{
    /// <summary>Opacidad de los vecinos: se leen, pero no compiten con el paso activo.</summary>
    private const double NeighbourOpacity = 0.5d;

    /// <summary>Tamaño de los vecinos: un poco más chicos que el del centro, sin desaparecer.</summary>
    private const double NeighbourScale = 0.82d;

    /// <summary>Desenfoque de los vecinos, en píxeles: fuera de foco, todavía legibles.</summary>
    private const double NeighbourBlurRadius = 2.5d;

    /// <summary>El paso que está en el centro del tambor: nítido, completo y opaco.</summary>
    internal static StepRouletteVisual Centre { get; } = new(1d, 1d, 0d);

    /// <summary>Un paso fuera del centro, arriba o abajo: el mismo aspecto para los dos lados.</summary>
    internal static StepRouletteVisual Neighbour { get; } =
        new(NeighbourOpacity, NeighbourScale, NeighbourBlurRadius);

    /// <summary>
    /// El aspecto del paso a esa distancia del centro: 0 es el centro y cualquier otra distancia es un vecino,
    /// porque la ruleta sólo muestra tres posiciones. Una distancia fuera de las tres visibles cae en el valor
    /// del vecino en lugar de fallar: la ruleta nunca se rompe por un índice de más.
    /// </summary>
    internal static StepRouletteVisual For(int distance) => distance == 0 ? Centre : Neighbour;
}

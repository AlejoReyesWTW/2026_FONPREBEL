using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.5: la ruleta de pasos. Esta prueba la crea y la hace girar de verdad en un hilo STA, con el reloj de
/// WPF, para comprobar que el giro dura lo mismo que el llenado del anillo y que se queda quieta cuando no hay
/// nada nuevo que mostrar.
/// </summary>
public sealed class StepRouletteTests
{
    [Fact]
    public void The_drum_is_exactly_three_rows_high()
    {
        (double Height, int Rows, double RowHeight) drum = StaTest.Run(() =>
        {
            StepRoulette roulette = new();
            Grid lines = Drum(roulette);

            return (roulette.Height, lines.RowDefinitions.Count, lines.RowDefinitions[0].Height.Value);
        });

        Assert.Equal(3 * StepRoulette.RowHeight, drum.Height);
        Assert.Equal(3, drum.Rows);
        Assert.Equal(StepRoulette.RowHeight, drum.RowHeight);
    }

    [Fact]
    public void The_neighbours_dissolve_into_the_background_at_the_top_and_at_the_bottom()
    {
        (byte Top, byte Centre, byte Bottom) = StaTest.Run(() =>
        {
            Grid window = (Grid)new StepRoulette().Content;

            LinearGradientBrush mask = Assert.IsType<LinearGradientBrush>(window.OpacityMask);

            return (mask.GradientStops[0].Color.A, mask.GradientStops[1].Color.A, mask.GradientStops[^1].Color.A);
        });

        Assert.Equal(0, Top);
        Assert.Equal(255, Centre);
        Assert.Equal(0, Bottom);
    }

    [Fact]
    public void The_three_texts_reach_the_three_rows_of_the_drum()
    {
        StaTest.Run(() =>
        {
            StepRoulette roulette = Settled();

            Assert.Equal(string.Empty, roulette.PreviousLabel.Text);
            Assert.Equal("Revisa la BASE", roulette.CurrentLabel.Text);
            Assert.Equal("Revisa la PLANILLA", roulette.NextLabel.Text);
        });
    }

    [Fact]
    public void A_new_current_step_slides_in_and_settles_in_the_shared_duration()
    {
        (double AtRest, double AtStart, double Halfway, double AtEnd, double Elapsed) = StaTest.Run(() =>
        {
            StepRoulette roulette = Settled();
            double atRest = roulette.AnimatedOffset;

            Stopwatch watch = Stopwatch.StartNew();
            roulette.CurrentStepText = "Aparta los grupos con incongruencia";

            double atStart = roulette.AnimatedOffset;
            Pump(SharedAnimationTiming.Duration / 2d);
            double halfway = roulette.AnimatedOffset;

            while (roulette.AnimatedOffset > 0.01d && watch.Elapsed < TimeSpan.FromSeconds(10))
            {
                Pump(TimeSpan.FromMilliseconds(15));
            }

            double settled = watch.Elapsed.TotalMilliseconds;
            Pump(TimeSpan.FromMilliseconds(120));

            return (atRest, atStart, halfway, roulette.AnimatedOffset, settled);
        });

        Assert.Equal(0d, AtRest);
        Assert.Equal(StepRoulette.RowHeight, AtStart, 6);
        Assert.InRange(Halfway, 1d, StepRoulette.RowHeight - 1d);
        Assert.Equal(0d, AtEnd, 3);
        Assert.InRange(
            Elapsed,
            SharedAnimationTiming.Duration.TotalMilliseconds - 120d,
            SharedAnimationTiming.Duration.TotalMilliseconds + 250d);
    }

    [Fact]
    public void The_incoming_step_grows_into_focus_instead_of_swapping_at_once()
    {
        (Visuals IncomingEarly, Visuals IncomingAtRest, Visuals OutgoingEarly, Visuals OutgoingAtRest) =
            StaTest.Run(() =>
            {
                StepRoulette roulette = Settled();
                Assert.Equal(new Visuals(1d, 1d, 0d), VisualsOf(roulette.CurrentLabel));

                roulette.CurrentStepText = "Aparta los grupos con incongruencia";
                Pump(TimeSpan.FromMilliseconds(60));

                Visuals incomingEarly = VisualsOf(roulette.CurrentLabel);
                Visuals outgoingEarly = VisualsOf(roulette.PreviousLabel);

                Pump(SharedAnimationTiming.Duration);

                return (
                    incomingEarly,
                    VisualsOf(roulette.CurrentLabel),
                    outgoingEarly,
                    VisualsOf(roulette.PreviousLabel));
            });

        Assert.True(IncomingEarly.Opacity > StepRouletteVisual.Neighbour.Opacity, "El paso que entra arranca apagado.");
        Assert.True(IncomingEarly.Opacity < StepRouletteVisual.Centre.Opacity, "Y no aparece ya encendido.");
        Assert.True(IncomingEarly.Scale > StepRouletteVisual.Neighbour.Scale);
        Assert.True(IncomingEarly.Scale < StepRouletteVisual.Centre.Scale);
        Assert.True(IncomingEarly.Blur > StepRouletteVisual.Centre.BlurRadius, "El paso que entra viene desenfocado.");

        Assert.Equal(StepRouletteVisual.Centre.Opacity, IncomingAtRest.Opacity, 6);
        Assert.Equal(StepRouletteVisual.Centre.Scale, IncomingAtRest.Scale, 6);
        Assert.Equal(StepRouletteVisual.Centre.BlurRadius, IncomingAtRest.Blur, 6);

        Assert.True(OutgoingEarly.Opacity < StepRouletteVisual.Centre.Opacity, "El paso que sale se apaga.");
        Assert.True(OutgoingEarly.Blur > StepRouletteVisual.Centre.BlurRadius);

        Assert.Equal(StepRouletteVisual.Neighbour.Opacity, OutgoingAtRest.Opacity, 6);
        Assert.Equal(StepRouletteVisual.Neighbour.Scale, OutgoingAtRest.Scale, 6);
        Assert.Equal(StepRouletteVisual.Neighbour.BlurRadius, OutgoingAtRest.Blur, 6);
    }

    [Fact]
    public void The_painted_steps_dissolve_before_the_top_and_the_bottom_edges()
    {
        (int Anywhere, int TopEdge, int BottomEdge) painted = StaTest.Run(() =>
        {
            const int Width = 140;
            int height = (int)(3 * StepRoulette.RowHeight);

            StepRoulette roulette = Settled();

            RenderTargetBitmap bitmap = new(Width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(roulette);

            byte[] pixels = new byte[Width * height * 4];
            bitmap.CopyPixels(pixels, Width * 4, 0);

            int anywhere = Painted(pixels, Width, firstRow: 0, rows: height);

            return (anywhere, Painted(pixels, Width, firstRow: 0, rows: 1), Painted(pixels, Width, height - 1, 1));
        });

        Assert.True(painted.Anywhere > 0, "La ruleta pinta sus pasos.");
        Assert.Equal(0, painted.TopEdge);
        Assert.Equal(0, painted.BottomEdge);
    }

    [Fact]
    public void The_same_step_arriving_twice_does_not_turn_the_roulette()
    {
        double offset = StaTest.Run(() =>
        {
            StepRoulette roulette = Settled();

            roulette.CurrentStepText = "Revisa la BASE";

            return roulette.AnimatedOffset;
        });

        Assert.Equal(0d, offset);
    }

    [Fact]
    public void A_new_neighbour_does_not_turn_the_roulette()
    {
        double offset = StaTest.Run(() =>
        {
            StepRoulette roulette = Settled();

            roulette.PreviousStepText = "Cuenta las filas de cada hoja";
            roulette.NextStepText = "Comprueba que el Consolidado 2 no esté abierto";

            return roulette.AnimatedOffset;
        });

        Assert.Equal(0d, offset);
    }

    [Fact]
    public void A_turn_cut_off_by_unloading_comes_to_rest_without_failing()
    {
        double offset = StaTest.Run(() =>
        {
            StepRoulette roulette = Settled();

            roulette.CurrentStepText = "Aparta los grupos con incongruencia";
            Pump(SharedAnimationTiming.Duration / 4d);
            roulette.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

            return roulette.AnimatedOffset;
        });

        Assert.Equal(0d, offset);
    }

    [Fact]
    public void The_crisp_step_sits_in_the_middle_row_of_the_drum_whether_it_has_neighbours_or_not()
    {
        (Placement WithNeighbours, Placement WithoutNeighbours) measured = StaTest.Run(() =>
            (PlacementOf(
                "Cuenta las filas de cada hoja",
                "Comprueba que el Consolidado 2 no esté abierto",
                "Lee los valores de la PLANILLA"),
             PlacementOf(
                string.Empty,
                "Comprueba que el Consolidado 2 no esté abierto",
                string.Empty)));

        // A83: el mismo alto, tenga la fase dos vecinos o ninguno.
        Assert.Equal(measured.WithNeighbours.Top, measured.WithoutNeighbours.Top);
        Assert.Equal(measured.WithNeighbours.Centre, measured.WithoutNeighbours.Centre);

        // Y ese alto es el del centro: el texto nítido queda en la fila del medio, no en la de arriba.
        Assert.Equal(measured.WithNeighbours.Height / 2d, measured.WithNeighbours.Centre, 3);
        Assert.Equal(measured.WithoutNeighbours.Height / 2d, measured.WithoutNeighbours.Centre, 3);

        // La fila vacía reserva su lugar: el tambor sigue midiendo tres filas de 18 px en los dos casos.
        Assert.Equal(3, measured.WithNeighbours.Rows);
        Assert.Equal(3, measured.WithoutNeighbours.Rows);
        Assert.Equal(StepRoulette.RowHeight, measured.WithNeighbours.RowHeight);
        Assert.Equal(StepRoulette.RowHeight, measured.WithoutNeighbours.RowHeight);

        // Y el tambor queda en reposo: la fila del medio es la del centro, sin desplazamientos de más.
        Assert.Equal(0d, measured.WithNeighbours.Offset);
        Assert.Equal(0d, measured.WithoutNeighbours.Offset);
    }

    /// <summary>
    /// Arma una ruleta como la arma la pantalla —los tres textos llegan antes del primer dibujo— y mide dónde
    /// queda el paso nítido respecto del control: el borde de arriba, el centro del texto y la altura del tambor.
    /// </summary>
    private static Placement PlacementOf(string previous, string current, string next)
    {
        StepRoulette roulette = new();

        roulette.PreviousStepText = previous;
        roulette.CurrentStepText = current;
        roulette.NextStepText = next;

        Layout(roulette);

        Grid drum = Drum(roulette);
        TextBlock crisp = roulette.CurrentLabel;
        double top = crisp.TransformToAncestor(roulette).Transform(new Point(0, 0)).Y;

        return new Placement(
            top,
            top + (crisp.ActualHeight / 2d),
            roulette.ActualHeight,
            drum.RowDefinitions.Count,
            drum.RowDefinitions[0].Height.Value,
            roulette.AnimatedOffset);
    }

    /// <summary>Dónde quedó el paso nítido dentro del control, en píxeles.</summary>
    private sealed record Placement(double Top, double Centre, double Height, int Rows, double RowHeight, double Offset);

    /// <summary>Las tres filas del tambor: es lo que le da a la ruleta su altura de tres pasos.</summary>
    private static Grid Drum(StepRoulette roulette) => (Grid)((Grid)roulette.Content).Children[0];

    /// <summary>Cuántos píxeles de esa banda de filas quedaron pintados con algo de opacidad.</summary>
    private static int Painted(byte[] pixels, int width, int firstRow, int rows)
    {
        int painted = 0;

        for (int row = firstRow; row < firstRow + rows; row++)
        {
            for (int column = 0; column < width; column++)
            {
                if (pixels[(((row * width) + column) * 4) + 3] > 0)
                {
                    painted++;
                }
            }
        }

        return painted;
    }

    /// <summary>Opacidad, tamaño y desenfoque tal como los tiene la fila en este instante.</summary>
    private static Visuals VisualsOf(TextBlock label)
    {
        ScaleTransform scale = Assert.IsType<ScaleTransform>(label.RenderTransform);
        BlurEffect blur = Assert.IsType<BlurEffect>(label.Effect);

        return new Visuals(label.Opacity, scale.ScaleX, blur.Radius);
    }

    /// <summary>El aspecto de una fila del tambor en un momento del giro.</summary>
    private sealed record Visuals(double Opacity, double Scale, double Blur);

    /// <summary>Una ruleta ya quieta, con sus tres pasos puestos y el giro de la primera carga terminado.</summary>
    private static StepRoulette Settled()
    {
        StepRoulette roulette = new();

        Layout(roulette);

        roulette.PreviousStepText = string.Empty;
        roulette.CurrentStepText = "Revisa la BASE";
        roulette.NextStepText = "Revisa la PLANILLA";

        Pump(SharedAnimationTiming.Duration + TimeSpan.FromMilliseconds(100));

        return roulette;
    }

    /// <summary>Sin medida ni arreglo no hay paso de pintado, y sin pintado el reloj de WPF no corre.</summary>
    private static void Layout(FrameworkElement element)
    {
        element.Measure(new Size(140, 3 * StepRoulette.RowHeight));
        element.Arrange(new Rect(0, 0, 140, 3 * StepRoulette.RowHeight));
        element.UpdateLayout();
    }

    /// <summary>Deja correr el reloj de WPF el tiempo pedido, que es lo que hace avanzar la animación.</summary>
    private static void Pump(TimeSpan duration)
    {
        DispatcherFrame frame = new();
        DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();

        Dispatcher.PushFrame(frame);
    }
}

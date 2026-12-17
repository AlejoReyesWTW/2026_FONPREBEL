using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.2: el anillo se dibuja a mano en <c>OnRender</c>. Esta prueba lo mide, lo arregla y lo pinta de verdad
/// en un hilo STA, así un arco mal armado se ve acá y no cuando el analista abre Ejecución.
/// </summary>
public sealed class SegmentedRingRenderTests
{
    private const int Diameter = 44;

    [Fact]
    public void A_phase_that_has_not_started_is_drawn_in_the_neutral_gray_with_a_free_centre()
    {
        byte[] pixels = StaTest.Run(() => Render(segments: 8, closed: 0));

        (byte red, byte green, byte blue, byte alpha) = Pixel(pixels, x: 22, y: 2);

        Assert.Equal(255, alpha);
        Assert.InRange(red, 0xC8, 0xFF);
        Assert.InRange(green, red - 2, red + 2);
        Assert.InRange(blue, red - 2, red + 2);

        // Anillo, no disco: el centro queda libre para el porcentaje.
        Assert.Equal(0, Pixel(pixels, x: 22, y: 22).Alpha);
    }

    [Fact]
    public void The_diameter_of_the_ring_does_not_change_with_the_number_of_parts()
    {
        int eight = StaTest.Run(() => OutermostOpaqueRow(Render(segments: 8, closed: 0)));
        int three = StaTest.Run(() => OutermostOpaqueRow(Render(segments: 3, closed: 0)));

        Assert.Equal(eight, three);
    }

    [Fact]
    public void A_phase_with_no_parts_draws_nothing_instead_of_failing()
    {
        byte[] pixels = StaTest.Run(() => Render(segments: 0, closed: 0));

        Assert.All(pixels, value => Assert.Equal(0, value));
    }

    [Fact]
    public void The_percentage_of_the_centre_climbs_with_the_fill_instead_of_jumping()
    {
        (string AtStart, string AfterTheTransition) = StaTest.Run(() =>
        {
            SegmentedRing ring = new() { SegmentCount = 8, ClosedCount = 0 };
            ring.Measure(new Size(Diameter, Diameter));
            ring.Arrange(new Rect(0, 0, Diameter, Diameter));

            ring.ClosedCount = 2;
            string atStart = ring.AnimatedPercentText;

            Pump(SharedAnimationTiming.Duration + TimeSpan.FromMilliseconds(200));

            return (atStart, ring.AnimatedPercentText);
        });

        // S117: el centro del anillo lleva el número con su símbolo de porcentaje.
        Assert.Equal("0 %", AtStart);
        Assert.Equal("25 %", AfterTheTransition);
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

    private static byte[] Render(int segments, int closed)
    {
        SegmentedRing ring = new() { SegmentCount = segments, ClosedCount = closed };

        ring.Measure(new Size(Diameter, Diameter));
        ring.Arrange(new Rect(0, 0, Diameter, Diameter));
        ring.UpdateLayout();

        RenderTargetBitmap bitmap = new(Diameter, Diameter, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(ring);

        byte[] pixels = new byte[Diameter * Diameter * 4];
        bitmap.CopyPixels(pixels, Diameter * 4, 0);

        return pixels;
    }

    private static (byte Red, byte Green, byte Blue, byte Alpha) Pixel(byte[] pixels, int x, int y)
    {
        int offset = (((y * Diameter) + x) * 4);

        return (pixels[offset + 2], pixels[offset + 1], pixels[offset], pixels[offset + 3]);
    }

    /// <summary>La primera fila de arriba con el anillo pintado: lo que cambia si el diámetro cambia.</summary>
    private static int OutermostOpaqueRow(byte[] pixels)
    {
        for (int y = 0; y < Diameter; y++)
        {
            for (int x = 0; x < Diameter; x++)
            {
                if (Pixel(pixels, x, y).Alpha > 200)
                {
                    return y;
                }
            }
        }

        return -1;
    }
}

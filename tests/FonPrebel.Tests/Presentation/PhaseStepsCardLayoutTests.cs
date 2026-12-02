using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Application.Execution;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.5 / A93: el cableado de la tarjeta del detalle, leído del XAML como texto —igual que las pruebas del
/// anillo— más una medición real, en un hilo STA, del ancho en el que los nombres de los pasos tienen que
/// envolver. La ruleta dejó de existir: la tarjeta la reemplaza y el analista la descartó con su control y sus
/// pruebas.
/// </summary>
public sealed class PhaseStepsCardLayoutTests
{
    private const string IndicatorPath = "src/FonPrebel/Presentation/Views/Shared/PhaseStepIndicator.xaml";

    private const string CardPath = "src/FonPrebel/Presentation/Views/Shared/PhaseStepsCard.xaml";

    private const string RoulettePath = "src/FonPrebel/Presentation/Views/Shared/StepRoulette.cs";

    private const string RouletteVisualPath = "src/FonPrebel/Presentation/Views/Shared/StepRouletteVisual.cs";

    [Fact]
    public void The_roulette_is_gone_and_nothing_in_the_indicator_still_reads_its_three_texts()
    {
        string indicator = Read(IndicatorPath);

        Assert.DoesNotContain("StepRoulette", indicator, StringComparison.Ordinal);
        Assert.DoesNotContain("CurrentStepText", indicator, StringComparison.Ordinal);
        Assert.DoesNotContain("PreviousStepText", indicator, StringComparison.Ordinal);
        Assert.DoesNotContain("NextStepText", indicator, StringComparison.Ordinal);

        Assert.False(File.Exists(Path.Combine(Root(), RoulettePath)), "El control de la ruleta sigue en el proyecto.");
        Assert.False(
            File.Exists(Path.Combine(Root(), RouletteVisualPath)),
            "Los valores visuales de la ruleta siguen en el proyecto.");
    }

    [Fact]
    public void The_eye_trigger_sits_below_the_phase_with_its_own_legend()
    {
        string indicator = Read(IndicatorPath);

        int ring = indicator.IndexOf("<shared:SegmentedRing", StringComparison.Ordinal);
        int label = indicator.IndexOf("Text=\"{Binding Label}\"", StringComparison.Ordinal);
        int status = indicator.IndexOf("Text=\"{Binding StatusLabel}\"", StringComparison.Ordinal);
        int eye = indicator.IndexOf("<ui:Button x:Name=\"StepsEye\"", StringComparison.Ordinal);

        Assert.True(eye > ring, "El ojo va debajo del anillo.");
        Assert.True(eye > label, "El ojo va debajo del nombre de la fase, no al lado.");
        Assert.True(eye > status, "El ojo va debajo del estado de la fase.");
        Assert.Contains("Text=\"Ver subprocesos de esta fase\"", indicator, StringComparison.Ordinal);
        Assert.Contains("Symbol=\"Eye24\"", indicator, StringComparison.Ordinal);
        Assert.Contains("MouseEnter=\"OnStepsEyeEnter\"", indicator, StringComparison.Ordinal);
        Assert.Contains("Click=\"OnStepsEyeClick\"", indicator, StringComparison.Ordinal);
        Assert.Contains("ToolTip=\"Ver subprocesos de esta fase\"", indicator, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name=\"Ver subprocesos de esta fase\"", indicator, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_opens_from_the_item_and_binds_itself_to_the_step_list()
    {
        string indicator = Read(IndicatorPath);
        string card = Read(CardPath);

        Assert.Contains("IsOpen=\"{Binding IsCardOpen, Mode=TwoWay}\"", indicator, StringComparison.Ordinal);
        Assert.Contains("<shared:PhaseStepsCard", indicator, StringComparison.Ordinal);

        Assert.Contains("ItemsSource=\"{Binding Steps}\"", card, StringComparison.Ordinal);
        Assert.Contains("Text=\"{Binding Name}\"", card, StringComparison.Ordinal);
        Assert.Contains("{Binding PercentText", card, StringComparison.Ordinal);
        Assert.Contains("{Binding BarColor", card, StringComparison.Ordinal);
        Assert.Contains("{Binding IsBarFull", card, StringComparison.Ordinal);
        Assert.Contains("{Binding ShowsProgressMark", card, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_closes_on_an_outside_click_and_never_covers_the_ring_of_its_phase()
    {
        string indicator = Read(IndicatorPath);

        Assert.Contains("StaysOpen=\"False\"", indicator, StringComparison.Ordinal);
        Assert.Contains("Placement=\"Bottom\"", indicator, StringComparison.Ordinal);
        Assert.Contains(
            "PlacementTarget=\"{Binding ElementName=StepsEye}\"",
            indicator,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_is_read_only_and_leaves_the_ring_of_its_phase_turning()
    {
        string card = Read(CardPath);

        Assert.DoesNotContain("<Button", card, StringComparison.Ordinal);
        Assert.DoesNotContain("<TextBox", card, StringComparison.Ordinal);
        Assert.DoesNotContain("<ComboBox", card, StringComparison.Ordinal);
        Assert.DoesNotContain("Command", card, StringComparison.Ordinal);

        // La tarjeta no toca el anillo: el avance sigue su curso mientras está abierta.
        Assert.DoesNotContain("SegmentedRing", card, StringComparison.Ordinal);
        Assert.DoesNotContain("AnimatedPercentText", card, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_scrolls_on_its_own_when_the_rows_do_not_fit()
    {
        string card = Read(CardPath);

        Assert.Contains("<ScrollViewer", card, StringComparison.Ordinal);
        Assert.Contains("VerticalScrollBarVisibility=\"Auto\"", card, StringComparison.Ordinal);
    }

    [Fact]
    public void No_step_name_is_trimmed_in_the_card_and_the_longest_one_wraps_at_its_real_width()
    {
        (Row[] Rows, double PixelsPerDip) measured = StaTest.Run(RealizeEveryPhase);

        Assert.Equal(SubprocessCatalog.Total, measured.Rows.Length);

        string longest = SubprocessCatalog.All
            .OrderByDescending(step => step.Name.Length)
            .First()
            .Name;

        foreach (Row row in measured.Rows)
        {
            Assert.Equal(TextWrapping.Wrap, row.Wrapping);
            Assert.Equal(TextTrimming.None, row.Trimming);

            int lines = TextMeasure.LinesAt(
                row.Text,
                row.Family,
                row.FontSize,
                row.Width,
                measured.PixelsPerDip);
            double lineHeight = TextMeasure.LineHeight(row.Family, row.FontSize, measured.PixelsPerDip);

            Assert.True(lines >= 1, $"El paso «{row.Text}» no mide ningún renglón en el ancho de la tarjeta.");

            // El renglón que la tarjeta le da a la fila alcanza para todos los renglones del nombre: no se recorta.
            Assert.True(
                row.Height + 0.5d >= lines * lineHeight,
                $"«{row.Text}» ocupa {lines * lineHeight} y la tarjeta le deja {row.Height}.");

            Assert.True(
                lines <= 2,
                $"«{row.Text}» ocupa {lines} renglones en el ancho de la tarjeta de {row.Width}: no cabe en la fila.");

            if (row.Text == longest)
            {
                Assert.True(lines == 2, $"El nombre más largo, «{longest}», no está envolviendo.");
            }
        }
    }

    /// <summary>Una fila de la tarjeta ya dibujada, con lo que hace falta para medirla sin tocar el hilo de WPF.</summary>
    private sealed record Row(
        string Text,
        double Width,
        double Height,
        FontFamily Family,
        double FontSize,
        TextWrapping Wrapping,
        TextTrimming Trimming);

    /// <summary>Las tarjetas de las cinco fases, cada una medida en el ancho real de su columna de nombres.</summary>
    private static (Row[] Rows, double PixelsPerDip) RealizeEveryPhase()
    {
        List<Row> rows = [];
        double pixelsPerDip = 1d;

        for (int phase = 1; phase <= 5; phase++)
        {
            ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(phase, snapshot: null);
            PhaseStepsCard card = new() { DataContext = item };

            card.Measure(new Size(520, double.PositiveInfinity));
            card.Arrange(new Rect(0d, 0d, card.DesiredSize.Width, card.DesiredSize.Height));
            card.UpdateLayout();

            pixelsPerDip = VisualTreeHelper.GetDpi(card).PixelsPerDip;

            List<TextBlock> texts = [];
            Collect(card, texts);

            rows.AddRange(texts
                .Where(text => item.Steps.Any(step => step.Name == text.Text))
                .Select(text => new Row(
                    text.Text,
                    text.ActualWidth,
                    text.ActualHeight,
                    text.FontFamily,
                    text.FontSize,
                    text.TextWrapping,
                    text.TextTrimming)));
        }

        return ([.. rows], pixelsPerDip);
    }

    private static void Collect(DependencyObject? root, List<TextBlock> found)
    {
        if (root is null)
        {
            return;
        }

        if (root is TextBlock text)
        {
            found.Add(text);
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            Collect(VisualTreeHelper.GetChild(root, index), found);
        }
    }

    private static string Read(string relativePath) => File.ReadAllText(Path.Combine(Root(), relativePath));

    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace KeryxControl.Controls;

public sealed class HashrateChart : FrameworkElement
{
    internal const int Capacity = 60;

    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(
        nameof(Samples), typeof(IReadOnlyList<double>), typeof(HashrateChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double> Samples
    {
        get => (IReadOnlyList<double>)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var width = ActualWidth - 54;
        var height = ActualHeight - 14;
        if (width <= 0 || height <= 0) return;

        const double top = 7;
        var bottom = top + height;
        var gridPen = new Pen((Brush)FindResource("ChartGrid"), 1);
        for (var index = 0; index < 3; index++)
        {
            var y = top + index * height / 2;
            dc.DrawLine(gridPen, new Point(0, y), new Point(width, y));
        }
        for (var index = 0; index <= 6; index++)
        {
            var x = index * width / 6;
            dc.DrawLine(gridPen, new Point(x, top), new Point(x, bottom));
        }
        if (Samples.Count == 0) return;

        var maximum = Math.Max(0.01, Samples.Max() * 1.12);
        var step = width / (Capacity - 1);
        var trace = new StreamGeometry();
        var area = new StreamGeometry();
        var last = new Point(width, bottom);
        using (var line = trace.Open())
        using (var fill = area.Open())
        {
            for (var index = 0; index < Samples.Count; index++)
            {
                var x = width - (Samples.Count - 1 - index) * step;
                last = new Point(x, bottom - Samples[index] / maximum * height);
                if (index == 0)
                {
                    line.BeginFigure(last, isFilled: false, isClosed: false);
                    fill.BeginFigure(new Point(x, bottom), isFilled: true, isClosed: true);
                }
                else
                {
                    line.LineTo(last, isStroked: true, isSmoothJoin: true);
                }
                fill.LineTo(last, isStroked: false, isSmoothJoin: false);
            }
            fill.LineTo(new Point(width, bottom), isStroked: false, isSmoothJoin: false);
        }

        var cyan = (Brush)FindResource("Cyan");
        dc.DrawGeometry((Brush)FindResource("ChartFill"), null, area);
        dc.DrawGeometry(null, new Pen(cyan, 1.8), trace);
        dc.DrawEllipse(cyan, null, last, 3, 3);
        DrawAxisLabel(dc, $"{maximum:0.##}", width + 8, top);
        DrawAxisLabel(dc, "0", width + 8, bottom);
    }

    private void DrawAxisLabel(DrawingContext dc, string label, double x, double y)
    {
        var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface((FontFamily)FindResource("MonoFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            10, (Brush)FindResource("Muted"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(x, y - text.Height / 2));
    }
}

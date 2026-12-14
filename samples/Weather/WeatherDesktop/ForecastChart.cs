using ScottPlot;
using ScottPlot.WinForms;

namespace WeatherDesktop;

/// <summary>
/// Draws a <see cref="ForecastChartModel"/> with ScottPlot: temperature as a line on the left axis (°C), rain as bars
/// over the middle of each hour on the right axis (mm) and cloud cover as a shaded area on a second right axis fixed at 0–100 %. It knows nothing
/// of the session: <see cref="ForecastForm"/> decides what to show.
/// </summary>
internal sealed class ForecastChart : UserControl
{
    /// <summary>The width of a rain bar, as a share of the hour it covers.</summary>
    private const double BarShareOfHour = 0.8;

    private readonly FormsPlot _plot = new() { Dock = DockStyle.Fill };
    private readonly ScottPlot.AxisPanels.RightAxis _cloudAxis;

    /// <summary>Creates an empty chart with its axes and labels, waiting for the first <see cref="Show"/>.</summary>
    public ForecastChart()
    {
        Controls.Add(_plot);

        var plot = _plot.Plot;
        _cloudAxis = plot.Axes.AddRightAxis();
        _cloudAxis.LabelText = "Cloud cover (%)";
        plot.Axes.Left.Label.Text = "Temperature (°C)";
        plot.Axes.Right.Label.Text = "Rain (mm)";
        plot.Axes.DateTimeTicksBottom();
        plot.Title("Type Forecast(Oslo, 3)");
    }

    /// <summary>Replaces what the chart shows with <paramref name="model"/>'s three series.</summary>
    /// <param name="model">The series to draw; with no hours, only the title changes.</param>
    public void Show(ForecastChartModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var plot = _plot.Plot;
        plot.Clear();
        plot.Title(model.City);

        if (model.Times.Count > 0)
        {
            var xs = model.Times.Select(t => t.ToOADate()).ToArray();

            var cloud = plot.Add.Scatter(xs, model.CloudCoverPercent.Select(c => (double)c).ToArray());
            cloud.LegendText = "Cloud cover (%)";
            cloud.Color = Colors.Gray.WithOpacity(0.6);
            cloud.MarkerSize = 0;
            cloud.FillY = true;
            cloud.FillYValue = 0;
            cloud.FillYColor = Colors.Gray.WithOpacity(0.25);
            cloud.Axes.YAxis = _cloudAxis;

            var midHours = model.Times.Select(t => t.AddMinutes(30).ToOADate()).ToArray();   // rain falls during the hour
            var rain = plot.Add.Bars(midHours, model.RainMm.ToArray());
            rain.LegendText = "Rain (mm)";
            rain.Axes.YAxis = plot.Axes.Right;
            rain.Color = Colors.SteelBlue;
            foreach (var bar in rain.Bars)
            {
                bar.Size = BarShareOfHour / 24;
                bar.LineWidth = 0;
            }

            var temperature = plot.Add.Scatter(xs, model.TemperatureC.ToArray());
            temperature.LegendText = "Temperature (°C)";
            temperature.Color = Colors.OrangeRed;
            temperature.LineWidth = 2;
            temperature.MarkerSize = 0;

            plot.ShowLegend(Alignment.UpperLeft);
            plot.Axes.AutoScale();
            plot.Axes.SetLimitsY(0, Math.Max(1, model.RainMm.Max() * 1.5), plot.Axes.Right);
        }

        plot.Axes.SetLimitsY(0, 100, _cloudAxis);
        _plot.Refresh();
    }
}

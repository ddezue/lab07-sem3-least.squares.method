using System.Drawing.Drawing2D;
using System.Globalization;

namespace PopulationFit;

internal sealed class FitPlot : Control, IMessageFilter
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    public static readonly Color CurveColor = Color.FromArgb(0, 120, 215);
    public static readonly Color PointColor = Color.FromArgb(166, 77, 16);
    public static readonly Color ForecastColor = Color.FromArgb(104, 62, 146);
    public static Color ColorFor(ModelKind kind) => kind switch
    {
        ModelKind.Linear => CurveColor,
        ModelKind.Quadratic => Color.FromArgb(0, 126, 78),
        ModelKind.Exponential => Color.FromArgb(184, 44, 79),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    private static readonly Color LabelColor = Color.FromArgb(65, 73, 81);
    private const int CurveSegments = 240;
    private const int MouseWheelMessage = 0x020A;
    private const double WheelDelta = 120;
    private const double ZoomStep = 1.6;
    private const double SmallestViewport = 1d / 32;

    private IReadOnlyList<Observation> observations = [];
    private Fit? fit;
    private Fit[] visibleFits = [];
    private double minYear;
    private double maxYear;
    private double minPopulation;
    private double maxPopulation;
    private double viewLeft;
    private double viewTop;
    private double viewSize = 1;
    private Point? dragPoint;

    public FitPlot()
    {
        BackColor = Color.White;
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleName = "График наблюдений, аппроксимации и прогноза";
    }

    public void SetData(IReadOnlyList<Observation> points, Fit? model)
    {
        observations = points;
        fit = null;
        ShowFit(model, []);
    }

    public void ShowFit(Fit? model, Fit[] curves)
    {
        if (model is not null && fit == model && visibleFits.SequenceEqual(curves))
            return;

        fit = model;
        visibleFits = curves;
        if (model is not null)
        {
            double firstYear = model.FirstYear;
            double yearSpan = model.ForecastYear - firstYear;
            double yearPadding = yearSpan * 0.035;
            minYear = firstYear - yearPadding;
            maxYear = model.ForecastYear + yearPadding;

            double low = observations.Min(point => (double)point.Population);
            double high = observations.Max(point => (double)point.Population);
            foreach (Fit curve in curves)
            {
                int endYear = curve == model ? curve.ForecastYear : curve.LastYear;
                for (int i = 0; i <= CurveSegments; i++)
                {
                    double prediction = curve.Predict(firstYear + (endYear - firstYear) * i / CurveSegments);
                    low = Math.Min(low, prediction);
                    high = Math.Max(high, prediction);
                }
            }

            double padding = high == low ? Math.Abs(high) * 0.05 : (high - low) * 0.07;
            padding = Math.Max(padding, Math.Max(1, Math.Max(Math.Abs(low), Math.Abs(high)) * 1e-13));
            minPopulation = low >= 0 ? Math.Max(0, low - padding) : low - padding;
            maxPopulation = high + padding;
        }

        ResetZoom();
    }

    public void ResetZoom()
    {
        Capture = false;
        viewLeft = 0;
        viewTop = 0;
        viewSize = 1;
        Invalidate();
    }

    public void ChangeZoom(int steps) => Zoom(steps, 0.5, 0.5);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Application.AddMessageFilter(this);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Application.RemoveMessageFilter(this);
        base.OnHandleDestroyed(e);
    }

    bool IMessageFilter.PreFilterMessage(ref Message message)
    {
        // Windows может отправить прокрутку выделенной ячейке, пока указатель над графиком.
        if (message.Msg != MouseWheelMessage || message.HWnd == Handle || !Visible ||
            Form.ActiveForm is not Form activeForm || activeForm != FindForm())
            return false;

        long coordinates = message.LParam.ToInt64();
        var screenPoint = new Point(unchecked((short)coordinates), unchecked((short)(coordinates >> 16)));
        int delta = unchecked((short)(message.WParam.ToInt64() >> 16));
        return TryWheelZoom(PointToClient(screenPoint), delta);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (TryWheelZoom(e.Location, e.Delta) && e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }

    private bool TryWheelZoom(Point location, int delta)
    {
        RectangleF area = PlotArea;
        if (fit is null || !area.Contains(location))
            return false;

        Zoom(delta / WheelDelta, (location.X - area.Left) / area.Width, (location.Y - area.Top) / area.Height);
        return true;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || fit is null || !PlotArea.Contains(e.Location))
            return;

        Focus();
        if (viewSize < 1)
        {
            dragPoint = e.Location;
            Capture = true;
            Cursor = Cursors.Hand;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        RectangleF area = PlotArea;
        if (dragPoint is not Point previous || area.Width <= 0 || area.Height <= 0)
            return;

        MoveViewport(viewLeft + (previous.X - e.X) * viewSize / area.Width,
            viewTop + (previous.Y - e.Y) * viewSize / area.Height);
        dragPoint = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        dragPoint = null;
        Cursor = Cursors.Default;
    }

    private void Zoom(double steps, double anchorX, double anchorY)
    {
        if (fit is null)
            return;

        double nextSize = Math.Clamp(viewSize * Math.Pow(ZoomStep, -steps), SmallestViewport, 1);
        double shift = viewSize - nextSize;
        viewSize = nextSize;
        MoveViewport(viewLeft + shift * anchorX, viewTop + shift * anchorY);
    }

    private void MoveViewport(double left, double top)
    {
        viewLeft = Math.Clamp(left, 0, 1 - viewSize);
        viewTop = Math.Clamp(top, 0, 1 - viewSize);
        Invalidate();
    }

    private RectangleF PlotArea
    {
        get
        {
            float scale = DeviceDpi / 96f;
            return RectangleF.FromLTRB(82 * scale, 25 * scale,
                ClientSize.Width - 20 * scale, ClientSize.Height - 41 * scale);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var labelFont = new Font("Segoe UI", 9);
        using var textBrush = new SolidBrush(LabelColor);
        using var dotBrush = new SolidBrush(PointColor);
        float scale = DeviceDpi / 96f;

        if (fit is null)
        {
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString("График появится после расчёта.", labelFont, textBrush, ClientRectangle, center);
            return;
        }

        RectangleF area = PlotArea;
        if (area.Width <= 0 || area.Height <= 0)
            return;

        graphics.DrawString("Число жителей", labelFont, textBrush, area.Left, 4 * scale);
        double rangeX = (maxYear - minYear) * viewSize;
        double rangeY = (maxPopulation - minPopulation) * viewSize;
        double left = minYear + (maxYear - minYear) * viewLeft;
        double top = maxPopulation - (maxPopulation - minPopulation) * viewTop;
        float X(double year) => area.Left + (float)((year - left) / rangeX * area.Width);
        float Y(double population) => area.Top + (float)((top - population) / rangeY * area.Height);

        using var gridPen = new Pen(Color.FromArgb(232, 235, 238), scale);
        using var axisPen = new Pen(Color.FromArgb(185, 192, 199), scale);
        using var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        using var centerTop = new StringFormat { Alignment = StringAlignment.Center };
        double yStep = NiceStep(rangeY / Math.Clamp(area.Height / (38 * scale), 2, 9));
        for (double tick = Math.Ceiling((top - rangeY) / yStep); tick * yStep <= top; tick++)
        {
            double value = tick * yStep;
            float y = Y(value);
            graphics.DrawLine(gridPen, area.Left, y, area.Right, y);
            graphics.DrawString(FormatTick(value, yStep), labelFont, textBrush, area.Left - 6 * scale, y, right);
        }

        double tickWidth = (rangeX < 6 ? 58 : 36) * scale;
        double xStep = NiceStep(rangeX / Math.Clamp(area.Width / tickWidth, 2, 14));
        for (double tick = Math.Ceiling(left / xStep); tick * xStep <= left + rangeX; tick++)
        {
            double value = tick * xStep;
            float x = X(value);
            graphics.DrawLine(gridPen, x, area.Top, x, area.Bottom);
            int decimals = Math.Clamp((int)Math.Ceiling(-Math.Log10(xStep)), 0, 4);
            graphics.DrawString(value.ToString($"F{decimals}", Russian), labelFont, textBrush,
                x, area.Bottom + 4 * scale, centerTop);
        }

        graphics.DrawString("Год", labelFont, textBrush, (area.Left + area.Right) / 2,
            area.Bottom + 21 * scale, centerTop);
        GraphicsState state = graphics.Save();
        graphics.SetClip(area);
        Fit model = fit;
        foreach (Fit curve in visibleFits)
        {
            using var pen = new Pen(ColorFor(curve.Kind), 2.3f * scale);
            pen.DashStyle = curve.Kind switch
            {
                ModelKind.Quadratic => DashStyle.Dash,
                ModelKind.Exponential => DashStyle.Dot,
                _ => DashStyle.Solid
            };
            DrawCurve(curve, pen, curve.FirstYear, curve.LastYear);
        }

        void DrawCurve(Fit curveFit, Pen pen, int startYear, int endYear)
        {
            double from = Math.Max(left, startYear);
            double to = Math.Min(left + rangeX, endYear);
            if (from >= to)
                return;

            var curve = new PointF[CurveSegments + 1];
            for (int i = 0; i <= CurveSegments; i++)
            {
                double year = from + (to - from) * i / CurveSegments;
                curve[i] = new PointF(X(year), Y(curveFit.Predict(year)));
            }
            graphics.DrawLines(pen, curve);
        }

        float radius = 4 * scale;
        foreach (Observation point in observations)
        {
            graphics.FillEllipse(dotBrush, X(point.Year) - radius, Y(point.Population) - radius,
                radius * 2, radius * 2);
        }

        if (visibleFits.Contains(model))
        {
            using var forecastPen = new Pen(ForecastColor, 2.3f * scale) { DashStyle = DashStyle.Dash };
            DrawCurve(model, forecastPen, model.LastYear, model.ForecastYear);
            using var forecastBrush = new SolidBrush(ForecastColor);
            float forecastX = X(model.ForecastYear);
            float forecastY = Y(model.ForecastPopulation);
            float marker = 6 * scale;
            graphics.FillPolygon(forecastBrush,
            [
                new PointF(forecastX, forecastY - marker),
                new PointF(forecastX + marker, forecastY),
                new PointF(forecastX, forecastY + marker),
                new PointF(forecastX - marker, forecastY)
            ]);
        }

        graphics.Restore(state);
        graphics.DrawRectangle(axisPen, area.X, area.Y, area.Width, area.Height);
    }

    private static string FormatTick(double value, double step) => Math.Abs(value) >= 1e9
        ? value.ToString("0.##E+0", Russian)
        : value.ToString($"N{Math.Clamp((int)Math.Ceiling(-Math.Log10(step)), 0, 4)}", Russian);

    private static double NiceStep(double step)
    {
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(step)));
        double normalized = step / magnitude;
        double multiplier = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10;
        return multiplier * magnitude;
    }
}

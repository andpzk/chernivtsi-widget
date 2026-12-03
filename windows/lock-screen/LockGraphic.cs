using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

internal static class LockGraphic
{
    internal const int Width = 576;
    internal const int TrackLeft = 15;
    internal const int TrackWidth = Width - 2 * TrackLeft;
    internal const int TrackHeight = 21;
    internal const int TrackTop = 83;

    internal static byte[] Render(string cells, double minute, string interval, char state)
    {
        using var bitmap = new Bitmap(Width, TrackTop + 71, PixelFormat.Format32bppArgb);
        using var canvas = Graphics.FromImage(bitmap);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var heading = new Font("Segoe UI Semibold", 50, GraphicsUnit.Pixel);
        const int boltSpace = 49;
        var iconSpace = state == '?' ? 0 : boltSpace;
        var groupLeft = (Width - Measure(canvas, interval, heading) - iconSpace) / 2;
        if (iconSpace != 0) DrawBolt(canvas, groupLeft, state == '-');
        var titleX = groupLeft + iconSpace;
        canvas.DrawString(interval, heading, Brushes.White, new PointF(titleX, 1), StringFormat.GenericTypographic);
        using var secondary = new SolidBrush(Color.FromArgb(218, Color.White));

        DrawTrack(canvas, cells, TrackTop, minute);
        using var axis = new Font("Segoe UI", 26, GraphicsUnit.Pixel);
        for (int hour = 0; hour <= 24; hour += 6)
        {
            var text = hour.ToString("00", CultureInfo.InvariantCulture);
            var textSize = Measure(canvas, text, axis);
            var x = TrackLeft + hour * TrackWidth / 24f;
            x = Math.Clamp(x - textSize / 2, TrackLeft, TrackLeft + TrackWidth - textSize);
            canvas.DrawString(text, axis, secondary, new PointF(x, TrackTop + 32), StringFormat.GenericTypographic);
        }
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        return png.ToArray();
    }

    private static void DrawBolt(Graphics canvas, float x, bool crossed)
    {
        using var stroke = new Pen(Color.White, 3.5f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        canvas.DrawPolygon(stroke, new PointF[]
        {
            new(x + 23, 10), new(x + 4, 32), new(x + 17, 32),
            new(x + 13, 49), new(x + 34, 26), new(x + 21, 26)
        });
        if (crossed) canvas.DrawLine(stroke, x + 1, 14, x + 36, 46);
    }

    private static void DrawTrack(Graphics canvas, string cells, int y, double minute)
    {
        using var strip = new GraphicsPath();
        strip.AddArc(TrackLeft, y, TrackHeight, TrackHeight, 90, 180);
        strip.AddArc(TrackLeft + TrackWidth - TrackHeight, y, TrackHeight, TrackHeight, 270, 180);
        strip.CloseFigure();
        var beforeClip = canvas.Save();
        canvas.SetClip(strip);
        using var on = new SolidBrush(Color.FromArgb(230, Color.White));
        using var off = new SolidBrush(Color.FromArgb(64, Color.White));
        using var possible = new Pen(Color.FromArgb(204, Color.White), 2);
        using var unknown = new SolidBrush(Color.FromArgb(94, Color.White));
        for (int slot = 0; slot < cells.Length;)
        {
            int end = slot + 1;
            while (end < cells.Length && cells[end] == cells[slot]) end++;
            float left = TrackLeft + slot * TrackWidth / 48f;
            float right = TrackLeft + end * TrackWidth / 48f;
            if (cells[slot] == '+' || cells[slot] == '-')
                canvas.FillRectangle(cells[slot] == '+' ? on : off, left, y, right - left, TrackHeight);
            else if (cells[slot] == '~')
            {
                var beforeHatch = canvas.Save();
                canvas.IntersectClip(new RectangleF(left, y, right - left, TrackHeight));
                for (float x = left; x < right + TrackHeight; x += 8)
                    canvas.DrawLine(possible, x, y, x - TrackHeight, y + TrackHeight);
                canvas.Restore(beforeHatch);
            }
            else
            {
                for (float x = left + 2; x < right - 2; x += 8)
                    canvas.FillEllipse(unknown, x, y + (TrackHeight - 4) / 2f, 4, 4);
            }
            slot = end;
        }
        canvas.Restore(beforeClip);
        var marker = TrackLeft + (float)Math.Clamp(minute / 1440, 0, 1) * TrackWidth;
        canvas.FillRectangle(Brushes.White, marker - 2, y - 6, 4, TrackHeight + 16);
        canvas.FillEllipse(Brushes.White, marker - 4.5f, y - 12, 9, 9);
    }

    private static float Measure(Graphics canvas, string text, Font font) =>
        canvas.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
}

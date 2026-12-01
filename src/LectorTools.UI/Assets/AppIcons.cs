using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace LectorTools.UI.Assets;

/// <summary>
/// Renders crisp vector icons via GDI+ so Lector Tools runs as a self-contained single-file
/// executable without external icon or image files on disk.
/// </summary>
internal static class AppIcons
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateApplicationIcon(int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var rect = new Rectangle(1, 1, size - 2, size - 2);
            using GraphicsPath bgPath = CreateRoundedRectangle(rect, size / 5);
            using var bgBrush = new SolidBrush(Color.FromArgb(30, 64, 175));
            g.FillPath(bgBrush, bgPath);

            // Stylized open lectionary book
            using var pen = new Pen(Color.White, Math.Max(1.8f, size / 14f))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            float pad = size * 0.23f;
            float midX = size / 2f;
            float topY = size * 0.28f;
            float botY = size * 0.74f;

            g.DrawLine(pen, midX, topY + 2, midX, botY);
            g.DrawLine(pen, pad, topY, midX, topY + 2);
            g.DrawLine(pen, size - pad, topY, midX, topY + 2);
            g.DrawLine(pen, pad, topY, pad, botY - 2);
            g.DrawLine(pen, size - pad, topY, size - pad, botY - 2);
            g.DrawLine(pen, pad, botY - 2, midX, botY);
            g.DrawLine(pen, size - pad, botY - 2, midX, botY);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using Icon temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public static void DrawCalculatorIcon(Graphics g, Rectangle bounds, Color strokeColor, Color accentFill)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using GraphicsPath badgePath = CreateRoundedRectangle(bounds, 12);
        using (var fill = new SolidBrush(accentFill))
        {
            g.FillPath(fill, badgePath);
        }

        int insetX = bounds.Width / 4;
        int insetY = bounds.Height / 5;
        var calcRect = new Rectangle(
            bounds.X + insetX,
            bounds.Y + insetY,
            bounds.Width - insetX * 2,
            bounds.Height - insetY * 2);

        using var pen = new Pen(strokeColor, 2f) { LineJoin = LineJoin.Round };
        using GraphicsPath bodyPath = CreateRoundedRectangle(calcRect, 4);
        g.DrawPath(pen, bodyPath);

        // Display screen
        var screenRect = new Rectangle(
            calcRect.X + 4,
            calcRect.Y + 4,
            Math.Max(6, calcRect.Width - 8),
            Math.Max(4, calcRect.Height / 4));
        g.DrawRectangle(pen, screenRect);

        // Keypad dots
        using var dotBrush = new SolidBrush(strokeColor);
        int startY = screenRect.Bottom + 5;
        int availH = calcRect.Bottom - startY - 4;
        int rows = 2;
        int cols = 3;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                float cx = calcRect.X + 5 + c * ((calcRect.Width - 10f) / (cols - 1f));
                float cy = startY + r * Math.Max(4f, availH / 1.8f);
                g.FillEllipse(dotBrush, cx - 1.6f, cy - 1.6f, 3.2f, 3.2f);
            }
        }
    }

    public static void DrawCalendarIcon(Graphics g, Rectangle bounds, Color strokeColor, Color accentFill)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using GraphicsPath badgePath = CreateRoundedRectangle(bounds, 12);
        using (var fill = new SolidBrush(accentFill))
        {
            g.FillPath(fill, badgePath);
        }

        int insetX = bounds.Width / 5;
        int insetY = bounds.Height / 4;
        var calRect = new Rectangle(
            bounds.X + insetX,
            bounds.Y + insetY,
            bounds.Width - insetX * 2,
            bounds.Height - insetY * 2 + 2);

        using var pen = new Pen(strokeColor, 2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        using GraphicsPath bodyPath = CreateRoundedRectangle(calRect, 4);
        g.DrawPath(pen, bodyPath);

        // Calendar rings and header divider
        int ringOffset = calRect.Width / 4;
        g.DrawLine(pen, calRect.Left + ringOffset, calRect.Top - 3, calRect.Left + ringOffset, calRect.Top + 3);
        g.DrawLine(pen, calRect.Right - ringOffset, calRect.Top - 3, calRect.Right - ringOffset, calRect.Top + 3);

        int headerLineY = calRect.Top + calRect.Height / 3;
        g.DrawLine(pen, calRect.Left, headerLineY, calRect.Right, headerLineY);
    }

    public static GraphicsPath CreateRoundedRectangle(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        var arc = new Rectangle(rect.Location, new Size(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = rect.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }
}

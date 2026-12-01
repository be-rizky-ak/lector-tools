using System.ComponentModel;
using System.Drawing.Drawing2D;
using LectorTools.UI.Assets;

namespace LectorTools.UI.Controls;

internal enum ModuleCardIconKind
{
    Calculator,
    Calendar
}

/// <summary>
/// Custom-painted, DPI-aware dashboard card representing an application module.
/// Supports active interactive cards as well as disabled "Coming Soon" placeholder cards.
/// </summary>
internal sealed class ModuleCardControl : Control
{
    private bool _isHovered;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Title { get; set; } = string.Empty;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Subtitle { get; set; } = string.Empty;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? BadgeText { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? ActionPrompt { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ModuleCardIconKind IconKind { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsModuleEnabled { get; set; } = true;

    public event EventHandler? CardActivated;

    public ModuleCardControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint |
            ControlStyles.Selectable,
            true);

        Size = new Size(340, 210);
        Margin = new Padding(12);
    }

    public void ApplyInteractiveState()
    {
        Enabled = IsModuleEnabled;
        TabStop = IsModuleEnabled;
        Cursor = IsModuleEnabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (IsModuleEnabled)
        {
            _isHovered = true;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_isHovered)
        {
            _isHovered = false;
            Invalidate();
        }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (IsModuleEnabled)
        {
            CardActivated?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsModuleEnabled && e.KeyCode is Keys.Enter or Keys.Space)
        {
            CardActivated?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Color.FromArgb(243, 244, 246));

        float scale = DeviceDpi / 96f;
        int pad = (int)Math.Round(22 * scale);
        int radius = (int)Math.Round(12 * scale);

        var cardRect = new Rectangle(2, 2, Width - 5, Height - 5);

        Color cardBack = !IsModuleEnabled
            ? Color.FromArgb(237, 239, 242)
            : _isHovered
                ? Color.FromArgb(248, 250, 255)
                : Color.White;

        Color borderColor = !IsModuleEnabled
            ? Color.FromArgb(209, 213, 219)
            : (_isHovered || Focused)
                ? Color.FromArgb(37, 99, 235)
                : Color.FromArgb(218, 223, 230);

        float borderWidth = (IsModuleEnabled && (_isHovered || Focused)) ? 2f : 1.2f;

        using (GraphicsPath cardPath = AppIcons.CreateRoundedRectangle(cardRect, radius))
        {
            using (var brush = new SolidBrush(cardBack))
            {
                g.FillPath(brush, cardPath);
            }

            using (var pen = new Pen(borderColor, borderWidth))
            {
                g.DrawPath(pen, cardPath);
            }
        }

        // Icon badge
        int iconSize = (int)Math.Round(48 * scale);
        var iconBounds = new Rectangle(cardRect.Left + pad, cardRect.Top + pad, iconSize, iconSize);
        Color iconStroke = IsModuleEnabled
            ? Color.FromArgb(30, 64, 175)
            : Color.FromArgb(140, 148, 160);
        Color iconBg = IsModuleEnabled
            ? Color.FromArgb(219, 234, 254)
            : Color.FromArgb(224, 227, 232);

        if (IconKind == ModuleCardIconKind.Calculator)
        {
            AppIcons.DrawCalculatorIcon(g, iconBounds, iconStroke, iconBg);
        }
        else
        {
            AppIcons.DrawCalendarIcon(g, iconBounds, iconStroke, iconBg);
        }

        // Optional status pill badge (e.g., "Coming Soon")
        if (!string.IsNullOrWhiteSpace(BadgeText))
        {
            using var badgeFont = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold);
            Size textSize = TextRenderer.MeasureText(g, BadgeText, badgeFont);
            int pillW = textSize.Width + (int)Math.Round(16 * scale);
            int pillH = textSize.Height + (int)Math.Round(8 * scale);
            var pillRect = new Rectangle(
                cardRect.Right - pad - pillW,
                cardRect.Top + pad + (int)Math.Round(4 * scale),
                pillW,
                pillH);

            using GraphicsPath pillPath = AppIcons.CreateRoundedRectangle(pillRect, pillH / 2);
            using var pillBrush = new SolidBrush(Color.FromArgb(223, 227, 233));
            g.FillPath(pillBrush, pillPath);

            TextRenderer.DrawText(
                g,
                BadgeText,
                badgeFont,
                pillRect,
                Color.FromArgb(95, 104, 118),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        // Title
        Color titleColor = IsModuleEnabled
            ? Color.FromArgb(17, 24, 39)
            : Color.FromArgb(115, 123, 136);
        Color subtitleColor = IsModuleEnabled
            ? Color.FromArgb(75, 85, 99)
            : Color.FromArgb(142, 150, 162);

        int titleTop = iconBounds.Bottom + (int)Math.Round(16 * scale);
        var titleRect = new Rectangle(
            cardRect.Left + pad,
            titleTop,
            cardRect.Width - pad * 2,
            (int)Math.Round(28 * scale));

        using (var titleFont = new Font("Segoe UI Semibold", 13f, FontStyle.Bold))
        {
            TextRenderer.DrawText(
                g,
                Title,
                titleFont,
                titleRect,
                titleColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        // Subtitle
        int subTop = titleRect.Bottom + (int)Math.Round(4 * scale);
        var subRect = new Rectangle(
            cardRect.Left + pad,
            subTop,
            cardRect.Width - pad * 2,
            (int)Math.Round(44 * scale));

        using (var subFont = new Font("Segoe UI", 9.5f, FontStyle.Regular))
        {
            TextRenderer.DrawText(
                g,
                Subtitle,
                subFont,
                subRect,
                subtitleColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak);
        }

        // Bottom call-to-action prompt on enabled cards
        if (IsModuleEnabled && !string.IsNullOrWhiteSpace(ActionPrompt))
        {
            var actionRect = new Rectangle(
                cardRect.Left + pad,
                cardRect.Bottom - pad - (int)Math.Round(18 * scale),
                cardRect.Width - pad * 2,
                (int)Math.Round(22 * scale));

            using var actionFont = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
            TextRenderer.DrawText(
                g,
                ActionPrompt,
                actionFont,
                actionRect,
                Color.FromArgb(37, 99, 235),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }
}

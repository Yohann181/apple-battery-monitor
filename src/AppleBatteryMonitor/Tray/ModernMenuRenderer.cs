using System.Drawing.Drawing2D;
using AppleBatteryMonitor.Platform;

namespace AppleBatteryMonitor.Tray;

/// <summary>
/// Context menu drawn like Windows 11 menus: rounded highlight, generous padding, light or dark
/// palette, no legacy gradients or image margin.
/// </summary>
internal sealed class ModernMenuRenderer : ToolStripRenderer
{
    private readonly bool _dark;

    public ModernMenuRenderer(bool dark)
    {
        _dark = dark;
    }

    public Color Background => _dark ? Color.FromArgb(44, 44, 46) : Color.FromArgb(249, 249, 251);

    private Color Border => _dark ? Color.FromArgb(70, 70, 74) : Color.FromArgb(222, 222, 226);

    private Color Highlight => _dark ? Color.FromArgb(62, 62, 66) : Color.FromArgb(232, 232, 236);

    private Color Text => _dark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);

    private Color SecondaryText => _dark ? Color.FromArgb(152, 152, 159) : Color.FromArgb(110, 110, 115);

    private Color Separator => _dark ? Color.FromArgb(66, 66, 70) : Color.FromArgb(226, 226, 230);

    /// <summary>Applies the style to a menu (call before showing it).</summary>
    public void Apply(ContextMenuStrip menu)
    {
        menu.Renderer = this;
        menu.BackColor = Background;
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = false;
        menu.Padding = new Padding(4, 5, 4, 5);
        menu.Font ??= new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        if (menu.Font.Name != "Segoe UI")
        {
            menu.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        }
        foreach (ToolStripItem item in menu.Items)
        {
            item.Padding = item is ToolStripSeparator ? Padding.Empty : new Padding(8, 5, 18, 5);
            item.ForeColor = Text;
        }

        if (menu.IsHandleCreated)
        {
            RoundCorners(menu.Handle);
        }

        // The dropdown window can be recreated (DPI change…): style it every time.
        menu.HandleCreated -= OnHandleCreated;
        menu.HandleCreated += OnHandleCreated;
    }

    private void OnHandleCreated(object? sender, EventArgs e)
    {
        if (sender is Control control)
        {
            RoundCorners(control.Handle);
        }
    }

    private void RoundCorners(nint handle)
    {
        if (!SystemTheme.IsWindows11)
        {
            return;
        }

        var preference = 3; // DWMWCP_ROUNDSMALL, like the system menus
        Win32.DwmSetWindowAttribute(handle, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        var border = ColorTranslator.ToWin32(Border);
        Win32.DwmSetWindowAttribute(handle, Win32.DWMWA_BORDER_COLOR, ref border, sizeof(int));
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Background);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (SystemTheme.IsWindows11)
        {
            return; // DWM draws the rounded border
        }

        using var pen = new Pen(Border);
        var r = e.AffectedBounds;
        e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled)
        {
            return;
        }

        var bounds = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = RoundedRect(bounds, 5);
        using var brush = new SolidBrush(Highlight);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Text : SecondaryText;
        e.TextFormat |= TextFormatFlags.EndEllipsis;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var y = e.Item.Height / 2;
        using var pen = new Pen(Separator);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        // Check marks are not used in this menu.
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

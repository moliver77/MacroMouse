using System.Drawing;

sealed class ToolbarIcon : Button
{
    bool active;
    [System.ComponentModel.DefaultValue(false)] internal bool Active { get => active; set { active = value; Invalidate(); } }
    protected override void OnPaint(PaintEventArgs e) => Draw(this, e.Graphics, ShowFocusCues);
    internal static void Draw(ButtonBase b, Graphics g, bool focus)
    {
        bool hover = b.Enabled && b.ClientRectangle.Contains(b.PointToClient(Cursor.Position));
        var fill = b.BackColor;
        if (hover) fill = fill.GetBrightness() < 0.5 ? ControlPaint.Light(fill, .12f) : ControlPaint.Dark(fill, .04f);
        g.Clear(fill);
        ControlPaint.DrawBorder(g, b.ClientRectangle, b.FlatAppearance.BorderColor, ButtonBorderStyle.Solid);
        var ink = b.Enabled || b is CheckBox { Checked: true } ? b.ForeColor : SystemColors.GrayText;
        if (b is ToolbarIcon icon && b.Text is "\uE7C8" or "\uE768")
        {
            var state = g.Save();
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TranslateTransform(b.Width / 2f, b.Height / 2f);
            g.ScaleTransform(b.Width / 30f, b.Height / 30f);
            bool circle = b.Text == "\uE7C8";
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            if (circle) path.AddEllipse(-6.5f, -6.5f, 13, 13);
            else path.AddPolygon(new PointF[] { new(-4.5f, -7), new(6.5f, 0), new(-4.5f, 7) });
            if (icon.Active)
            {
                using var brush = new SolidBrush(circle ? Color.FromArgb(237, 46, 51) : b.ForeColor);
                g.FillPath(brush, path);
            }
            using var pen = new Pen(icon.Active ? Color.White : ink, icon.Active ? 1.25f : 1.2f);
            pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
            g.DrawPath(pen, path);
            g.Restore(state);
        }
        else TextRenderer.DrawText(g, b.Text, b.Font, b.ClientRectangle, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (focus && b.Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(b.ClientRectangle, -3, -3), ink, fill);
    }
}
sealed class RepeatToggle : CheckBox
{
    protected override void OnPaint(PaintEventArgs e) => ToolbarIcon.Draw(this, e.Graphics, ShowFocusCues);
}

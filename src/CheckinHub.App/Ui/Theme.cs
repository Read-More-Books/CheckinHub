using System.Drawing.Drawing2D;

namespace CheckinHub.App.Ui;

internal static class Theme
{
    public static readonly Color Background = ColorTranslator.FromHtml("#F3F5FA");
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = ColorTranslator.FromHtml("#E3E7EF");
    public static readonly Color TextPrimary = ColorTranslator.FromHtml("#111827");
    public static readonly Color TextSecondary = ColorTranslator.FromHtml("#6B7280");
    public static readonly Color TextMuted = ColorTranslator.FromHtml("#9CA3AF");
    public static readonly Color Accent = ColorTranslator.FromHtml("#2563EB");
    public static readonly Color AccentHover = ColorTranslator.FromHtml("#1D4ED8");
    public static readonly Color Success = ColorTranslator.FromHtml("#15803D");
    public static readonly Color Info = ColorTranslator.FromHtml("#1D4ED8");
    public static readonly Color Danger = ColorTranslator.FromHtml("#DC2626");
    public static readonly Color HoverSurface = ColorTranslator.FromHtml("#F1F3F9");

    public static readonly Font BaseFont = new("Microsoft YaHei UI", 9F);
    public static readonly Font SmallFont = new("Microsoft YaHei UI", 8.25F);
    public static readonly Font SectionFont = new("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
    public static readonly Font TitleFont = new("Microsoft YaHei UI", 17F, FontStyle.Bold);

    public static Font MonoFont => new("Consolas", 8.25F);

    public enum ButtonKind
    {
        Primary,
        Secondary,
        Danger,
    }

    public static Button CreateButton(string text, ButtonKind kind)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = false,
            Height = 32,
            Width = 96,
            FlatStyle = FlatStyle.Flat,
            Font = BaseFont,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            BackColor = kind switch
            {
                ButtonKind.Primary => Accent,
                ButtonKind.Danger => Surface,
                _ => Surface,
            },
            ForeColor = kind switch
            {
                ButtonKind.Primary => Color.White,
                ButtonKind.Danger => Danger,
                _ => TextPrimary,
            },
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = kind switch
        {
            ButtonKind.Primary => Accent,
            ButtonKind.Danger => ColorTranslator.FromHtml("#F3B4B4"),
            _ => Border,
        };
        button.FlatAppearance.MouseOverBackColor = kind switch
        {
            ButtonKind.Primary => AccentHover,
            ButtonKind.Danger => ColorTranslator.FromHtml("#FEF2F2"),
            _ => HoverSurface,
        };
        button.FlatAppearance.MouseDownBackColor = button.FlatAppearance.MouseOverBackColor;
        return button;
    }

    public static void StyleListView(ListView listView)
    {
        listView.BorderStyle = BorderStyle.None;
        listView.View = View.Details;
        listView.FullRowSelect = true;
        listView.MultiSelect = false;
        listView.HideSelection = false;
        listView.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        listView.BackColor = Surface;
        listView.ForeColor = TextPrimary;
        listView.Font = BaseFont;
        listView.GridLines = false;
        listView.SmallImageList = new ImageList { ImageSize = new Size(1, 26) };
    }

    public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (radius <= 1)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var diameter = radius * 2;
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void DrawCard(Graphics g, Rectangle bounds, Color fill, Color border, int radius)
    {
        using var path = RoundedRect(new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 2, bounds.Height - 2), radius);
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        using var pen = new Pen(border);
        g.DrawPath(pen, path);
    }
}

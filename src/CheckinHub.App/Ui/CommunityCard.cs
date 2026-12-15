using System.Drawing.Drawing2D;
using CheckinHub.Core.Models;

namespace CheckinHub.App.Ui;

internal sealed class CommunityCard : Control
{
    private bool _selected;
    private bool _hover;
    private int _accountCount;

    public CommunityCard(Community community)
    {
        Community = community;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 68;
        Cursor = Cursors.Hand;
        Font = Theme.BaseFont;
        BackColor = Theme.Surface;
    }

    public Community Community { get; }

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;
            _selected = value;
            Invalidate();
        }
    }

    public int AccountCount
    {
        get => _accountCount;
        set
        {
            if (_accountCount == value)
                return;
            _accountCount = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Surface);

        var accent = ColorTranslator.FromHtml(Community.AccentHex());
        var bounds = new Rectangle(8, 4, Width - 16, Height - 8);
        var fill = _selected
            ? Blend(Color.White, accent, 0.08f)
            : _hover ? Theme.HoverSurface : Theme.Surface;
        var border = _selected ? accent : Theme.Border;

        Theme.DrawCard(g, bounds, fill, border, 10);

        using (var accentBrush = new SolidBrush(accent))
        {
            using var bar = Theme.RoundedRect(new Rectangle(bounds.X + 10, bounds.Y + 16, 4, bounds.Height - 32), 2);
            g.FillPath(accentBrush, bar);
        }

        using (var titleBrush = new SolidBrush(Theme.TextPrimary))
        using (var subBrush = new SolidBrush(Theme.TextSecondary))
        {
            g.DrawString(Community.DisplayName(), new Font(Theme.BaseFont.FontFamily, 10.5F, FontStyle.Bold),
                titleBrush, bounds.X + 24, bounds.Y + 11);
            g.DrawString(Community.Subtitle(), Theme.SmallFont, subBrush, bounds.X + 24, bounds.Y + 36);
        }

        var badgeText = _accountCount.ToString();
        var badgeSize = TextRenderer.MeasureText(badgeText, Theme.SmallFont);
        var badgeWidth = Math.Max(22, badgeSize.Width + 12);
        var badgeRect = new Rectangle(bounds.Right - badgeWidth - 14, bounds.Y + bounds.Height / 2 - 10, badgeWidth, 20);
        using (var badgeBrush = new SolidBrush(_accountCount > 0 ? Blend(Color.White, accent, 0.18f) : ColorTranslator.FromHtml("#F1F3F9")))
        using (var badgeTextBrush = new SolidBrush(_accountCount > 0 ? accent : Theme.TextMuted))
        {
            using var badgePath = Theme.RoundedRect(badgeRect, 10);
            g.FillPath(badgeBrush, badgePath);
            var textSize = TextRenderer.MeasureText(badgeText, Theme.SmallFont);
            g.DrawString(badgeText, Theme.SmallFont, badgeTextBrush,
                badgeRect.X + (badgeRect.Width - textSize.Width) / 2f,
                badgeRect.Y + (badgeRect.Height - textSize.Height) / 2f);
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    private static Color Blend(Color from, Color to, float ratio)
    {
        return Color.FromArgb(
            (int)(from.R + (to.R - from.R) * ratio),
            (int)(from.G + (to.G - from.G) * ratio),
            (int)(from.B + (to.B - from.B) * ratio));
    }
}

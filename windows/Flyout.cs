using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class Flyout : Form
{
    private const int CardWidth = 400;
    private const int Inset = 18;
    private const int ContentWidth = CardWidth - Inset * 2;
    private const int RegionTitleMaxWidth = 185;
    private const int UpdateRowTop = 40;
    private const int UpdateRowHeight = 25;
    private const int ChartTop = 158;
    private const string DropdownMark = " ▾";
    internal static readonly Color Ink = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(246, 247, 251);
    internal static readonly Color Muted = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(181, 189, 205);
    private static readonly Color Night = Color.FromArgb(11, 18, 28);
    private readonly float dpiScale;
    private readonly bool demo;
    private readonly List<Font> fonts = new List<Font>();
    private readonly ToolTip tips = new ToolTip();
    private readonly ContextMenuStrip groupMenu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
    private readonly ContextMenuStrip regionMenu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
    private readonly Label badge;
    private readonly Label statusBolt;
    private readonly Label checkedAt;
    private readonly Label headline;
    private readonly Label value;
    private readonly Label detail;
    private readonly Font regionFont;
    private readonly Font compactRegionFont;
    private readonly LinkLabel region;
    private readonly LinkLabel groups;
    private readonly GlassButton refresh;
    private readonly Timeline today;
    private readonly Timeline tomorrow;

    internal RegionSelection Selection { get; private set; }
    internal event EventHandler SelectionChanged;
    internal event EventHandler RefreshRequested;
    internal bool CanRefresh { set { refresh.Enabled = value; } }

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForSystem();

    internal Flyout(bool demo, Icon icon, RegionSelection selection)
    {
        this.demo = demo;
        Selection = selection;
        dpiScale = GetDpiForSystem() / 96f;
        SuspendLayout();
        Text = demo ? Widget.AppName + " · Демонстрація" : Widget.AppName;
        Icon = icon;
        BackColor = Night;
        ForeColor = Ink;
        Font = MakeFont("Segoe UI", 9);
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;

        regionFont = MakeFont("Segoe UI Semibold", 10.5f);
        compactRegionFont = MakeFont("Segoe UI Semibold", 9.5f);
        region = AddMenuText(regionFont, 13, 27);
        region.LinkClicked += delegate
        {
            ClearMenu(regionMenu);
            foreach (var profile in RegionProfile.All)
            {
                var item = new ToolStripMenuItem(profile.Name) { ForeColor = Ink, Checked = profile == Selection.Region };
                FillGroups(item.DropDownItems, profile);
                regionMenu.Items.Add(item);
            }
            regionMenu.Show(region, new Point(0, region.Height + Px(4)));
        };
        groups = AddMenuText(Font, UpdateRowTop, UpdateRowHeight);
        groups.LinkClicked += delegate
        {
            ClearMenu(groupMenu);
            FillGroups(groupMenu.Items, Selection.Region);
            groupMenu.Show(groups, new Point(0, groups.Height + Px(4)));
        };
        var renderer = new ToolStripProfessionalRenderer(new GlassMenuColors());
        groupMenu.Renderer = regionMenu.Renderer = renderer;
        groupMenu.ForeColor = regionMenu.ForeColor = Ink;
        UpdateSelection();

        badge = AddLabel("", MakeFont("Segoe UI Semibold", 10), Ink, ContentAlignment.MiddleRight, 157, 16, 225, 23);
        statusBolt = AddLabel("⚡︎", badge.Font, Ink, ContentAlignment.MiddleCenter, 137, 16, 19, 23);
        checkedAt = AddLabel("", Font, Muted, ContentAlignment.MiddleRight, CardWidth - Inset, UpdateRowTop, 0, UpdateRowHeight);
        refresh = AddButton("↻", "Оновити графік", CardWidth - Inset - UpdateRowHeight,
            UpdateRowTop, UpdateRowHeight, UpdateRowHeight);
        refresh.Click += delegate
        {
            var handler = RefreshRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        };
        refresh.Enabled = !demo;

        headline = AddLabel("", MakeFont("Segoe UI", 9.5f), Muted, ContentAlignment.MiddleCenter, Inset, 75, ContentWidth, 20);
        value = AddLabel("", MakeFont("Segoe UI Semibold", 24), Ink, ContentAlignment.MiddleCenter, Inset, 94, ContentWidth, 45);
        detail = AddLabel("", MakeFont("Segoe UI", 9), Muted, ContentAlignment.MiddleCenter, Inset, 136, ContentWidth, 19);

        var axisFont = MakeFont("Segoe UI", 8.5f);
        today = new Timeline("Сьогодні", axisFont, dpiScale);
        tomorrow = new Timeline("Завтра", axisFont, dpiScale);
        Controls.Add(today);
        Controls.Add(tomorrow);
        KeyDown += delegate(object sender, KeyEventArgs args)
        {
            if (args.KeyCode == Keys.Escape && !groupMenu.Visible && !regionMenu.Visible)
            {
                Hide();
                args.SuppressKeyPress = true;
            }
        };
        Deactivate += delegate { if (!groupMenu.Visible && !regionMenu.Visible) Hide(); };
        FormClosing += delegate(object sender, FormClosingEventArgs args)
        {
            if (args.CloseReason != CloseReason.UserClosing) return;
            args.Cancel = true;
            Hide();
        };
        ArrangeCharts(false);
        ResumeLayout(false);
    }

    private int Px(int size) { return (int)Math.Round(size * dpiScale); }

    private Rectangle Box(int x, int y, int width, int height)
    {
        return new Rectangle(Px(x), Px(y), Px(width), Px(height));
    }

    private Font MakeFont(string family, float size)
    {
        var font = new Font(family, size);
        fonts.Add(font);
        return font;
    }

    private Label AddLabel(string text, Font font, Color color, ContentAlignment alignment, int x, int y, int width, int height)
    {
        var label = new Label { Text = text, Font = font, ForeColor = color, TextAlign = alignment, UseMnemonic = false,
            BackColor = Color.Transparent, Bounds = Box(x, y, width, height) };
        Controls.Add(label);
        return label;
    }

    private GlassButton AddButton(string text, string accessible, int x, int y, int width, int height)
    {
        var button = new GlassButton { Text = text, AccessibleName = accessible, Bounds = Box(x, y, width, height) };
        tips.SetToolTip(button, accessible);
        Controls.Add(button);
        return button;
    }

    private LinkLabel AddMenuText(Font font, int y, int height)
    {
        var link = new LinkLabel
        {
            Bounds = Box(Inset, y, 0, height),
            Font = font,
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleLeft,
            LinkBehavior = LinkBehavior.NeverUnderline,
            LinkColor = Ink,
            ActiveLinkColor = Ink,
            VisitedLinkColor = Ink,
            DisabledLinkColor = Ink,
            UseMnemonic = false,
            Enabled = !demo
        };
        Controls.Add(link);
        return link;
    }

    private static void ClearMenu(ContextMenuStrip menu)
    {
        while (menu.Items.Count > 0)
        {
            var item = menu.Items[0];
            menu.Items.RemoveAt(0);
            item.Dispose();
        }
    }

    private void FillGroups(ToolStripItemCollection menu, RegionProfile profile)
    {
        const int rangeSize = 10;
        var items = menu;
        for (int i = 0; i < profile.Groups.Length; i++)
        {
            if (profile.Groups.Length > 20 && i % rangeSize == 0)
            {
                var last = Math.Min(i + rangeSize, profile.Groups.Length) - 1;
                var range = new ToolStripMenuItem(profile.Groups[i] + "–" + profile.Groups[last]) { ForeColor = Ink };
                menu.Add(range);
                items = range.DropDownItems;
            }
            var choice = new RegionSelection(profile, profile.Groups[i]);
            var item = new ToolStripMenuItem("Група " + choice.Group) { ForeColor = Ink, Checked = choice.Key == Selection.Key };
            item.Click += delegate
            {
                if (choice.Key == Selection.Key) return;
                Selection = choice;
                UpdateSelection();
                var handler = SelectionChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            items.Add(item);
        }
    }

    private void UpdateSelection()
    {
        region.Text = Selection.Region.Name + DropdownMark;
        region.AccessibleName = Selection.Region.Name + ". Вибрати місто або область";
        region.Font = regionFont;
        if (region.GetPreferredSize(Size.Empty).Width > Px(RegionTitleMaxWidth))
            region.Font = compactRegionFont;
        region.Width = region.GetPreferredSize(Size.Empty).Width;
        groups.Text = Selection.Group + " група" + DropdownMark;
        groups.AccessibleName = "Група " + Selection.Group + ". Вибрати іншу групу";
        groups.Width = groups.GetPreferredSize(Size.Empty).Width;
    }

    private void ArrangeCharts(bool hasTomorrow)
    {
        const int rowStep = 30;
        const int axisRowHeight = 49;
        today.ShowAxis = !hasTomorrow;
        tomorrow.ShowAxis = true;
        tomorrow.Requested = hasTomorrow;
        today.Bounds = Box(Inset, ChartTop, ContentWidth, hasTomorrow ? rowStep : axisRowHeight);
        tomorrow.Bounds = Box(Inset, ChartTop + rowStep, ContentWidth, axisRowHeight);
        tomorrow.Visible = hasTomorrow;
        ClientSize = new Size(Px(CardWidth), Px(ChartTop + (hasTomorrow ? rowStep : 0) + axisRowHeight + 10));
        Invalidate();
    }

    internal void Present(Schedule.Indicator current, ScheduleDay first, ScheduleDay next, DateTime now, bool loading)
    {
        var badgeText = current.Icon == '+' ? "Є світло" : current.Icon == '-' ? "Відключення" :
            current.Icon == '!' ? "Скоро відключення" : current.Icon == '~' ? "Можливе заживлення" : "Немає даних";
        if (first != null && first.Emergency) badgeText = "Аварійний режим";
        if (loading) badgeText = "Оновлення";
        if (badge.Text != badgeText)
        {
            badge.Text = badgeText;
            var textWidth = TextRenderer.MeasureText(badgeText, badge.Font).Width;
            badge.SetBounds(Px(CardWidth - Inset) - textWidth, badge.Top, textWidth, badge.Height);
            statusBolt.Left = badge.Left - statusBolt.Width - Px(3);
        }
        statusBolt.Visible = !loading && current.Icon != '?';
        statusBolt.ForeColor = SystemInformation.HighContrast ? Ink : Widget.BoltColor(current.Icon);
        badge.ForeColor = current.Icon == '?' || SystemInformation.HighContrast ? Muted : Timeline.ColorFor(current.Icon);
        SetText(headline, loading ? "Чернівціобленерго" : current.Headline);
        SetText(value, loading ? "Оновлюємо графік" : current.Value);
        SetText(detail, loading ? "" : current.Detail);
        detail.ForeColor = current.Icon == '!' && !SystemInformation.HighContrast ? Timeline.ColorFor('!') : Muted;

        var available = first ?? next;
        var checkedLabel = "";
        var checkedDescription = "";
        if (!demo && available != null)
        {
            var time = available.Checked.ToString(available.Checked.Date == now.Date ? "HH:mm" : "dd.MM HH:mm", CultureInfo.InvariantCulture);
            checkedLabel = time;
            checkedDescription = available.Source + " · перевірено " + time;
        }
        if (checkedAt.AccessibleName != checkedDescription)
        {
            checkedAt.AccessibleName = checkedDescription;
            tips.SetToolTip(checkedAt, checkedDescription);
        }
        if (checkedAt.Text != checkedLabel)
        {
            checkedAt.Text = checkedLabel;
            var textWidth = TextRenderer.MeasureText(checkedLabel, checkedAt.Font).Width;
            checkedAt.SetBounds(Px(CardWidth - Inset) - textWidth, checkedAt.Top, textWidth, checkedAt.Height);
            refresh.Left = checkedAt.Left - refresh.Width - (textWidth == 0 ? 0 : Px(4));
        }
        today.UpdateDay(first, now.Date, (int)now.TimeOfDay.TotalMinutes);
        tomorrow.UpdateDay(next, now.Date.AddDays(1), -1);
        if (tomorrow.Requested != (next != null)) ArrangeCharts(next != null);
    }

    private static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    protected override CreateParams CreateParams
    {
        get { var parameters = base.CreateParams; parameters.ClassStyle |= 0x00020000; return parameters; }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        if (dpiScale > 0 && Width > 0 && Height > 0)
            using (var edge = Rounded(new RectangleF(0, 0, Width, Height), Px(23))) Region = new Region(edge);
        base.OnSizeChanged(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        PaintSurface(e.Graphics);
    }

    private void PaintSurface(Graphics canvas)
    {
        var bounds = ClientRectangle;
        if (bounds.Width < 2 || bounds.Height < 2) return;
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        if (SystemInformation.HighContrast) canvas.FillRectangle(SystemBrushes.Window, bounds);
        else
        {
            using (var glass = new LinearGradientBrush(bounds, Night, Night, 39f))
            {
                glass.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, 0.30f, 0.65f, 1f },
                    Colors = new[] { Color.FromArgb(40, 59, 72), Color.FromArgb(19, 29, 43), Night, Color.FromArgb(29, 45, 65) }
                };
                canvas.FillRectangle(glass, bounds);
            }
            using (var reflection = new GraphicsPath())
            {
                reflection.AddEllipse(-bounds.Width * .48f, -bounds.Height * .42f, bounds.Width * 1.48f, bounds.Height * .73f);
                using (var highlight = new PathGradientBrush(reflection))
                {
                    highlight.CenterColor = Color.FromArgb(45, 211, 235, 251);
                    highlight.SurroundColors = new[] { Color.Transparent };
                    canvas.FillPath(highlight, reflection);
                }
            }
        }
        using (var edge = Rounded(new RectangleF(.5f, .5f, bounds.Width - 1f, bounds.Height - 1f), Px(23)))
        using (var stroke = new Pen(SystemInformation.HighContrast ? Ink : Color.FromArgb(66, 207, 226, 246))) canvas.DrawPath(stroke, edge);
    }

    internal static GraphicsPath Rounded(RectangleF bounds, float radius)
    {
        var curve = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        curve.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        curve.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        curve.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        curve.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        curve.CloseFigure();
        return curve;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        tips.Dispose();
        groupMenu.Dispose();
        regionMenu.Dispose();
        foreach (var font in fonts) font.Dispose();
    }

    private sealed class GlassMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return SystemInformation.HighContrast ? SystemColors.Menu : Color.FromArgb(27, 40, 57); } }
        public override Color MenuBorder { get { return Muted; } }
        public override Color MenuItemSelected { get { return SystemInformation.HighContrast ? SystemColors.Menu : Color.FromArgb(56, 76, 99); } }
        public override Color MenuItemBorder { get { return MenuItemSelected; } }
        public override Color CheckBackground { get { return Color.FromArgb(114, 198, 155); } }
        public override Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
        public override Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
        public override Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
    }

    private sealed class GlassButton : Button
    {
        private bool hovered;

        internal GlassButton()
        {
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var canvas = e.Graphics;
            var card = Parent as Flyout;
            if (card != null)
            {
                // Paint only the glass surface. Transparent WinForms buttons can copy nearby controls during redraws.
                var original = canvas.Save();
                canvas.TranslateTransform(-Left, -Top);
                card.PaintSurface(canvas);
                canvas.Restore(original);
            }
            else canvas.Clear(Night);
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(1, 1, Width - 2, Height - 2);
            using (var capsule = Rounded(rect, Height / 2f))
            using (var surface = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Control :
                Color.FromArgb(Enabled && hovered ? 46 : 20, 210, 230, 255)))
            using (var border = new Pen((Focused && ShowFocusCues) || SystemInformation.HighContrast ? Ink : Color.FromArgb(34, 210, 230, 255)))
            {
                canvas.FillPath(surface, capsule);
                canvas.DrawPath(border, capsule);
            }
            var ink = Enabled ? Ink : Muted;
            if (Text == "↻")
            {
                var x = (Width - 1) / 2f;
                var y = (Height - 1) / 2f;
                var radius = Math.Min(Width, Height) * 0.20f;
                using (var arrow = new Pen(ink, radius / 4) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    canvas.DrawArc(arrow, x - radius, y - radius, 2 * radius, 2 * radius, 27, 298);
                using (var tip = new SolidBrush(ink))
                    canvas.FillPolygon(tip, new[] { new PointF(x + 1.11f * radius, y - .16f * radius),
                        new PointF(x + .51f * radius, y - .77f * radius), new PointF(x + 1.1f * radius, y - .91f * radius) });
            }
            else TextRenderer.DrawText(canvas, Text, Font, ClientRectangle, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }
}

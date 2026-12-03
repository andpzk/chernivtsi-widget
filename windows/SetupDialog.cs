using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class SetupDialog : Form
{
    private static readonly Color Background = Color.FromArgb(19, 29, 43);
    private static readonly Color Field = Color.FromArgb(31, 45, 62);
    private static readonly Color Border = Color.FromArgb(61, 79, 99);
    private static readonly Color Accent = Timeline.ColorFor('+');
    private readonly bool highContrast = SystemInformation.HighContrast;
    private readonly float scale = Flyout.GetDpiForSystem() / 96f;
    private readonly TableLayoutPanel layout;
    private readonly Font headingFont;

    internal RegionSelection Selection { get; private set; }

    internal SetupDialog(Func<RegionSelection, bool> saveSelection)
    {
        Text = Widget.AppName;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = highContrast ? SystemColors.Window : Background;
        ForeColor = Flyout.Ink;
        Font = SystemFonts.MessageBoxFont;
        headingFont = new Font(Font.FontFamily, Font.SizeInPoints + 9, FontStyle.Bold);

        layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(Px(20)),
            ColumnCount = 1
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var brand = new Label { Text = Text, AutoSize = true, ForeColor = highContrast ? SystemColors.WindowText : Accent };
        var heading = new Label { Text = "Обери свій графік", AutoSize = true, Font = headingFont };
        var regionLabel = new Label { Text = "&Місто, область або оператор", AutoSize = true };
        var regions = Picker("Місто, область або оператор", "Вибери регіон");
        foreach (var profile in RegionProfile.All) regions.Items.Add(profile.Name);

        var groupLabel = new Label { Text = "&Група відключень", AutoSize = true };
        var groups = Picker("Група відключень", "Вибери групу");
        groups.Enabled = false;
        var hint = new Label { Text = "Номер групи є на сайті оператора.", AutoSize = true, ForeColor = Flyout.Muted };

        var submit = ActionButton("Показати графік", true);
        submit.Enabled = false;
        var cancel = ActionButton("Скасувати", false);
        cancel.DialogResult = DialogResult.Cancel;
        var actions = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2 };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.Controls.Add(submit, 0, 0);
        actions.Controls.Add(cancel, 1, 0);
        submit.Margin = new Padding(0, 0, Px(8), 0);
        cancel.Margin = new Padding(0);

        regions.SelectedIndexChanged += delegate
        {
            groups.SelectedIndex = -1;
            groups.Items.Clear();
            groups.Enabled = regions.SelectedIndex >= 0;
            if (groups.Enabled) groups.Items.AddRange(RegionProfile.All[regions.SelectedIndex].Groups);
        };
        groups.SelectedIndexChanged += delegate { submit.Enabled = groups.SelectedIndex >= 0; };
        submit.Click += delegate
        {
            var selection = new RegionSelection(RegionProfile.All[regions.SelectedIndex], (string)groups.SelectedItem);
            if (!saveSelection(selection))
            {
                MessageBox.Show(this, "Не вдалося зберегти вибір. Спробуй ще раз.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Selection = selection;
            DialogResult = DialogResult.OK;
        };

        AddRow(brand, 4);
        AddRow(heading, 18);
        AddRow(regionLabel, 6);
        AddRow(regions, 14);
        AddRow(groupLabel, 6);
        AddRow(groups, 8);
        AddRow(hint, 16);
        AddRow(actions, 0);
        Controls.Add(layout);
        AcceptButton = submit;
        CancelButton = cancel;
        ActiveControl = regions;
    }

    private int Px(int size) { return (int)Math.Round(size * scale); }

    private void AddRow(Control control, int gap)
    {
        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Margin = new Padding(0, 0, 0, Px(gap));
        layout.Controls.Add(control, 0, row);
    }

    private ComboBox Picker(string name, string placeholder)
    {
        var picker = new ComboBox { AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
        if (highContrast) return picker;

        picker.FlatStyle = FlatStyle.Flat;
        picker.DrawMode = DrawMode.OwnerDrawFixed;
        picker.BackColor = Field;
        picker.ForeColor = Flyout.Ink;
        picker.FontChanged += delegate { picker.ItemHeight = Math.Max(Px(35), picker.Font.Height + Px(12)); };
        picker.ItemHeight = Math.Max(Px(35), Font.Height + Px(12));
        picker.DrawItem += delegate(object sender, DrawItemEventArgs e)
        {
            if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            var selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var brush = new SolidBrush(selected ? Border : Field)) e.Graphics.FillRectangle(brush, e.Bounds);
            var text = e.Index >= 0 ? picker.GetItemText(picker.Items[e.Index]) : placeholder;
            var textBounds = Rectangle.Inflate(e.Bounds, -Px(9), 0);
            TextRenderer.DrawText(e.Graphics, text, picker.Font, textBounds, e.Index >= 0 ? Flyout.Ink : Flyout.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        };
        return picker;
    }

    private Button ActionButton(string text, bool primary)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            Dock = DockStyle.Fill,
            MinimumSize = new Size(Px(primary ? 150 : 96), Px(44)),
            Padding = new Padding(Px(10), Px(5), Px(10), Px(5))
        };
        if (highContrast) return button;

        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = primary ? Accent : Background;
        button.ForeColor = primary ? Background : Flyout.Ink;
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        if (primary)
        {
            button.EnabledChanged += delegate
            {
                button.BackColor = button.Enabled ? Accent : Field;
                button.FlatAppearance.BorderColor = button.Enabled ? Accent : Border;
            };
        }
        return button;
    }

    protected override void OnLoad(EventArgs e)
    {
        var workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        var preferredWidth = Px(420);
        foreach (Control control in layout.Controls)
            if (control is Label) preferredWidth = Math.Max(preferredWidth, control.GetPreferredSize(Size.Empty).Width + layout.Padding.Horizontal);
        var width = Math.Min(preferredWidth, workArea.Width - Px(16));
        foreach (Control control in layout.Controls)
            if (control is Label) control.MaximumSize = new Size(width - layout.Padding.Horizontal, 0);
        ClientSize = new Size(width, ClientSize.Height);
        PerformLayout();
        var height = Math.Min(layout.Height, workArea.Height - Px(16));
        ClientSize = new Size(width, height);
        AutoScroll = layout.Height > height;
        Location = new Point(workArea.Left + (workArea.Width - Width) / 2, workArea.Top + (workArea.Height - Height) / 2);
        base.OnLoad(e);
    }

    protected override CreateParams CreateParams
    {
        get { var parameters = base.CreateParams; parameters.ClassStyle |= 0x00020000; return parameters; }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        if (scale > 0 && Width > 0 && Height > 0)
            using (var edge = Flyout.Rounded(ClientRectangle, Px(20))) Region = new Region(edge);
        base.OnSizeChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var edge = Flyout.Rounded(new RectangleF(.5f, .5f, Width - 1f, Height - 1f), Px(20)))
        using (var stroke = new Pen(highContrast ? SystemColors.WindowText : Border)) e.Graphics.DrawPath(stroke, edge);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) headingFont.Dispose();
    }
}

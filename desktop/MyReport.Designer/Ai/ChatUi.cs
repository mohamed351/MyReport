namespace MyReport.Designer.Ai;

/// <summary>Chat pieces shared by the discovery: message bubbles, clickable chips, and fitting them to the chat's width.</summary>
internal static class ChatUi
{
    /// <summary>A rounded message bubble; its first control is the text label.</summary>
    public static FlowLayoutPanel Bubble(bool mine, string text)
    {
        var p = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(mine ? 40 : 0, 0, mine ? 0 : 40, 10), BackColor = mine ? Theme.AccentSoft : Theme.SurfaceAlt, Tag = mine ? "mine" : "theirs",
        };
        p.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var outside = new Region(new Rectangle(0, 0, p.Width, p.Height));
            using var path = Theme.Rounded(new RectangleF(0, 0, p.Width - 1, p.Height - 1), 10);
            outside.Exclude(path);
            using var bg = new SolidBrush(Theme.Surface);
            e.Graphics.FillRegion(bg, outside);
        };
        p.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = Theme.Text, Font = Theme.Font, BackColor = p.BackColor });
        return p;
    }

    public static Button Chip(string text, Action onClick, bool strong = false)
    {
        var chip = new Button
        {
            Text = text, AutoSize = true, Tag = "keep", FlatStyle = FlatStyle.Flat, Font = Theme.Small, Cursor = Cursors.Hand,
            ForeColor = strong ? Color.White : Theme.AccentHover, BackColor = strong ? Theme.Accent : Theme.AccentSoft,
            Margin = new Padding(0, 0, 6, 6), Padding = new Padding(4, 1, 4, 1), TextAlign = ContentAlignment.MiddleLeft,
        };
        chip.FlatAppearance.BorderColor = strong ? Theme.Accent : Theme.AccentSoftStrong;
        chip.FlatAppearance.MouseOverBackColor = strong ? Theme.AccentHover : Theme.AccentSoftStrong;
        chip.Click += (_, _) => onClick();
        return chip;
    }

    /// <summary>A wrapping row of chips.</summary>
    public static FlowLayoutPanel Chips(Color back) =>
        new() { AutoSize = true, WrapContents = true, FlowDirection = FlowDirection.LeftToRight, BackColor = back, Margin = new Padding(0, 4, 0, 0), Tag = "chips" };

    public static Label Note(string text, Color color, Color back, Font? font = null) =>
        new() { Text = text, AutoSize = true, ForeColor = color, BackColor = back, Font = font ?? Theme.Small, Margin = new Padding(0, 8, 0, 2) };

    /// <summary>Wraps the bubbles' text to the chat's width; mine on the right.</summary>
    public static void Fit(FlowLayoutPanel chat)
    {
        var w = Math.Max(160, chat.ClientSize.Width - chat.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
        chat.SuspendLayout();
        foreach (Control c in chat.Controls)
        {
            if (c.Tag is "chips") { c.MaximumSize = new Size(w, 0); continue; }
            var max = w - c.Margin.Horizontal;
            FitInner(c, max);
            if (c.Tag is "mine") c.Margin = new Padding(Math.Max(40, w - c.PreferredSize.Width), 0, 0, 10);
        }
        chat.ResumeLayout();
        // the bubbles size themselves during that layout, after the chat measured them: measure again for the scroll range
        chat.PerformLayout();
    }

    private static void FitInner(Control parent, int max)
    {
        var inside = max - parent.Padding.Horizontal;
        foreach (Control c in parent.Controls)
        {
            var room = Math.Max(60, inside - c.Margin.Horizontal);
            switch (c)
            {
                case Label l:
                    l.MaximumSize = new Size(room, 0);
                    break;
                case FlowLayoutPanel f:
                    f.MaximumSize = new Size(room, 0);
                    if (f.Tag is "card") f.MinimumSize = new Size(room, 0);
                    FitInner(f, room);
                    break;
            }
        }
    }

    public static void ScrollToEnd(FlowLayoutPanel chat)
    {
        chat.PerformLayout();
        // the scroll range from the bubbles themselves (the panel's own leaves out the last margin and padding)
        var bottom = chat.Controls.Cast<Control>().Select(c => c.Bottom - chat.AutoScrollPosition.Y + c.Margin.Bottom).DefaultIfEmpty(0).Max() + chat.Padding.Bottom;
        chat.AutoScrollMinSize = new Size(0, bottom);
        chat.AutoScrollPosition = new Point(0, Math.Max(0, bottom - chat.ClientSize.Height));
    }

    /// <summary>While streaming: the words, with the JSON shown as a short progress line.</summary>
    public static string StreamingText(string text, string working)
    {
        var i = text.IndexOf("```", StringComparison.Ordinal);
        return i < 0 ? text : text[..i].TrimEnd() + "\n\n" + working;
    }
}

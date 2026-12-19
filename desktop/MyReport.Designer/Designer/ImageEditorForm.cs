using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MyReport.Designer.Rendering;

namespace MyReport.Designer;

/// <summary>Pixel work of the image editor: resize, rotate, remove a background color, trim. Every method returns a new bitmap.</summary>
public static class ImageOps
{
    /// <summary>A 32-bit ARGB copy at the picture's pixel size (ignores the file's DPI).</summary>
    public static Bitmap ToArgb(Image src)
    {
        var b = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        b.SetResolution(96, 96);
        using var g = Graphics.FromImage(b);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
        return b;
    }

    public static Bitmap Resize(Bitmap src, int width, int height)
    {
        width = Math.Clamp(width, 1, 10000);
        height = Math.Clamp(height, 1, 10000);
        var b = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        b.SetResolution(96, 96);
        using var g = Graphics.FromImage(b);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.HighQuality;
        using var wrap = new ImageAttributes();
        wrap.SetWrapMode(WrapMode.TileFlipXY); // no grey halo at the edges
        g.DrawImage(src, new Rectangle(0, 0, width, height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, wrap);
        return b;
    }

    public static Bitmap RotateFlip(Bitmap src, RotateFlipType how)
    {
        var b = (Bitmap)src.Clone();
        b.RotateFlip(how);
        return b;
    }

    private static int[] Read(Bitmap b)
    {
        var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var px = new int[b.Width * b.Height];
            for (var y = 0; y < b.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, px, y * b.Width, b.Width);
            return px;
        }
        finally { b.UnlockBits(data); }
    }

    private static Bitmap Write(int[] px, int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        b.SetResolution(96, 96);
        var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < h; y++) Marshal.Copy(px, y * w, data.Scan0 + y * data.Stride, w);
        }
        finally { b.UnlockBits(data); }
        return b;
    }

    /// <summary>The most common color of the four corners: usually the background.</summary>
    public static Color GuessBackground(Bitmap b)
    {
        var corners = new[] { b.GetPixel(0, 0), b.GetPixel(b.Width - 1, 0), b.GetPixel(0, b.Height - 1), b.GetPixel(b.Width - 1, b.Height - 1) };
        return corners.GroupBy(c => (c.R / 16, c.G / 16, c.B / 16)).OrderByDescending(g => g.Count()).First().First();
    }

    /// <summary>
    /// Makes pixels close to <paramref name="key"/> transparent. <paramref name="tolerance"/> (0–100): how different a color
    /// may be and still go. <paramref name="softness"/> (0–100): a band beyond that which fades out, for smooth edges.
    /// <paramref name="fromEdges"/>: only the area connected to the picture's edges goes (keeps the same color inside, e.g. white
    /// text on a white background inside a logo); otherwise every matching pixel goes.
    /// </summary>
    public static Bitmap RemoveColor(Bitmap src, Color key, int tolerance, int softness, bool fromEdges)
    {
        int w = src.Width, h = src.Height;
        var px = Read(src);
        var t = tolerance * 2.55f;
        var soft = softness * 2.55f;
        float Keep(int argb)
        {
            int r = (argb >> 16) & 0xff, g = (argb >> 8) & 0xff, bl = argb & 0xff;
            float dr = r - key.R, dg = g - key.G, db = bl - key.B;
            var d = MathF.Sqrt((dr * dr + dg * dg + db * db) / 3f);
            if (d <= t) return 0;
            if (soft > 0 && d < t + soft) return (d - t) / soft;
            return 1;
        }

        bool[]? reach = null;
        if (fromEdges)
        {
            reach = new bool[w * h];
            var queue = new Queue<int>();
            void Seed(int i)
            {
                if (reach[i] || Keep(px[i]) >= 1) return;
                reach[i] = true;
                queue.Enqueue(i);
            }
            for (var x = 0; x < w; x++) { Seed(x); Seed((h - 1) * w + x); }
            for (var y = 0; y < h; y++) { Seed(y * w); Seed(y * w + w - 1); }
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                int x = i % w, y = i / w;
                if (x > 0) Seed(i - 1);
                if (x < w - 1) Seed(i + 1);
                if (y > 0) Seed(i - w);
                if (y < h - 1) Seed(i + w);
            }
        }

        for (var i = 0; i < px.Length; i++)
        {
            if (reach != null && !reach[i]) continue;
            var keep = Keep(px[i]);
            if (keep >= 1) continue;
            var a = (px[i] >>> 24) & 0xff;
            var na = (int)Math.Round(a * keep);
            if (na <= 0) { px[i] = 0; continue; }
            // take the background's tint out of a half-transparent edge pixel, so no colored fringe is left
            int Clean(int c, int k) => Math.Clamp((int)Math.Round((c - (1 - keep) * k) / keep), 0, 255);
            int r = Clean((px[i] >> 16) & 0xff, key.R), g = Clean((px[i] >> 8) & 0xff, key.G), b = Clean(px[i] & 0xff, key.B);
            px[i] = (na << 24) | (r << 16) | (g << 8) | b;
        }
        return Write(px, w, h);
    }

    /// <summary>Cuts off fully transparent rows and columns at the edges.</summary>
    public static Bitmap Trim(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        var px = Read(src);
        int left = w, top = h, right = -1, bottom = -1;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (((px[y * w + x] >>> 24) & 0xff) <= 8) continue;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        if (right < 0) return (Bitmap)src.Clone();
        return src.Clone(new Rectangle(left, top, right - left + 1, bottom - top + 1), PixelFormat.Format32bppArgb);
    }

    public static bool HasTransparency(Bitmap b) => Read(b).Any(p => ((p >>> 24) & 0xff) < 255);

    /// <summary>PNG (keeps transparency) or JPEG (smaller for photos without transparency).</summary>
    public static byte[] Encode(Bitmap b, bool jpeg)
    {
        using var ms = new MemoryStream();
        if (jpeg)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
            using var flat = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(flat)) { g.Clear(Color.White); g.DrawImage(b, new Rectangle(0, 0, b.Width, b.Height)); }
            flat.Save(ms, codec, p);
        }
        else b.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    public static string ToDataUrl(Bitmap b, bool jpeg) => $"data:image/{(jpeg ? "jpeg" : "png")};base64,{Convert.ToBase64String(Encode(b, jpeg))}";

    public static string SizeText(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1024d / 1024:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";
}

/// <summary>
/// The picture editor used for every image in a report (image elements, watermark, page background): open a file, change its
/// size, rotate or flip it, make its background transparent, trim the empty edges. The result is stored in the report.
/// </summary>
public sealed class ImageEditorForm : ThemedForm
{
    private Bitmap? _image;
    private readonly Stack<Bitmap> _undo = new();
    private readonly string? _source;     // the value the editor was opened with
    private string? _file;                // a file picked in this session
    private bool _sourceIsJpeg;
    private bool _modified;
    private bool _picking;
    private bool _syncing;

    private readonly ImageCanvas _canvas = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown _w = new() { Minimum = 1, Maximum = 10000, Width = 80 }, _h = new() { Minimum = 1, Maximum = 10000, Width = 80 };
    private readonly CheckBox _keepRatio = new() { Text = "Keep proportions", Checked = true, AutoSize = true };
    private readonly Panel _swatch = new() { Width = 28, Height = 24, BorderStyle = BorderStyle.FixedSingle };
    private readonly TrackBar _tolerance = new() { Minimum = 0, Maximum = 100, Value = 12, TickFrequency = 10, Width = 210, AutoSize = false, Height = 32 };
    private readonly TrackBar _softness = new() { Minimum = 0, Maximum = 50, Value = 8, TickFrequency = 5, Width = 210, AutoSize = false, Height = 32 };
    private readonly Label _tolValue = new() { AutoSize = true }, _softValue = new() { AutoSize = true };
    private readonly RadioButton _edges = new() { Text = "Only the area touching the edges", Checked = true, AutoSize = true };
    private readonly RadioButton _everywhere = new() { Text = "Every pixel of that color", AutoSize = true };
    private readonly Button _pick = new() { Text = "Pick from picture", AutoSize = true };
    private readonly Label _info = new() { Dock = DockStyle.Bottom, Height = 26, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
    private readonly Button _undoButton = new() { Text = "Undo", AutoSize = true };
    private Color _key = Color.White;

    /// <summary>The value to store: unchanged, a file path, or a data: URL. Null = keep the old value.</summary>
    public string? Result { get; private set; }

    public bool HasImage => _image != null;

    public ImageEditorForm(string? current)
    {
        _source = current;
        Text = "Picture";
        Size = new Size(1080, 760);
        MinimumSize = new Size(860, 600);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;

        if (!string.IsNullOrWhiteSpace(current) && !current.Contains('{') && ReportPainter.LoadImage(current) is { } img)
        {
            SetImage(ImageOps.ToArgb(img), false);
            _sourceIsJpeg = current.StartsWith("data:image/jpeg", StringComparison.OrdinalIgnoreCase) || current.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || current.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
        }

        var tools = new Panel { Dock = DockStyle.Right, Width = 310, AutoScroll = true, Padding = new Padding(12, 8, 12, 8), BackColor = Theme.SurfaceAlt };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        tools.Controls.Add(stack);

        Label Section(string text) => new() { Text = text, Font = Theme.Semibold, AutoSize = true, Margin = new Padding(0, 14, 0, 4) };
        Label Hint(string text) => new() { Text = text, ForeColor = Theme.Muted, Font = Theme.Small, AutoSize = true, MaximumSize = new Size(270, 0), Margin = new Padding(0, 0, 0, 4) };
        FlowLayoutPanel Line(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            f.Controls.AddRange(cs);
            return f;
        }
        Button Btn(string text, Action a)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += (_, _) => a();
            return b;
        }

        // open
        var open = Btn("Open another picture…", () => OpenFile());
        stack.Controls.Add(open);

        // size
        stack.Controls.Add(Section("Size"));
        stack.Controls.Add(Line(new Label { Text = "Width", AutoSize = true, Padding = new Padding(0, 5, 0, 0) }, _w, new Label { Text = "Height", AutoSize = true, Padding = new Padding(6, 5, 0, 0) }, _h));
        stack.Controls.Add(_keepRatio);
        stack.Controls.Add(Line(Btn("25%", () => Scale(0.25)), Btn("50%", () => Scale(0.5)), Btn("75%", () => Scale(0.75)), Btn("200%", () => Scale(2))));
        stack.Controls.Add(Line(Btn("Apply size", () => Apply(b => ImageOps.Resize(b, (int)_w.Value, (int)_h.Value)))));
        stack.Controls.Add(Hint("Pixels. A smaller picture makes a smaller report file; about 2× the size it is printed at is enough (300 dpi = 3 px per report pixel)."));
        _w.ValueChanged += (_, _) => SyncRatio(true);
        _h.ValueChanged += (_, _) => SyncRatio(false);

        // rotate
        stack.Controls.Add(Section("Turn"));
        stack.Controls.Add(Line(
            Btn("⟲ Left", () => Apply(b => ImageOps.RotateFlip(b, RotateFlipType.Rotate270FlipNone))),
            Btn("⟳ Right", () => Apply(b => ImageOps.RotateFlip(b, RotateFlipType.Rotate90FlipNone))),
            Btn("⇆ Flip", () => Apply(b => ImageOps.RotateFlip(b, RotateFlipType.RotateNoneFlipX))),
            Btn("⇅ Flip", () => Apply(b => ImageOps.RotateFlip(b, RotateFlipType.RotateNoneFlipY)))));

        // background removal
        stack.Controls.Add(Section("Remove background"));
        stack.Controls.Add(Hint("Click \"Pick from picture\", then click the background color in the picture (it starts with the corners' color)."));
        _swatch.BackColor = _key;
        _pick.Click += (_, _) => { _picking = !_picking; _canvas.Cursor = _picking ? Cursors.Cross : Cursors.Default; _pick.Text = _picking ? "Click the picture…" : "Pick from picture"; };
        stack.Controls.Add(Line(_swatch, _pick));
        stack.Controls.Add(Line(new Label { Text = "Tolerance", AutoSize = true, Width = 70, Padding = new Padding(0, 6, 0, 0) }, _tolValue));
        stack.Controls.Add(_tolerance);
        stack.Controls.Add(Line(new Label { Text = "Soft edge", AutoSize = true, Width = 70, Padding = new Padding(0, 6, 0, 0) }, _softValue));
        stack.Controls.Add(_softness);
        stack.Controls.Add(_edges);
        stack.Controls.Add(_everywhere);
        stack.Controls.Add(Line(Btn("Remove background", RemoveBackground), Btn("Trim edges", () => Apply(ImageOps.Trim))));
        stack.Controls.Add(Hint("Trim edges cuts off the empty (transparent) border, so the picture fills its box."));
        _tolerance.ValueChanged += (_, _) => _tolValue.Text = _tolerance.Value.ToString();
        _softness.ValueChanged += (_, _) => _softValue.Text = _softness.Value.ToString();
        _tolValue.Text = _tolerance.Value.ToString();
        _softValue.Text = _softness.Value.ToString();

        // history
        stack.Controls.Add(Section("History"));
        _undoButton.Click += (_, _) => UndoStep();
        stack.Controls.Add(Line(_undoButton, Btn("Back to the original", ResetAll)));

        _canvas.PixelClicked += (_, p) =>
        {
            if (!_picking || _image == null) return;
            _key = _image.GetPixel(p.X, p.Y);
            if (_key.A == 0) _key = Color.White;
            _swatch.BackColor = Color.FromArgb(255, _key);
            _picking = false;
            _canvas.Cursor = Cursors.Default;
            _pick.Text = "Pick from picture";
        };

        var buttons = Theme.DialogButtons(this);
        AcceptButton = null; // Enter in the number boxes must not close the window
        buttons.Controls.OfType<Button>().First(b => b.DialogResult == DialogResult.OK).Click += (_, _) => Finish();

        Controls.Add(_canvas);
        Controls.Add(_info);
        Controls.Add(tools);
        Controls.Add(buttons);
        Controls.Add(Theme.Header("Picture", "Change the size, turn it, or make the background transparent. The edited picture is stored in the report."));
        UpdateUi();
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.Z) { UndoStep(); e.Handled = true; } };
    }

    /// <summary>Asks for a picture file. False when the user cancels or the file is not a picture.</summary>
    public bool OpenFile()
    {
        using var dlg = new OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff|All files|*.*", Title = "Choose a picture" };
        if (dlg.ShowDialog(Visible ? this : null) != DialogResult.OK) return false;
        try
        {
            using var fs = File.OpenRead(dlg.FileName);
            using var loaded = Image.FromStream(fs);
            if (_image != null) _undo.Push(_image);
            SetImage(ImageOps.ToArgb(loaded), false);
            _file = dlg.FileName;
            _sourceIsJpeg = Path.GetExtension(dlg.FileName).ToLowerInvariant() is ".jpg" or ".jpeg";
            _modified = false;
            UpdateUi();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(Visible ? this : null, "This file can't be opened as a picture.\n\n" + ex.Message, "Picture", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private void SetImage(Bitmap b, bool modified)
    {
        _image = b;
        _canvas.Image = b;
        if (modified) _modified = true;
        if (!modified) { _key = ImageOps.GuessBackground(b); _swatch.BackColor = Color.FromArgb(255, _key); }
        _syncing = true;
        _w.Value = Math.Clamp(b.Width, 1, 10000);
        _h.Value = Math.Clamp(b.Height, 1, 10000);
        _syncing = false;
    }

    private void Apply(Func<Bitmap, Bitmap> op)
    {
        if (_image == null) return;
        UseWaitCursor = true;
        try
        {
            var next = op(_image);
            _undo.Push(_image);
            while (_undo.Count > 20) { var keep = _undo.Reverse().Skip(1).ToList(); _undo.Last().Dispose(); _undo.Clear(); foreach (var k in keep) _undo.Push(k); }
            SetImage(next, true);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Picture", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { UseWaitCursor = false; UpdateUi(); }
    }

    private void RemoveBackground() => Apply(b => ImageOps.RemoveColor(b, _key, _tolerance.Value, _softness.Value, _edges.Checked));

    private void Scale(double f)
    {
        if (_image == null) return;
        Apply(b => ImageOps.Resize(b, (int)Math.Round(b.Width * f), (int)Math.Round(b.Height * f)));
    }

    private void SyncRatio(bool widthChanged)
    {
        if (_syncing || !_keepRatio.Checked || _image == null) return;
        _syncing = true;
        if (widthChanged) _h.Value = Math.Clamp((decimal)Math.Round((double)_w.Value * _image.Height / _image.Width), 1, 10000);
        else _w.Value = Math.Clamp((decimal)Math.Round((double)_h.Value * _image.Width / _image.Height), 1, 10000);
        _syncing = false;
    }

    private void UndoStep()
    {
        if (_undo.Count == 0) return;
        _image?.Dispose();
        SetImage(_undo.Pop(), true);
        UpdateUi();
    }

    private void ResetAll()
    {
        if (_undo.Count == 0) return;
        var first = _undo.Last();
        foreach (var b in _undo) if (b != first) b.Dispose();
        _undo.Clear();
        _image?.Dispose();
        SetImage(first, false);
        _modified = false;
        UpdateUi();
    }

    private bool UseJpeg => _sourceIsJpeg && _image != null && !ImageOps.HasTransparency(_image);

    private void UpdateUi()
    {
        _undoButton.Enabled = _undo.Count > 0;
        if (_image == null) { _info.Text = "No picture. Press \"Open another picture…\"."; return; }
        var size = _modified ? " · saved size about " + ImageOps.SizeText(ImageOps.Encode(_image, UseJpeg).Length) + (UseJpeg ? " (JPEG)" : " (PNG)") : "";
        _info.Text = $"{_image.Width} × {_image.Height} px{size}{(_modified ? " · edited" : "")}";
    }

    private void Finish()
    {
        if (_image == null) { Result = null; return; }
        if (_modified) { Result = ImageOps.ToDataUrl(_image, UseJpeg); return; }
        if (_file == null) { Result = _source; return; } // nothing changed
        var embed = MessageBox.Show(this,
            "Store the picture inside the report?\n\nYes: the report file contains the picture (works everywhere, also on the web).\nNo: the report keeps the file path.",
            "Picture", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (embed == DialogResult.Cancel) { DialogResult = DialogResult.None; return; }
        if (embed == DialogResult.No) { Result = _file; return; }
        var ext = Path.GetExtension(_file).TrimStart('.').ToLowerInvariant();
        var mime = ext switch { "jpg" or "jpeg" => "image/jpeg", "gif" => "image/gif", "bmp" => "image/bmp", "png" => "image/png", _ => "" };
        Result = mime == "" ? ImageOps.ToDataUrl(_image, false) : $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(_file))}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var b in _undo) b.Dispose();
            _undo.Clear();
            _image?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Shows a picture fitted in the window over a checkerboard (so transparent parts are visible).</summary>
internal sealed class ImageCanvas : Control
{
    private Image? _image;
    public event EventHandler<Point>? PixelClicked;

    public ImageCanvas()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Canvas;
    }

    public Image? Image
    {
        get => _image;
        set { _image = value; Invalidate(); }
    }

    private RectangleF ImageRect()
    {
        if (_image == null) return RectangleF.Empty;
        var area = new RectangleF(16, 16, Math.Max(1, Width - 32), Math.Max(1, Height - 32));
        var s = Math.Min(4f, Math.Min(area.Width / _image.Width, area.Height / _image.Height));
        var w = _image.Width * s;
        var h = _image.Height * s;
        return new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_image == null) return;
        var r = ImageRect();
        using (var light = new SolidBrush(Color.White))
        using (var dark = new SolidBrush(Color.FromArgb(226, 229, 234)))
        {
            g.FillRectangle(light, r);
            var state = g.Save();
            g.SetClip(r);
            const int cell = 10;
            for (var y = (int)r.Top; y < r.Bottom; y += cell)
            for (var x = (int)r.Left; x < r.Right; x += cell)
                if ((((x - (int)r.Left) / cell) + ((y - (int)r.Top) / cell)) % 2 == 1) g.FillRectangle(dark, x, y, cell, cell);
            g.Restore(state);
        }
        g.InterpolationMode = r.Width > _image.Width * 1.5f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_image, r);
        using var pen = new Pen(Theme.BorderStrong);
        g.DrawRectangle(pen, r.X - 1, r.Y - 1, r.Width + 1, r.Height + 1);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_image == null) return;
        var r = ImageRect();
        if (!r.Contains(e.Location)) return;
        var x = (int)((e.X - r.X) * _image.Width / r.Width);
        var y = (int)((e.Y - r.Y) * _image.Height / r.Height);
        PixelClicked?.Invoke(this, new Point(Math.Clamp(x, 0, _image.Width - 1), Math.Clamp(y, 0, _image.Height - 1)));
    }
}

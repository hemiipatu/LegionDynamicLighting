using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LegionLightingProfiles;

/// <summary>How the editor picks light or dark.</summary>
internal enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>One set of window colours.</summary>
internal sealed record Palette(
    bool IsDark, Color Window, Color Panel, Color Raised, Color RaisedHover, Color Line, Color Text, Color Muted);

/// <summary>
/// The editor's look, following Windows 11: its light and dark colours, the system
/// accent colour, small corners on controls and 32-pixel control heights. The keyboard
/// always sits on a dark stage, as the laptop itself is dark. Also the drawn controls
/// that replace the stock WinForms ones, which do not follow a dark theme.
/// </summary>
internal static class Theme
{
    public static readonly Palette DarkPalette = new(true,
        Window: Color.FromArgb(32, 32, 32), Panel: Color.FromArgb(39, 39, 39), Raised: Color.FromArgb(52, 52, 52),
        RaisedHover: Color.FromArgb(62, 62, 62), Line: Color.FromArgb(70, 70, 70),
        Text: Color.FromArgb(255, 255, 255), Muted: Color.FromArgb(170, 170, 170));

    public static readonly Palette LightPalette = new(false,
        Window: Color.FromArgb(243, 243, 243), Panel: Color.FromArgb(250, 250, 250), Raised: Color.FromArgb(255, 255, 255),
        RaisedHover: Color.FromArgb(240, 240, 240), Line: Color.FromArgb(218, 218, 218),
        Text: Color.FromArgb(27, 27, 27), Muted: Color.FromArgb(96, 96, 96));

    public static Palette Current { get; private set; } = DarkPalette;
    public static ThemeChoice Choice { get; private set; } = ThemeChoice.System;
    public static Color Accent { get; private set; } = Color.FromArgb(153, 235, 255);
    public static Color OnAccent { get; private set; } = Color.Black;

    /// <summary>Raised after the colours change, with the palette they changed from.</summary>
    public static event Action<Palette>? Changed;

    public static Color Window => Current.Window;
    public static Color Panel => Current.Panel;
    public static Color Raised => Current.Raised;
    public static Color RaisedHover => Current.RaisedHover;
    public static Color Line => Current.Line;
    public static Color Text => Current.Text;
    public static Color Muted => Current.Muted;

    // The keyboard stage: dark in both themes.
    public static readonly Color Stage = Color.FromArgb(22, 23, 27);
    public static readonly Color StageLine = Color.FromArgb(58, 61, 70);
    public static readonly Color Deck = Color.FromArgb(30, 32, 38);
    public static readonly Color Cap = Color.FromArgb(38, 41, 48);
    public static readonly Color Off = Color.FromArgb(18, 19, 22);
    public static readonly Color OffMark = Color.FromArgb(226, 80, 80);
    public static readonly Color KeyHover = Color.FromArgb(255, 255, 255);

    private static readonly string TextFamily = Pick("Segoe UI Variable Text", "Segoe UI");
    private static readonly string DisplayFamily = Pick("Segoe UI Variable Display Semibold", "Segoe UI Semibold");

    public static Font Body { get; } = new(TextFamily, 10f);
    public static Font Small { get; } = new(TextFamily, 8.75f);
    public static Font Strong { get; } = new(TextFamily, 10f, FontStyle.Bold);
    public static Font Heading { get; } = new(DisplayFamily, 15f);
    public static Font Section { get; } = new(DisplayFamily, 11f);

    public const int ControlHeight = 32;
    public const float Corner = 4;
    public const float CardCorner = 8;

    private static string SettingsPath => Path.Combine(Program.AppFolder, "editor-theme.txt");

    private static string Pick(params string[] families)
    {
        using var installed = new System.Drawing.Text.InstalledFontCollection();
        var names = installed.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return families.FirstOrDefault(names.Contains) ?? FontFamily.GenericSansSerif.Name;
    }

    // ---- Choosing light or dark ----

    /// <summary>Reads the saved choice and the Windows settings.</summary>
    public static void Load()
    {
        try
        {
            if (File.Exists(SettingsPath) && Enum.TryParse<ThemeChoice>(File.ReadAllText(SettingsPath).Trim(), true, out var saved))
                Choice = saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        Resolve();
    }

    public static void Set(ThemeChoice choice)
    {
        Choice = choice;
        try
        {
            File.WriteAllText(SettingsPath, choice.ToString().ToLowerInvariant());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not save the theme: {e.Message}");
        }
        Resolve();
    }

    /// <summary>Called when Windows' colours or light/dark setting change.</summary>
    public static void SystemChanged() => Resolve();

    private static void Resolve()
    {
        var old = Current;
        var oldAccent = Accent;
        var dark = Choice switch
        {
            ThemeChoice.Light => false,
            ThemeChoice.Dark => true,
            _ => SystemUsesDark(),
        };
        Current = dark ? DarkPalette : LightPalette;
        (Accent, OnAccent) = SystemAccent(dark);
        if (old != Current || oldAccent != Accent)
            Changed?.Invoke(old);
    }

    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int light || light == 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>The accent shade Windows 11 uses for the theme, and the text colour on it.</summary>
    private static (Color Fill, Color Text) SystemAccent(bool dark)
    {
        try
        {
            var ui = new Windows.UI.ViewManagement.UISettings();
            var c = ui.GetColorValue(dark ? Windows.UI.ViewManagement.UIColorType.AccentLight2 : Windows.UI.ViewManagement.UIColorType.AccentDark1);
            return (Color.FromArgb(c.R, c.G, c.B), dark ? Color.Black : Color.White);
        }
        catch (Exception)
        {
            return dark ? (Color.FromArgb(153, 235, 255), Color.Black) : (Color.FromArgb(0, 95, 184), Color.White);
        }
    }

    /// <summary>Moves a window to the current palette: every colour from the old one takes its new match.</summary>
    public static void Recolour(Control root, Palette from)
    {
        var to = Current;
        Color Map(Color c)
        {
            if (c == from.Window) return to.Window;
            if (c == from.Panel) return to.Panel;
            if (c == from.Raised) return to.Raised;
            if (c == from.RaisedHover) return to.RaisedHover;
            if (c == from.Line) return to.Line;
            if (c == from.Text) return to.Text;
            if (c == from.Muted) return to.Muted;
            return c;
        }
        void Walk(Control c)
        {
            if (c.BackColor != Color.Transparent)
                c.BackColor = Map(c.BackColor);
            c.ForeColor = Map(c.ForeColor);
            foreach (Control child in c.Controls)
                Walk(child);
            c.Invalidate();
        }
        Walk(root);
    }

    // ---- Helpers ----

    /// <summary>A label as tall as the controls beside it, its text centred on them.</summary>
    public static Label Label(string text, bool muted = false, Font? font = null, int height = ControlHeight)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(0, height),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = muted ? Muted : Text,
            Font = font ?? Body,
            Margin = new Padding(0, 4, 8, 4),
            BackColor = Color.Transparent,
            UseMnemonic = false,
        };
    }

    /// <summary>
    /// The width of text in 96-DPI pixels, for sizing controls before WinForms scales
    /// them (MeasureText answers in screen pixels).
    /// </summary>
    public static int LogicalWidth(Control c, string text, Font font) =>
        (int)Math.Ceiling(TextRenderer.MeasureText(text, font).Width * 96f / c.DeviceDpi);

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 1)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    /// <summary>Asks Windows for a title bar matching the theme.</summary>
    public static void TitleBar(Form form)
    {
        if (!form.IsHandleCreated)
            return;
        var on = Current.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    /// <summary>Scroll bars that follow the theme, for list and text controls.</summary>
    public static void ThemedScrollBars(Control control)
    {
        void Apply() => _ = SetWindowTheme(control.Handle, Current.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        control.HandleCreated += (_, _) => Apply();
        Action<Palette> changed = _ =>
        {
            if (control.IsHandleCreated)
                Apply();
        };
        Changed += changed;
        control.Disposed += (_, _) => Changed -= changed;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? subApp, string? idList);
}

/// <summary>
/// A value that eases towards a target, repainting its control on each step. With
/// Windows' animation effects turned off it jumps straight there.
/// </summary>
internal sealed class Tween
{
    private static readonly System.Windows.Forms.Timer Clock = new() { Interval = 15 };
    private static readonly List<Tween> Running = [];

    private readonly Control _owner;
    private readonly float _speed;
    private float _target;

    static Tween() => Clock.Tick += (_, _) => Step();

    public Tween(Control owner, float value = 0, float speed = 0.25f)
    {
        _owner = owner;
        _speed = speed;
        _target = Value = value;
    }

    public float Value { get; private set; }

    public void To(float target)
    {
        _target = target;
        if (!SystemInformation.UIEffectsEnabled || !_owner.IsHandleCreated || !_owner.Visible)
        {
            Set(target);
            return;
        }
        if (!Running.Contains(this))
            Running.Add(this);
        Clock.Start();
    }

    /// <summary>Jumps to a value without animating.</summary>
    public void Set(float value)
    {
        _target = Value = value;
        Running.Remove(this);
        _owner.Invalidate();
    }

    private static void Step()
    {
        foreach (var t in Running.ToList())
        {
            if (t._owner.IsDisposed)
            {
                Running.Remove(t);
                continue;
            }
            var diff = t._target - t.Value;
            if (Math.Abs(diff) < 0.01f)
            {
                t.Value = t._target;
                Running.Remove(t);
            }
            else
            {
                t.Value += diff * t._speed;
            }
            t._owner.Invalidate();
        }
        if (Running.Count == 0)
            Clock.Stop();
    }
}

/// <summary>Base for the drawn controls: double-buffered, painted over the parent's colour.</summary>
internal abstract class DrawnControl : Control
{
    protected DrawnControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Font = Theme.Body;
        ForeColor = Theme.Text;
        Cursor = Cursors.Hand;
        Hover = new Tween(this);
        Margin = new Padding(4);
    }

    /// <summary>0 to 1 as the mouse comes over the control.</summary>
    protected Tween Hover { get; }

    protected Color Behind => Parent?.BackColor ?? Theme.Window;

    /// <summary>Screen pixels per 96-DPI pixel, for sizes drawn inside the control.</summary>
    protected float K => DeviceDpi / 96f;

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hover.To(1); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover.To(0); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

    protected Graphics Begin(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Behind);
        return g;
    }

    /// <summary>The keyboard focus ring Windows 11 draws: two pixels of text colour just outside.</summary>
    protected void FocusRing(Graphics g, RectangleF r, float radius)
    {
        if (!Focused || !ShowFocusCues)
            return;
        using var pen = new Pen(Theme.Text, 2 * K);
        using var path = Theme.Rounded(RectangleF.Inflate(r, 2 * K, 2 * K), radius + 2 * K);
        g.DrawPath(pen, path);
    }
}

internal enum FlatButtonKind
{
    Normal,
    Primary,
    Quiet,
}

/// <summary>A button: accent for the main action, quiet (no fill until hovered), or standard.</summary>
internal sealed class FlatButton : Button
{
    private readonly Tween _hover;

    public FlatButton(string text, FlatButtonKind kind = FlatButtonKind.Normal)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Text = text;
        Kind = kind;
        Font = kind == FlatButtonKind.Primary ? Theme.Strong : Theme.Body;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        AutoSize = false;
        Height = Theme.ControlHeight;
        Width = Theme.LogicalWidth(this, text, Font) + 28;
        Margin = new Padding(4);
        UseVisualStyleBackColor = false;
        _hover = new Tween(this);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FlatButtonKind Kind { get; set; }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover.To(1); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover.To(0); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var k = DeviceDpi / 96f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var behind = Parent?.BackColor ?? Theme.Window;
        g.Clear(behind);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        var h = Enabled ? _hover.Value : 0;
        var disabledText = Theme.Mix(Theme.Muted, behind, 0.4);
        Color fill, text, edge;
        switch (Kind)
        {
            case FlatButtonKind.Primary:
                fill = Enabled ? Theme.Mix(Theme.Accent, behind, 0.12 * h) : Theme.Raised;
                text = Enabled ? Theme.OnAccent : disabledText;
                edge = fill;
                break;
            case FlatButtonKind.Quiet:
                fill = Theme.Mix(behind, Theme.RaisedHover, h);
                text = Enabled ? Theme.Text : disabledText;
                edge = fill;
                break;
            default:
                fill = Theme.Mix(Theme.Raised, Theme.RaisedHover, h);
                text = Enabled ? Theme.Text : disabledText;
                edge = Theme.Line;
                break;
        }
        using (var path = Theme.Rounded(r, Theme.Corner * k))
        {
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
            using var pen = new Pen(edge);
            g.DrawPath(pen, path);
        }
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Theme.Text, 2 * k);
            using var path = Theme.Rounded(RectangleF.Inflate(r, -1.5f * k, -1.5f * k), Theme.Corner * k);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

/// <summary>A Windows 11 style on/off switch, its label on the right. The knob slides.</summary>
internal sealed class ToggleSwitch : DrawnControl
{
    private readonly Tween _on;
    private bool _checked;

    public ToggleSwitch(string text)
    {
        Text = text;
        TabStop = true;
        Height = Theme.ControlHeight;
        Width = 52 + Theme.LogicalWidth(this, text, Font) + 4;
        _on = new Tween(this, 0, 0.3f);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value)
                return;
            _checked = value;
            _on.To(value ? 1 : 0);
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Sets the state without animating or raising the event, for showing another profile.</summary>
    public void SetQuietly(bool value)
    {
        _checked = value;
        _on.Set(value ? 1 : 0);
    }

    public event EventHandler? CheckedChanged;

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Enabled)
            Checked = !Checked;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter)
            Checked = !Checked;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var k = K;
        var t = _on.Value;
        var on = Enabled ? Theme.Accent : Theme.Muted;
        var track = new RectangleF(1 * k, (Height - 20 * k) / 2f, 40 * k, 20 * k);
        using (var path = Theme.Rounded(track, 10 * k))
        {
            var offFill = Theme.Mix(Behind, Theme.RaisedHover, Hover.Value);
            using (var brush = new SolidBrush(Theme.Mix(offFill, on, t)))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.Mix(Theme.Muted, on, t), k);
            g.DrawPath(pen, path);
        }
        // The knob grows a little on hover, as Windows' does.
        var size = (12 + 2 * Hover.Value) * k;
        var left = track.X + 4 * k + (track.Width - 8 * k - size) * t;
        var knob = new RectangleF(left, track.Y + (track.Height - size) / 2, size, size);
        using (var brush = new SolidBrush(Theme.Mix(Theme.Muted, Theme.OnAccent, t)))
            g.FillEllipse(brush, knob);
        FocusRing(g, track, 10 * k);
        TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(52 * k), 0, Width - (int)(52 * k), Height), Enabled ? Theme.Text : Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
    }
}

/// <summary>A Windows 11 style 0 to 100 slider.</summary>
internal sealed class Slider : DrawnControl
{
    private int _value = 100;
    private bool _dragging;

    public Slider()
    {
        TabStop = true;
        Height = Theme.ControlHeight;
        Width = 150;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (_value == value)
                return;
            _value = value;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised on every change, including each step of a drag.</summary>
    public event EventHandler? ValueChanged;

    /// <summary>Raised when the user lets go, or after a key press.</summary>
    public event EventHandler? ValueCommitted;

    private float Left0 => 11 * K;
    private float Span => Width - 2 * Left0;

    private void SetFrom(int x) => Value = (int)Math.Round((x - Left0) / Span * 100);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left)
            return;
        Focus();
        _dragging = true;
        SetFrom(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
            SetFrom(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging)
            return;
        _dragging = false;
        ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is not (Keys.Left or Keys.Right))
            return;
        Value += e.KeyCode == Keys.Left ? -5 : 5;
        ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var k = K;
        var y = Height / 2f;
        var x = Left0 + Span * _value / 100f;
        var accent = Enabled ? Theme.Accent : Theme.Muted;
        using (var track = new Pen(Theme.Mix(Theme.Muted, Behind, 0.3), 4 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(track, Left0, y, Left0 + Span, y);
        using (var fill = new Pen(accent, 4 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(fill, Left0, y, x, y);
        // The thumb: a ring around an accent centre that grows on hover.
        var outer = new RectangleF(x - 10 * k, y - 10 * k, 20 * k, 20 * k);
        using (var brush = new SolidBrush(Theme.Raised))
            g.FillEllipse(brush, outer);
        using (var pen = new Pen(Theme.Line, k))
            g.DrawEllipse(pen, outer);
        var inner = (10 + 4 * Math.Max(Hover.Value, _dragging ? 1 : 0)) * k;
        using (var brush = new SolidBrush(accent))
            g.FillEllipse(brush, x - inner / 2, y - inner / 2, inner, inner);
        FocusRing(g, outer, 10 * k);
    }
}

/// <summary>A row of mutually exclusive choices; the selection slides between them.</summary>
internal sealed class Segmented : DrawnControl
{
    private readonly string[] _items;
    private readonly Tween _position;
    private int _selected;

    public Segmented(params string[] items)
    {
        _items = items;
        TabStop = true;
        Height = Theme.ControlHeight;
        Width = (items.Max(i => Theme.LogicalWidth(this, i, Theme.Strong)) + 28) * items.Length + 6;
        _position = new Tween(this, 0, 0.3f);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            value = Math.Clamp(value, 0, _items.Length - 1);
            if (_selected == value)
                return;
            _selected = value;
            _position.To(value);
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Sets the selection without animating or raising the event.</summary>
    public void SetQuietly(int index)
    {
        _selected = Math.Clamp(index, 0, _items.Length - 1);
        _position.Set(_selected);
    }

    public event EventHandler? SelectedIndexChanged;

    private float PartWidth => (Width - 6f * K) / _items.Length;

    private RectangleF Part(float i) => new(3 * K + i * PartWidth, 3 * K, PartWidth, Height - 6 * K);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        for (var i = 0; i < _items.Length; i++)
        {
            if (Part(i).Contains(e.Location))
                SelectedIndex = i;
        }
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left)
            SelectedIndex--;
        else if (e.KeyCode == Keys.Right)
            SelectedIndex++;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var k = K;
        var outer = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Theme.Rounded(outer, Theme.Corner * k))
        {
            using (var brush = new SolidBrush(Theme.Mix(Behind, Theme.Raised, 0.5)))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.Line);
            g.DrawPath(pen, path);
        }
        var sel = Part(_position.Value);
        using (var path = Theme.Rounded(sel, (Theme.Corner - 1) * k))
        {
            using var brush = new SolidBrush(Theme.Mix(Theme.Raised, Theme.RaisedHover, Theme.Current.IsDark ? 1 : 0));
            g.FillPath(brush, path);
            using var pen = new Pen(Theme.Line);
            g.DrawPath(pen, path);
        }
        // The accent pill under the selection, as Windows 11 marks a selected item.
        var pill = new RectangleF(sel.X + sel.Width / 2 - 8 * k, sel.Bottom - 4 * k, 16 * k, 3 * k);
        using (var path = Theme.Rounded(pill, 1.5f * k))
        using (var brush = new SolidBrush(Theme.Accent))
            g.FillPath(brush, path);
        for (var i = 0; i < _items.Length; i++)
        {
            var on = i == _selected;
            TextRenderer.DrawText(g, _items[i], on ? Theme.Strong : Font, Rectangle.Round(Part(i)), on ? Theme.Text : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
        FocusRing(g, outer, Theme.Corner * k);
    }
}

/// <summary>A clickable colour chip. Black is shown as "off": dark, with a red slash.</summary>
internal sealed class Swatch : DrawnControl
{
    private readonly Tween _ring;
    private Color _colour;
    private bool _selected;

    public Swatch(Color colour, int size = 28)
    {
        _colour = colour;
        Size = new Size(size, size);
        Margin = new Padding(2, 4, 2, 4);
        _ring = new Tween(this);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Colour
    {
        get => _colour;
        set { _colour = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            _ring.To(value ? 1 : 0);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var k = K;
        var r = new RectangleF(3 * k, 3 * k, Width - 6 * k, Height - 6 * k);
        var off = _colour.R == 0 && _colour.G == 0 && _colour.B == 0;
        using (var path = Theme.Rounded(r, Theme.Corner * k))
        {
            using (var brush = new SolidBrush(off ? Theme.Off : _colour))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.Mix(Theme.Line, Theme.Text, 0.15));
            g.DrawPath(pen, path);
        }
        if (off)
        {
            using var slash = new Pen(Theme.OffMark, 2 * k);
            g.DrawLine(slash, r.Left + 4 * k, r.Bottom - 4 * k, r.Right - 4 * k, r.Top + 4 * k);
        }
        // The selection ring fades in; hover shows a fainter one.
        var ring = Theme.Mix(Theme.Mix(Behind, Theme.Muted, Hover.Value * 0.7), Theme.Accent, _ring.Value);
        if (ring.ToArgb() != Behind.ToArgb())
        {
            using var pen = new Pen(ring, 2 * k);
            using var path = Theme.Rounded(RectangleF.Inflate(r, 2 * k, 2 * k), (Theme.Corner + 2) * k);
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>
/// A borderless text box on a rounded field, its text centred vertically. The edge
/// brightens on hover and an accent line grows along the bottom when focused.
/// </summary>
internal sealed class Field : Panel
{
    private readonly Tween _focus;
    private readonly Tween _hover;

    public TextBox Box { get; }

    public Field(int width, string placeholder = "", Font? font = null, int height = Theme.ControlHeight,
        HorizontalAlignment align = HorizontalAlignment.Left)
    {
        Box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Raised,
            ForeColor = Theme.Text,
            Font = font ?? Theme.Body,
            PlaceholderText = placeholder,
            TextAlign = align,
        };
        Width = width;
        Height = height;
        Margin = new Padding(4);
        BackColor = Theme.Raised;
        Controls.Add(Box);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _focus = new Tween(this);
        _hover = new Tween(this);
        Box.GotFocus += (_, _) => _focus.To(1);
        Box.LostFocus += (_, _) => _focus.To(0);
        Box.MouseEnter += (_, _) => _hover.To(1);
        Box.MouseLeave += (_, _) => _hover.To(0);
        MouseEnter += (_, _) => _hover.To(1);
        MouseLeave += (_, _) => _hover.To(0);
        Cursor = Cursors.IBeam;
        Click += (_, _) => Box.Focus();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        // A borderless box is one line of its font tall, so centring the box centres the text.
        var k = DeviceDpi / 96f;
        var h = Box.PreferredHeight;
        var inset = (int)(10 * k);
        Box.SetBounds(inset, (Height - h) / 2, Width - 2 * inset, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var k = DeviceDpi / 96f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Theme.Rounded(r, Theme.Corner * k))
        {
            using (var brush = new SolidBrush(Theme.Raised))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.Mix(Theme.Line, Theme.Muted, 0.5 * _hover.Value));
            g.DrawPath(pen, path);
        }
        if (_focus.Value > 0.01f)
        {
            var w = (r.Width - 2 * Theme.Corner * k) * _focus.Value;
            var mid = r.X + r.Width / 2;
            using var pen = new Pen(Theme.Accent, 2 * k);
            g.DrawLine(pen, mid - w / 2, r.Bottom - k, mid + w / 2, r.Bottom - k);
        }
    }
}

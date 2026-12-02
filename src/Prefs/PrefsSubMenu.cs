using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        partial class PrefsWindow
        {
            // Curated Hub order so Prev/Next footer navigation follows the exact visual flow of the Main Menu Hub
            static readonly string[] HubOrder =
            {
                "look", "island", "dock", "general",
                "messages", "work", "remind",
                "ai", "agents", "ingat", "files", "system",
                "game", "keys", "about",
            };

            Color SectionTileColor(string page)
            {
                if (page == "search") return KitInk.Accent;
                var sec = FindSection(page);
                if (sec != null && sec[4].Length > 0)
                {
                    var c = Ink.Label(sec[4], true);
                    if (!c.IsEmpty) return c;
                }
                return KitInk.Accent;
            }

            // Category Hero Banner: plain Group surface with the category scene,
            // elevated icon tile, and live status pill.
            class PageHeader : KitControl
            {
                public char Glyph;
                public string Id = "";
                public string Title = "", Note = "", Status = "";
                public Color Tile;
                public bool ShowPaletteDots;

                Bitmap cardCache;
                int cacheW, cacheH, cacheTheme;
                string cacheId, cacheTitle, cacheNote, cacheStatus;
                char cacheGlyph;
                Color cacheTile;
                bool cacheDots;

                public PageHeader() { TabStop = false; }

                void ClearCache()
                {
                    if (cardCache != null) { cardCache.Dispose(); cardCache = null; }
                }

                protected override void OnSizeChanged(EventArgs e)
                {
                    ClearCache();
                    base.OnSizeChanged(e);
                }

                protected override void Dispose(bool disposing)
                {
                    if (disposing) ClearCache();
                    base.Dispose(disposing);
                }

                static int ComputeThemeKey(float s)
                {
                    unchecked
                    {
                        int h = 17;
                        h = h * 31 + KitInk.Group.ToArgb();
                        h = h * 31 + KitInk.Text.ToArgb();
                        h = h * 31 + KitInk.Sub.ToArgb();
                        h = h * 31 + KitInk.Line.ToArgb();
                        h = h * 31 + KitInk.Window.ToArgb();
                        h = h * 31 + KitInk.Accent.ToArgb();
                        h = h * 31 + KitInk.InkEdge.ToArgb();
                        h = h * 31 + KitInk.HardShadow.ToArgb();
                        h = h * 31 + ((Ink.Tactile ? 1 : 0) | (Ink.HighContrast ? 2 : 0) | (Ink.Light ? 4 : 0));
                        h = h * 31 + (int)Math.Round(s * 100f);
                        h = h * 31 + (int)Math.Round(Ink.TextScale * 100f);
                        return h;
                    }
                }

                Bitmap EnsureCardCache(float s)
                {
                    int w = Width, h = Height;
                    if (w <= 1 || h <= 1) return null;
                    int tKey = ComputeThemeKey(s);
                    if (cardCache != null && cacheW == w && cacheH == h && cacheTheme == tKey &&
                        cacheId == Id && cacheTitle == Title && cacheNote == Note && cacheStatus == Status &&
                        cacheGlyph == Glyph && cacheTile == Tile && cacheDots == ShowPaletteDots)
                        return cardCache;

                    ClearCache();
                    var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    var textRects = new System.Collections.Generic.List<RectangleF>(4);
                    using (var bg = Graphics.FromImage(bmp))
                    {
                        KitInk.Smooth(bg);
                        bg.Clear(Color.Transparent);
                        Color tile = Tile.IsEmpty ? KitInk.Accent : Tile;
                        float radius = 14f * s;
                        if (Ink.Tactile && !Ink.HighContrast)
                        {
                            var plate = new RectangleF(0.75f * s, 0.75f * s, w - 3f * s, h - 3.5f * s);
                            Color cardTint = Ink.Mix(KitInk.Group, tile, Ink.Light ? 0.08f : 0.14f);
                            SkiaKit.DrawPlateBox(bg, plate, radius, cardTint, Color.Empty, 0f, shadow: true, offX: 1.5f * s, offY: 2.2f * s);
                            RectangleF title, note, pill;
                            float dots;
                            if (TextLayout(s, w, out title, out note, out pill, out dots))
                            {
                                if (Id == "look") SkiaKit.DrawAppearanceHeroArt(bg, plate, radius, s);
                                else SettingsArt.DrawScene(bg, Id, plate, radius);
                            }
                            SkiaKit.DrawSquircleBox(bg, plate, radius, Color.Empty, KitInk.InkEdge, 1.5f * s);
                            DrawHeroContents(bg, s, tile, title, note, pill, dots, textRects);
                        }
                        else
                        {
                            var card = new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f);
                            // Plain Group surface: the scene art and tile carry the category, no wash, border, or bar
                            SkiaKit.DrawSquircleBox(bg, card, radius, KitInk.Group);
                            RectangleF title2, note2, pill2;
                            float dots2;
                            if (TextLayout(s, w, out title2, out note2, out pill2, out dots2))
                            {
                                if (Id == "look") SkiaKit.DrawAppearanceHeroArt(bg, card, radius, s);
                                else SettingsArt.DrawScene(bg, Id, card, radius);
                            }
                            DrawHeroContents(bg, s, tile, title2, note2, pill2, dots2, textRects);
                        }
                    }
                    KitInk.FixOpaqueAlpha(bmp, textRects);
                    cardCache = bmp;
                    cacheW = w;
                    cacheH = h;
                    cacheTheme = tKey;
                    cacheId = Id;
                    cacheTitle = Title;
                    cacheNote = Note;
                    cacheStatus = Status;
                    cacheGlyph = Glyph;
                    cacheTile = Tile;
                    cacheDots = ShowPaletteDots;
                    return bmp;
                }

                static float TitleHeight(float s) { return FitLine(25 * s, Ink.Semi(17.5f * s), 2 * s); }
                static float NoteHeight(float s) { return FitLine(20 * s, Ink.Text(12f * s), 2 * s); }
                public int PreferredHeight(float s, int width)
                {
                    RectangleF title, note, pill;
                    float dots;
                    TextLayout(s, width, out title, out note, out pill, out dots);
                    return (int)Math.Ceiling(note.Bottom + 23 * s);
                }

                // Measure and paint with the same boxes. Art is optional when it crowds reading text.
                bool TextLayout(float s, int width, out RectangleF title, out RectangleF note, out RectangleF pill, out float dots)
                {
                    float right = width - 16 * s, tx = 80 * s, pillY = 17 * s;
                    var sf = Ink.Semi(11 * s);
                    float pillH = FitLine(22 * s, sf, 4 * s);
                    pill = RectangleF.Empty;
                    if (Status.Length > 0)
                    {
                        float pillW = Math.Min(width * 0.36f, TextRenderer.MeasureText(Status, sf).Width + 18 * s);
                        if (right - pillW > 175 * s)
                        {
                            pill = new RectangleF(right - pillW, pillY, pillW, pillH);
                            right = pill.Left - 10 * s;
                        }
                    }
                    dots = 0;
                    if (ShowPaletteDots && right > 215 * s)
                    {
                        dots = right - 41 * s;
                        right = dots - 10 * s;
                    }
                    float titleH = TitleHeight(s), noteH = NoteHeight(s);
                    float reserve = SettingsArt.SceneReserve(Id, 41 * s + titleH + noteH - 1.5f);
                    float titleW = Math.Max(1f, right - tx), noteW = Math.Max(1f, width - tx - Math.Max(reserve, 16 * s));
                    bool scene = true;
                    if (Ink.TextScale > 1f)
                    {
                        var tf = Ink.Semi(17.5f * s);
                        var nf = Ink.Text(12 * s);
                        float sceneTitleW = Math.Min(titleW, noteW);
                        scene = reserve > 0 && TextRenderer.MeasureText(Title, tf).Width <= sceneTitleW
                            && TextRenderer.MeasureText(Note, nf).Width <= noteW;
                        if (scene) titleW = sceneTitleW;
                        else noteW = Math.Max(1f, width - tx - 16 * s);
                        titleH = Math.Max(titleH, KitInk.WrapH(Title, tf, (int)titleW) + 2 * s);
                        noteH = Math.Max(noteH, KitInk.WrapH(Note, nf, (int)noteW) + 2 * s);
                    }
                    title = new RectangleF(tx, 16 * s, titleW, titleH);
                    note = new RectangleF(tx, 18 * s + titleH, noteW, noteH);
                    return scene;
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    var clip = e.ClipRectangle;
                    if (clip.Width <= 0 || clip.Height <= 0) return;
                    float s = Ui;
                    if (Ink.Tactile && Ink.PatternOn && !Ink.HighContrast)
                    {
                        var sc = Parent as ScrollableControl;
                        int ox = (sc != null ? sc.AutoScrollPosition.X : 0) - Left;
                        int oy = (sc != null ? sc.AutoScrollPosition.Y : 0) - Top;
                        SkiaKit.DrawDeskPaperPattern(g, clip, s, ox, oy);
                    }
                    else
                    {
                        g.FillRectangle(KitInk.BrushOf(KitInk.Under(this)), clip);
                    }
                    var bmp = EnsureCardCache(s);
                    if (bmp != null)
                        SkiaKit.BlitSlice(g, bmp, clip, clip);
                }

                void DrawHeroContents(Graphics g, float s, Color tile, RectangleF title, RectangleF note, RectangleF pill, float dots, System.Collections.Generic.List<RectangleF> textRects)
                {

                    // Elevated category icon tile
                    float iconSize = 46f * s;
                    var iconRect = new RectangleF(19f * s, (Height - iconSize) / 2f, iconSize, iconSize);
                    if (Glyph == KitRow.MarkGlyph || Tile.IsEmpty)
                    {
                        g.DrawIcon(KitWindow.AppIcon, Rectangle.Round(iconRect));
                    }
                    else
                    {
                        SkiaKit.DrawLiftShadow(g, iconRect, 12f * s, s * 0.75f);
                        if (!SettingsArt.DrawTile(g, Id, iconRect))
                        {
                            SkiaKit.DrawSquircleBox(g, iconRect, 12f * s, tile);
                            KitInk.Draw(g, Ink.Str(Glyph), Ink.Icons(22f * s), Ink.On(tile), iconRect, ContentAlignment.MiddleCenter);
                        }
                    }

                    // Live status pill and the optional palette preview stay apart from the title.
                    var sf = Ink.Semi(11 * s);
                    if (!pill.IsEmpty)
                    {
                        Color pillBg = Ink.Over(Ink.Mix(KitInk.Group, tile, Ink.Light ? 0.15f : 0.25f), KitInk.Group);
                        Color pillEdge = Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : Ink.Mix(KitInk.Line, tile, 0.35f);
                        SkiaKit.DrawSquircleBox(g, pill, pill.Height / 2f, pillBg, pillEdge, (Ink.Tactile && !Ink.HighContrast ? 1.15f : 1f) * s);
                        KitInk.Draw(g, Status, sf, KitInk.Text, pill, ContentAlignment.MiddleCenter);
                        if (textRects != null) textRects.Add(RectangleF.Inflate(pill, -2f, -2f));
                    }
                    if (dots > 0)
                    {
                        float dot = 10 * s, dy = 17 * s + (FitLine(22 * s, sf, 4 * s) - dot) / 2;
                        for (int k = 0; k < 3; k++)
                        {
                            var dr = new RectangleF(dots + k * 14.5f * s, dy, dot, dot);
                            SkiaKit.DrawEllipseBox(g, dr, k == 0 ? KitInk.Window : k == 1 ? KitInk.Group : KitInk.Accent,
                                Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : KitInk.Line, 1f * s);
                        }
                    }
                    var tf = Ink.Semi(17.5f * s);
                    var nf = Ink.Text(12 * s);
                    if (Ink.TextScale > 1f)
                    {
                        KitInk.DrawWrap(g, Title, tf, KitInk.Text, title, ContentAlignment.MiddleLeft);
                        KitInk.DrawWrap(g, Note, nf, KitInk.Sub, note, ContentAlignment.MiddleLeft);
                    }
                    else
                    {
                        KitInk.Draw(g, Title, tf, KitInk.Text, title, ContentAlignment.MiddleLeft);
                        KitInk.Draw(g, Note, nf, KitInk.Sub, note, ContentAlignment.MiddleLeft);
                    }
                    if (textRects != null) { textRects.Add(title); textRects.Add(note); }
                }
            }

            // Section deck heading: Semi 13 real child Label (for a11y/tests) + trailing hairline rule.
            // No accent pill: weight and the rule already set it apart from Regular row titles.
            sealed class DeckCaption : Panel
            {
                readonly float ui;
                readonly Label titleLabel;

                public DeckCaption(string text, float ui)
                {
                    this.ui = ui;
                    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                    BackColor = Color.Transparent;
                    TabStop = false;

                    titleLabel = new Label
                    {
                        Text = text,
                        Font = Ink.Semi(13f * ui),
                        ForeColor = KitInk.Text,
                        BackColor = Color.Transparent,
                        AutoSize = true,
                        UseMnemonic = false,
                    };
                    titleLabel.Left = (int)(4 * ui);
                    Controls.Add(titleLabel);
                }

                public void Reflow(int width)
                {
                    if (Ink.TextScale > 1f) titleLabel.MaximumSize = new Size(Math.Max(1, width - 2 * titleLabel.Left), 0);
                    int lblH = titleLabel.Height;
                    Size = new Size(width, Math.Max((int)(26 * ui), lblH + (int)(4 * ui)));
                    titleLabel.Top = Math.Max(0, (Height - lblH) / 2);
                    Invalidate();
                }

                protected override void OnPaintBackground(PaintEventArgs e) { }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    var clip = e.ClipRectangle;
                    if (clip.Width <= 0 || clip.Height <= 0) return;
                    KitInk.Smooth(g);
                    float s = ui;
                    if (Ink.Tactile && Ink.PatternOn && !Ink.HighContrast)
                    {
                        var sc = Parent as ScrollableControl;
                        int ox = (sc != null ? sc.AutoScrollPosition.X : 0) - Left;
                        int oy = (sc != null ? sc.AutoScrollPosition.Y : 0) - Top;
                        SkiaKit.DrawDeskPaperPattern(g, clip, s, ox, oy);
                    }
                    else
                    {
                        g.FillRectangle(KitInk.BrushOf(KitInk.Window), clip);
                    }

                    // Subtle trailing hairline rule after the text
                    float ruleX = titleLabel.Right + 10f * s;
                    float ruleY = Height / 2f;
                    if (ruleX < Width - 20f * s && clip.Right >= ruleX)
                    {
                        Color ruleColor = Ink.Tactile ? Ink.Mix(KitInk.Window, KitInk.InkEdge, 0.25f) : Ink.Mix(KitInk.Window, KitInk.Line, 0.85f);
                        SkiaKit.DrawLine(g, ruleColor, 1f * s, ruleX, ruleY, Width - 4f * s, ruleY);
                    }
                }
            }

            // Icon-enhanced spring-gliding chapter switcher for merged pages (Island, Tugas, AI, Sistem, Gamifikasi)
            sealed class PartTabStrip : KitControl
            {
                public string[] Labels = new string[0];
                public char[] Glyphs = new char[0];
                public Color[] Tiles = new Color[0];
                int selected, hot = -1;
                float glide = -1;
                readonly Spring glideSpring = new Spring(0, 1, 1, 0.002f);
                KitPulse pulse;
                int[] labelWidths;
                float labelWidthUi;
                public event Action<int> Changed;

                bool StepAnim(float dt)
                {
                    if (IsDisposed || !Visible || Anim.Reduced)
                    {
                        glide = selected;
                        glideSpring.Snap(selected);
                        Invalidate();
                        return false;
                    }
                    glideSpring.Target = selected;
                    glideSpring.Step(dt);
                    glide = glideSpring.Value;
                    bool more = !glideSpring.Settled;
                    if (!more)
                    {
                        glide = selected;
                        glideSpring.Snap(selected);
                    }
                    Invalidate();
                    return more;
                }

                [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
                public int Selected
                {
                    get { return selected; }
                    set
                    {
                        int n = Labels.Length == 0 ? 0 : Math.Max(0, Math.Min(Labels.Length - 1, value));
                        if (n == selected && glide >= 0) return;
                        selected = n;
                        if (glide < 0 || !IsHandleCreated || !Visible || Anim.Reduced)
                        {
                            glide = selected;
                            glideSpring.Snap(selected);
                            if (pulse != null) pulse.Stop();
                        }
                        else
                        {
                            glideSpring.Value = glide;
                            Springs.Tune(glideSpring, 0.18f, 0.88f);
                            glideSpring.Target = selected;
                            if (pulse == null) pulse = new KitPulse(StepAnim);
                            pulse.Start();
                        }
                        Invalidate();
                    }
                }

                void Pick(int i)
                {
                    if (i < 0 || i >= Labels.Length || i == selected) return;
                    Selected = i;
                    AccessibilityNotifyClients(AccessibleEvents.Selection, selected);
                    var h = Changed;
                    if (h != null) h(selected);
                }

                RectangleF TabRect(int i)
                {
                    float s = Ui, pad = 3f * s;
                    float segW = Labels.Length > 0 ? (Width - pad * 2f) / Labels.Length : 0f;
                    return new RectangleF(pad + i * segW, pad, segW, Math.Max(1f, Height - pad * 2f));
                }

                protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

                sealed class Access : ControlAccessibleObject
                {
                    readonly PartTabStrip owner;
                    public Access(PartTabStrip owner) : base(owner) { this.owner = owner; }
                    public override AccessibleRole Role { get { return AccessibleRole.PageTabList; } }
                    public override int GetChildCount() { return owner.Labels.Length; }
                    public override AccessibleObject GetChild(int i) { return i >= 0 && i < owner.Labels.Length ? new Item(owner, i) : null; }
                    public override AccessibleObject GetSelected() { return GetChild(owner.selected); }
                    public override AccessibleObject GetFocused() { return owner.Focused ? GetSelected() : null; }
                }

                sealed class Item : AccessibleObject
                {
                    readonly PartTabStrip owner;
                    readonly int index;
                    public Item(PartTabStrip owner, int index) { this.owner = owner; this.index = index; }
                    public override string Name { get { return index < owner.Labels.Length ? owner.Labels[index] : ""; } }
                    public override AccessibleRole Role { get { return AccessibleRole.PageTab; } }
                    public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
                    public override AccessibleStates State
                    {
                        get
                        {
                            return AccessibleStates.Selectable | AccessibleStates.Focusable |
                                (index == owner.selected ? AccessibleStates.Selected : 0) |
                                (owner.Focused && index == owner.selected ? AccessibleStates.Focused : 0);
                        }
                    }
                    public override Rectangle Bounds { get { return owner.RectangleToScreen(Rectangle.Round(owner.TabRect(index))); } }
                    public override string DefaultAction { get { return Lang.T("Pilih"); } }
                    public override void DoDefaultAction() { owner.Pick(index); }
                }

                int Hit(Point pt)
                {
                    if (Labels.Length == 0 || Width <= 0) return -1;
                    int idx = (int)(pt.X / ((float)Width / Labels.Length));
                    return Math.Max(0, Math.Min(Labels.Length - 1, idx));
                }

                protected override void OnMouseMove(MouseEventArgs e)
                {
                    base.OnMouseMove(e);
                    int idx = Hit(e.Location);
                    if (idx != hot) { hot = idx; Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
                }

                protected override void OnMouseLeave(EventArgs e)
                {
                    base.OnMouseLeave(e);
                    hot = -1;
                    Cursor = Cursors.Default;
                    Invalidate();
                }

                protected override void OnMouseDown(MouseEventArgs e)
                {
                    base.OnMouseDown(e);
                    if (e.Button != MouseButtons.Left) return;
                    Focus();
                    Pick(Hit(e.Location));
                }

                protected override bool IsInputKey(Keys k)
                {
                    return k == Keys.Left || k == Keys.Right || k == Keys.Home || k == Keys.End || base.IsInputKey(k);
                }

                protected override void OnKeyDown(KeyEventArgs e)
                {
                    base.OnKeyDown(e);
                    if (Labels.Length < 2) return;
                    if (e.KeyCode == Keys.Left) { Pick(Math.Max(0, selected - 1)); e.Handled = true; }
                    else if (e.KeyCode == Keys.Right) { Pick(Math.Min(Labels.Length - 1, selected + 1)); e.Handled = true; }
                    else if (e.KeyCode == Keys.Home) { Pick(0); e.Handled = true; }
                    else if (e.KeyCode == Keys.End) { Pick(Labels.Length - 1); e.Handled = true; }
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    KitInk.Smooth(g);
                    g.Clear(KitInk.Under(this));
                    if (Labels.Length == 0) return;
                    float s = Ui;
                    var track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                    float trackRad = 11f * s;
                    Color trackBg = Ink.Light ? Ink.Mix(KitInk.Window, Color.Black, 0.055f) : Ink.Mix(KitInk.Window, KitInk.Text, 0.05f);
                    SkiaKit.DrawSquircleBox(g, track, trackRad, trackBg, Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : KitInk.Line, (Ink.Tactile && !Ink.HighContrast ? 1.25f : 1f) * s);

                    float pos = glide < 0 ? selected : glide;
                    float segW = (Width - 6f * s) / Labels.Length;
                    float pad = 3f * s;
                    var pill = new RectangleF(pad + pos * segW, pad, segW, Height - pad * 2f);
                    Color activeTile = selected >= 0 && selected < Tiles.Length && !Tiles[selected].IsEmpty ? Tiles[selected] : KitInk.Accent;
                    Color pillBg = Ink.Mix(KitInk.Raised, activeTile, Ink.Light ? 0.08f : 0.16f);
                    if (Ink.Tactile && !Ink.HighContrast)
                        SkiaKit.DrawTactilePlate(g, pill, 8f * s, pillBg, s, 0f, KitInk.InkEdge, 1.25f, shadow: true);
                    else if (Ink.HighContrast)
                        SkiaKit.DrawSquircleBox(g, pill, 8f * s, pillBg, SystemColors.WindowText, 1f);
                    else
                    {
                        SkiaKit.DrawLiftShadow(g, pill, 8f * s, s * 0.5f);
                        SkiaKit.DrawSquircleBox(g, pill, 8f * s, pillBg);
                    }

                    Font fActive = Ink.Semi(12.5f * s);
                    Font fIdle = Ink.Text(12.5f * s);
                    float fontScale = s * Ink.TextScale;
                    if (labelWidths == null || labelWidths.Length != Labels.Length || Math.Abs(labelWidthUi - fontScale) > 0.01f)
                    {
                        labelWidths = new int[Labels.Length];
                        for (int i = 0; i < Labels.Length; i++)
                            labelWidths[i] = TextRenderer.MeasureText(Labels[i], fActive).Width;
                        labelWidthUi = fontScale;
                    }
                    for (int i = 0; i < Labels.Length; i++)
                    {
                        var r = new RectangleF(pad + i * segW, pad, segW, Height - pad * 2f);
                        bool isSel = i == selected;
                        bool isHot = i == hot && !isSel;
                        if (isHot)
                            SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(r, -2f * s, -2f * s), 7f * s, Ink.Mix(trackBg, KitInk.Text, 0.05f));

                        Color segTile = i < Tiles.Length && !Tiles[i].IsEmpty ? Tiles[i] : KitInk.Accent;
                        char glyph = i < Glyphs.Length ? Glyphs[i] : '\0';
                        Font f = isSel ? fActive : fIdle;
                        int tw = labelWidths[i];
                        if (Ink.TextScale > 1f && tw + 35f * s > r.Width) glyph = '\0';
                        float iconW = glyph != '\0' ? 18f * s : 0f;
                        float gap = glyph != '\0' ? 5f * s : 0f;
                        float totalW = Math.Min(r.Width - 12f * s, iconW + gap + tw);
                        float sx = r.X + (r.Width - totalW) / 2f;

                        if (glyph != '\0')
                        {
                            Color gInk = isSel
                                ? (Ink.Light ? Ink.Mix(segTile, Color.Black, 0.14f) : Ink.Mix(segTile, Color.White, 0.25f))
                                : (isHot ? KitInk.Text : KitInk.Sub);
                            KitInk.Draw(g, Ink.Str(glyph), Ink.Icons(13.5f * s), gInk, new RectangleF(sx, r.Y, iconW, r.Height), ContentAlignment.MiddleCenter);
                            sx += iconW + gap;
                        }
                        Color textInk = isSel ? KitInk.Text : (isHot ? KitInk.Text : KitInk.Sub);
                        KitInk.Draw(g, Labels[i], f, textInk, new RectangleF(sx, r.Y, Math.Max(20f * s, r.Right - sx - 4f * s), r.Height), ContentAlignment.MiddleLeft);
                    }
                    Ring(g, track, trackRad);
                }

                protected override void Dispose(bool disposing)
                {
                    if (disposing && pulse != null) pulse.Dispose();
                    base.Dispose(disposing);
                }
            }

            // Console Deck Footer: tactile Prev Category / Menu Utama / Next Category cards at the bottom of every sub-menu
            sealed class SubMenuFooter : KitControl
            {
                readonly string prevId, prevTitle, nextId, nextTitle;
                readonly char prevGlyph, nextGlyph;
                readonly Color prevTile, nextTile;
                int hoverSlot = -1; // 0=prev, 1=hub, 2=next
                int pressSlot = -1;
                int focusSlot = 1;
                public event Action<string> Picked;
                public event Action GoHub;

                public SubMenuFooter(string prevId, string prevTitle, char prevGlyph, Color prevTile,
                                     string nextId, string nextTitle, char nextGlyph, Color nextTile)
                {
                    this.prevId = prevId;
                    this.prevTitle = prevTitle;
                    this.prevGlyph = prevGlyph;
                    this.prevTile = prevTile;
                    this.nextId = nextId;
                    this.nextTitle = nextTitle;
                    this.nextGlyph = nextGlyph;
                    this.nextTile = nextTile;
                    TabStop = true;
                }

                static float HintHeight(float s) { return FitLine(15 * s, Ink.Text(11f * s), 1 * s); }
                static float TitleHeight(float s) { return FitLine(18 * s, Ink.Semi(12.5f * s), 1 * s); }
                public static int PreferredHeight(float s)
                {
                    return (int)Math.Ceiling(33 * s + HintHeight(s) + TitleHeight(s));
                }

                void ActivateSlot(int slot)
                {
                    if (slot == 0 && Picked != null) Picked(prevId);
                    else if (slot == 1 && GoHub != null) GoHub();
                    else if (slot == 2 && Picked != null) Picked(nextId);
                }

                RectangleF SlotRect(int slot)
                {
                    RectangleF l, m, r;
                    SlotRects(out l, out m, out r);
                    return slot == 0 ? l : slot == 1 ? m : r;
                }

                protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

                sealed class Access : ControlAccessibleObject
                {
                    readonly SubMenuFooter owner;
                    public Access(SubMenuFooter owner) : base(owner) { this.owner = owner; }
                    public override AccessibleRole Role { get { return AccessibleRole.Grouping; } }
                    public override int GetChildCount() { return 3; }
                    public override AccessibleObject GetChild(int i) { return i >= 0 && i < 3 ? new SlotItem(owner, i) : null; }
                    public override AccessibleObject GetFocused() { return owner.Focused ? GetChild(owner.focusSlot) : null; }
                }

                sealed class SlotItem : AccessibleObject
                {
                    readonly SubMenuFooter owner;
                    readonly int slot;
                    public SlotItem(SubMenuFooter owner, int slot) { this.owner = owner; this.slot = slot; }
                    public override string Name
                    {
                        get
                        {
                            if (slot == 0) return Lang.T("Sebelumnya") + ": " + owner.prevTitle;
                            if (slot == 1) return Lang.T("Menu utama");
                            return Lang.T("Berikutnya") + ": " + owner.nextTitle;
                        }
                    }
                    public override AccessibleRole Role { get { return AccessibleRole.PushButton; } }
                    public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
                    public override AccessibleStates State
                    {
                        get
                        {
                            return AccessibleStates.Focusable |
                                (owner.Focused && owner.focusSlot == slot ? AccessibleStates.Focused : 0);
                        }
                    }
                    public override Rectangle Bounds { get { return owner.RectangleToScreen(Rectangle.Round(owner.SlotRect(slot))); } }
                    public override string DefaultAction { get { return Lang.T("Buka"); } }
                    public override void DoDefaultAction() { owner.ActivateSlot(slot); }
                }

                void SlotRects(out RectangleF leftR, out RectangleF midR, out RectangleF rightR)
                {
                    float s = Ui;
                    float top = 16f * s;
                    float h = Height - top;
                    float gap = 10f * s;
                    float midW = Math.Min(138f * s, Width * 0.24f);
                    // Larger text: the hub button keeps its label whole while the side cards keep room
                    if (Ink.TextScale > 1f)
                        midW = Math.Max(midW, Math.Min(Width * 0.34f, 16f * s + 5f * s + TextRenderer.MeasureText(Lang.T("Menu utama"), Ink.Semi(12f * s)).Width + 20f * s));
                    float sideW = Math.Max(80f * s, (Width - midW - gap * 2f) / 2f);
                    leftR = new RectangleF(0.5f, top, sideW, h - 1f);
                    midR = new RectangleF(leftR.Right + gap, top, midW, h - 1f);
                    rightR = new RectangleF(midR.Right + gap, top, Math.Max(80f * s, Width - midR.Right - gap - 0.5f), h - 1f);
                }

                int HitSlot(Point pt)
                {
                    RectangleF l, m, r;
                    SlotRects(out l, out m, out r);
                    if (l.Contains(pt)) return 0;
                    if (m.Contains(pt)) return 1;
                    if (r.Contains(pt)) return 2;
                    return -1;
                }

                protected override void OnMouseMove(MouseEventArgs e)
                {
                    base.OnMouseMove(e);
                    int h = HitSlot(e.Location);
                    if (h != hoverSlot) { hoverSlot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
                }

                protected override void OnMouseLeave(EventArgs e)
                {
                    base.OnMouseLeave(e);
                    if (hoverSlot >= 0 || pressSlot >= 0) { hoverSlot = pressSlot = -1; Cursor = Cursors.Default; Invalidate(); }
                }

                protected override void OnMouseDown(MouseEventArgs e)
                {
                    base.OnMouseDown(e);
                    if (e.Button != MouseButtons.Left) return;
                    pressSlot = HitSlot(e.Location);
                    if (pressSlot >= 0) focusSlot = pressSlot;
                    Invalidate();
                }

                protected override void OnMouseUp(MouseEventArgs e)
                {
                    base.OnMouseUp(e);
                    int hit = HitSlot(e.Location);
                    bool fire = e.Button == MouseButtons.Left && hit >= 0 && hit == pressSlot;
                    pressSlot = -1;
                    Invalidate();
                    if (fire) ActivateSlot(hit);
                }

                protected override bool IsInputKey(Keys k)
                {
                    return k == Keys.Left || k == Keys.Right || k == Keys.Home || k == Keys.End || k == Keys.Enter || k == Keys.Space || base.IsInputKey(k);
                }

                protected override void OnKeyDown(KeyEventArgs e)
                {
                    base.OnKeyDown(e);
                    if (e.KeyCode == Keys.Left) { focusSlot = Math.Max(0, focusSlot - 1); Invalidate(); e.Handled = true; }
                    else if (e.KeyCode == Keys.Right) { focusSlot = Math.Min(2, focusSlot + 1); Invalidate(); e.Handled = true; }
                    else if (e.KeyCode == Keys.Home) { focusSlot = 0; Invalidate(); e.Handled = true; }
                    else if (e.KeyCode == Keys.End) { focusSlot = 2; Invalidate(); e.Handled = true; }
                    else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { ActivateSlot(focusSlot); e.Handled = true; }
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    KitInk.Smooth(g);
                    g.Clear(KitInk.Window);
                    float s = Ui;

                    // Subtle top separator
                    SkiaKit.DrawLine(g, KitInk.Line, 1f * s, 0, 2f * s, Width - 1, 2f * s);

                    RectangleF l, m, r;
                    SlotRects(out l, out m, out r);

                    DrawSideCard(g, l, false, prevId, prevTitle, prevGlyph, prevTile, hoverSlot == 0, pressSlot == 0, s);
                    DrawHubButton(g, m, hoverSlot == 1, pressSlot == 1, s);
                    DrawSideCard(g, r, true, nextId, nextTitle, nextGlyph, nextTile, hoverSlot == 2, pressSlot == 2, s);
                    Ring(g, SlotRect(focusSlot), 11f * s);
                }

                void DrawHubButton(Graphics g, RectangleF r, bool hover, bool press, float s)
                {
                    float rad = 11f * s;
                    Color bg = press ? Ink.Mix(KitInk.Group, KitInk.Accent, 0.14f)
                        : hover ? Ink.Mix(KitInk.Group, KitInk.Accent, Ink.Light ? 0.06f : 0.11f)
                        : KitInk.Group;
                    Color edge = hover || press ? Ink.Mix(KitInk.Line, KitInk.Accent, 0.55f) : KitInk.Line;
                    SkiaKit.DrawSquircleBox(g, r, rad, bg, edge, 1f * s);
                    string label = Lang.T("Menu utama");
                    Font f = Ink.Semi(12f * s);
                    int tw = TextRenderer.MeasureText(label, f).Width;
                    float iconW = 16f * s, gap = 5f * s;
                    float totalW = Math.Min(r.Width - 14f * s, iconW + gap + tw);
                    float sx = r.X + (r.Width - totalW) / 2f;
                    KitInk.Draw(g, "\uE80F", Ink.Icons(13f * s), hover ? KitInk.Accent : KitInk.Sub, new RectangleF(sx, r.Y, iconW, r.Height), ContentAlignment.MiddleCenter);
                    KitInk.Draw(g, label, f, KitInk.Text, new RectangleF(sx + iconW + gap, r.Y, Math.Max(20f * s, r.Right - (sx + iconW + gap) - 6f * s), r.Height), ContentAlignment.MiddleLeft);
                }

                void DrawSideCard(Graphics g, RectangleF r, bool isNext, string id, string title, char glyph, Color tile, bool hover, bool press, float s)
                {
                    Color accent = tile.IsEmpty ? KitInk.Accent : tile;
                    float rad = 11f * s;
                    Color bg = press ? Ink.Mix(KitInk.Group, accent, Ink.Light ? 0.12f : 0.20f)
                        : hover ? Ink.Mix(KitInk.Group, accent, Ink.Light ? 0.06f : 0.12f)
                        : KitInk.Group;
                    Color edge = hover || press ? Ink.Mix(KitInk.Line, accent, 0.60f) : KitInk.Line;
                    SkiaKit.DrawSquircleBox(g, r, rad, bg, edge, 1f * s);

                    float badge = 28f * s;
                    float by = r.Y + (r.Height - badge) / 2f;
                    string hint = isNext ? Lang.T("Berikutnya") : Lang.T("Sebelumnya");
                    float hintH = HintHeight(s), titleH = TitleHeight(s);

                    if (!isNext)
                    {
                        // ← [badge] Sebelumnya / Title
                        KitInk.Draw(g, "\uE72B", Ink.Icons(11.5f * s), hover ? accent : KitInk.Faint, new RectangleF(r.X + 8f * s, r.Y, 18f * s, r.Height), ContentAlignment.MiddleCenter);
                        var br = new RectangleF(r.X + 30f * s, by, badge, badge);
                        DrawBadge(g, br, id, glyph, tile, s);
                        float tx = br.Right + 10f * s;
                        float tw = Math.Max(20f * s, r.Right - tx - 10f * s);
                        KitInk.Draw(g, hint, Ink.Text(11f * s), KitInk.Faint, new RectangleF(tx, r.Y + 7f * s, tw, hintH), ContentAlignment.MiddleLeft);
                        KitInk.Draw(g, title, Ink.Semi(12.5f * s), KitInk.Text, new RectangleF(tx, r.Y + 6f * s + hintH, tw, titleH), ContentAlignment.MiddleLeft);
                    }
                    else
                    {
                        // Berikutnya / Title [badge] →
                        KitInk.Draw(g, "\uE72A", Ink.Icons(11.5f * s), hover ? accent : KitInk.Faint, new RectangleF(r.Right - 26f * s, r.Y, 18f * s, r.Height), ContentAlignment.MiddleCenter);
                        var br = new RectangleF(r.Right - 30f * s - badge, by, badge, badge);
                        DrawBadge(g, br, id, glyph, tile, s);
                        float tx = r.X + 12f * s;
                        float tw = Math.Max(20f * s, br.Left - tx - 10f * s);
                        KitInk.Draw(g, hint, Ink.Text(11f * s), KitInk.Faint, new RectangleF(tx, r.Y + 7f * s, tw, hintH), ContentAlignment.MiddleRight);
                        KitInk.Draw(g, title, Ink.Semi(12.5f * s), KitInk.Text, new RectangleF(tx, r.Y + 6f * s + hintH, tw, titleH), ContentAlignment.MiddleRight);
                    }
                }

                static void DrawBadge(Graphics g, RectangleF br, string id, char glyph, Color tile, float s)
                {
                    if (glyph == KitRow.MarkGlyph || tile.IsEmpty)
                        g.DrawIcon(KitWindow.AppIcon, Rectangle.Round(br));
                    else if (!SettingsArt.DrawTile(g, id, br))
                    {
                        SkiaKit.DrawSquircleBox(g, br, 8f * s, tile);
                        KitInk.Draw(g, Ink.Str(glyph), Ink.Icons(13.5f * s), Ink.On(tile), br, ContentAlignment.MiddleCenter);
                    }
                }
            }

            // Friendly empty state card for search queries with 0 matches
            sealed class SearchEmptyCard : Panel
            {
                readonly float ui;
                readonly Label titleLabel;
                readonly Label tipLabel;

                public SearchEmptyCard(string title, string tip, float ui)
                {
                    this.ui = ui;
                    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                    BackColor = KitInk.Group;
                    TabStop = false;

                    titleLabel = new Label
                    {
                        Text = title,
                        Font = Ink.Semi(14.5f * ui),
                        ForeColor = KitInk.Text,
                        BackColor = KitInk.Group,
                        TextAlign = ContentAlignment.MiddleCenter,
                        AutoSize = false,
                        UseMnemonic = false,
                    };
                    tipLabel = new Label
                    {
                        Text = tip,
                        Font = Ink.Text(12f * ui),
                        ForeColor = KitInk.Sub,
                        BackColor = KitInk.Group,
                        TextAlign = ContentAlignment.MiddleCenter,
                        AutoSize = false,
                        UseMnemonic = false,
                    };
                    Controls.Add(titleLabel);
                    Controls.Add(tipLabel);
                    Height = (int)Math.Ceiling(92 * ui + TitleHeight() + TipHeight());
                }

                float TitleHeight() { return FitLine(24 * ui, titleLabel.Font, 2 * ui); }
                float TipHeight() { return FitLine(20 * ui, tipLabel.Font, 2 * ui); }

                public void Reflow()
                {
                    int pad = (int)(20 * ui);
                    int w = Math.Max(40, Width - pad * 2);
                    titleLabel.SetBounds(pad, (int)(70 * ui), w, (int)Math.Ceiling(TitleHeight()));
                    tipLabel.SetBounds(pad, titleLabel.Bottom + (int)(2 * ui), w, (int)Math.Ceiling(TipHeight()));
                    Invalidate();
                }

                protected override void OnResize(EventArgs e)
                {
                    base.OnResize(e);
                    Reflow();
                }

                protected override void OnPaintBackground(PaintEventArgs e) { }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    KitInk.Smooth(g);
                    g.Clear(KitInk.Window);
                    if (Ink.Tactile && Ink.PatternOn && !Ink.HighContrast)
                    {
                        var sc = Parent as ScrollableControl;
                        int ox = (sc != null ? sc.AutoScrollPosition.X : 0) - Left;
                        int oy = (sc != null ? sc.AutoScrollPosition.Y : 0) - Top;
                        SkiaKit.DrawDeskPaperPattern(g, e.ClipRectangle, ui, ox, oy);
                    }
                    float s = ui;
                    var card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                    SkiaKit.DrawSquircleBox(g, card, 13f * s, KitInk.Group, KitInk.Line, 1f * s);
                    float iconSz = 40f * s;
                    var ir = new RectangleF((Width - iconSz) / 2f, 20f * s, iconSz, iconSz);
                    SkiaKit.DrawSquircleBox(g, ir, 11f * s, KitInk.Hover);
                    KitInk.Draw(g, "\uE721", Ink.Icons(18f * s), KitInk.Sub, ir, ContentAlignment.MiddleCenter);
                }
            }
        }
    }
}

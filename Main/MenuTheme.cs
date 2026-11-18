using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ExileCore.Shared.Nodes;
using Hexa.NET.ImGui;

namespace i16xaNe.Ninja;

/// <summary>
/// The look of the settings menu, the same as in i16xaNe.UltimatumHelper: a palette, the native ImGui colours to match it,
/// and the custom widgets (toggle switch, framed buttons, setting rows, group headings, small-caps titles). Controls of a row
/// wrap onto more lines (<see cref="Flow"/>) instead of running out of a narrow page.
/// The palette comes from the current ExileApi theme (ImGui style colours) or is the built-in dark-and-gold one.
/// </summary>
internal static class MenuTheme
{
    // ---------------- palette (set by PushTheme every frame) ----------------

    public static Vector4 Bg, SidebarBg, PreviewBg, Frame, Separator;
    public static Vector4 Gold, GoldDim, GoldHover; // accent: gold in the built-in look, the theme accent otherwise
    public static Vector4 Text, TextDim, TextSoft;
    public static Vector4 ActiveBg, SegmentBg, SegmentHoverBg, SegmentOnBg, SegmentBorder;
    public static Vector4 Knob, Track, ToggleOff, Mark;

    public static Vector4 Rgb(int r, int g, int b, int a = 255) => new(r / 255f, g / 255f, b / 255f, a / 255f);
    public static uint U32(Vector4 c) => ImGui.GetColorU32(c);
    public static Vector4 Alpha(Vector4 c, float a) => new(c.X, c.Y, c.Z, a);
    public static Vector4 FromColor(SharpDX.Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);

    /// <summary>Opaque mix of two colours (t = 0 -> a, 1 -> b).</summary>
    public static Vector4 Mix(Vector4 a, Vector4 b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, 1f);

    private static float Saturation(Vector4 c)
    {
        var max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        var min = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        return max <= 0.001f ? 0 : (max - min) / max;
    }

    private static float Luma(Vector4 c) => 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z;

    /// <summary>The built-in dark-and-gold palette.</summary>
    private static void LoadGold()
    {
        Bg = Rgb(15, 14, 12);
        SidebarBg = Rgb(18, 17, 15);
        PreviewBg = Rgb(22, 20, 17);
        Frame = Rgb(58, 47, 30);
        Separator = Rgb(40, 35, 27);
        Gold = Rgb(224, 178, 82);
        GoldDim = Rgb(120, 94, 48);
        GoldHover = Rgb(240, 200, 110);
        Text = Rgb(216, 210, 196);
        TextDim = Rgb(140, 133, 122);
        TextSoft = Rgb(196, 189, 176);
        ActiveBg = Rgb(32, 26, 18);
        SegmentBg = Rgb(20, 18, 15);
        SegmentHoverBg = Rgb(28, 25, 20);
        SegmentOnBg = Rgb(43, 33, 18);
        SegmentBorder = Rgb(74, 64, 48);
        Knob = Rgb(26, 21, 16);
        Track = Rgb(58, 50, 38);
        ToggleOff = Rgb(36, 32, 26);
        Mark = Rgb(88, 72, 44);
    }

    /// <summary>
    /// Palette from the ExileApi theme: window background, text colours, and as accent the most saturated of the
    /// theme's check mark / slider / active button / header / tab colours.
    /// </summary>
    private static void LoadFromStyle()
    {
        static Vector4 C(ImGuiCol col) => ImGui.GetStyle().Colors[(int)col];

        var window = C(ImGuiCol.WindowBg);
        Bg = Mix(Rgb(8, 8, 8), window, MathF.Max(window.W, 0.85f));
        Text = Alpha(C(ImGuiCol.Text), 1f);
        TextDim = Mix(Bg, C(ImGuiCol.TextDisabled), MathF.Max(C(ImGuiCol.TextDisabled).W, 0.8f));
        TextSoft = Mix(Text, Bg, 0.12f);

        ImGuiCol[] candidates = [ImGuiCol.CheckMark, ImGuiCol.SliderGrab, ImGuiCol.ButtonActive, ImGuiCol.HeaderActive, ImGuiCol.TabSelected, ImGuiCol.ButtonHovered];
        var accent = candidates.Select(C).OrderByDescending(Saturation).First();
        accent = Alpha(accent, 1f);
        // keep the accent readable on the background
        if (MathF.Abs(Luma(accent) - Luma(Bg)) < 0.3f) accent = Luma(Bg) < 0.5f ? Mix(accent, Rgb(255, 255, 255), 0.35f) : Mix(accent, Rgb(0, 0, 0), 0.35f);

        Gold = accent;
        GoldHover = Mix(accent, Rgb(255, 255, 255), 0.2f);
        GoldDim = Mix(Bg, accent, 0.5f);
        SidebarBg = Mix(Bg, Text, 0.025f);
        PreviewBg = Mix(Bg, Text, 0.045f);
        Frame = Mix(Bg, accent, 0.3f);
        Separator = Mix(Bg, Text, 0.1f);
        ActiveBg = Mix(Bg, accent, 0.13f);
        var frameBg = C(ImGuiCol.FrameBg);
        SegmentBg = Mix(Bg, frameBg, MathF.Max(frameBg.W, 0.5f));
        SegmentHoverBg = Mix(SegmentBg, accent, 0.08f);
        SegmentOnBg = Mix(Bg, accent, 0.2f);
        SegmentBorder = Mix(Bg, Text, 0.22f);
        Knob = Bg;
        Track = Mix(Bg, Text, 0.18f);
        ToggleOff = Mix(Bg, Text, 0.08f);
        Mark = Mix(Bg, accent, 0.4f);
    }

    // ---------------- native widgets in the same colours ----------------

    /// <summary>Native ImGui colours for the built-in look; with the theme look only the child background is cleared.</summary>
    private static (ImGuiCol, Vector4)[] GoldColours() =>
    [
        (ImGuiCol.Text, Text), (ImGuiCol.TextDisabled, TextDim),
        (ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0)), (ImGuiCol.PopupBg, Rgb(18, 17, 15, 250)),
        (ImGuiCol.Border, SegmentBorder), (ImGuiCol.FrameBg, SegmentBg), (ImGuiCol.FrameBgHovered, Rgb(30, 26, 20)),
        (ImGuiCol.FrameBgActive, SegmentOnBg), (ImGuiCol.Button, Rgb(30, 26, 20)), (ImGuiCol.ButtonHovered, SegmentOnBg),
        (ImGuiCol.ButtonActive, Rgb(60, 46, 24)), (ImGuiCol.Header, SegmentOnBg), (ImGuiCol.HeaderHovered, Rgb(52, 40, 22)),
        (ImGuiCol.HeaderActive, Rgb(60, 46, 24)), (ImGuiCol.CheckMark, Gold), (ImGuiCol.SliderGrab, Gold),
        (ImGuiCol.SliderGrabActive, GoldHover), (ImGuiCol.TableHeaderBg, Rgb(24, 21, 17)),
        (ImGuiCol.TableRowBg, new Vector4(0, 0, 0, 0)), (ImGuiCol.TableRowBgAlt, Rgb(255, 240, 210, 8)),
        (ImGuiCol.TableBorderLight, Separator), (ImGuiCol.TableBorderStrong, Frame),
        (ImGuiCol.ScrollbarBg, new Vector4(0, 0, 0, 0)), (ImGuiCol.ScrollbarGrab, Track),
        (ImGuiCol.ScrollbarGrabHovered, GoldDim), (ImGuiCol.ScrollbarGrabActive, Gold),
        (ImGuiCol.TextSelectedBg, Rgb(224, 178, 82, 90)), (ImGuiCol.ModalWindowDimBg, Rgb(0, 0, 0, 150)),
        (ImGuiCol.TitleBgActive, SegmentOnBg), (ImGuiCol.TitleBg, SegmentBg),
        (ImGuiCol.Separator, Separator),
    ];

    private static int _pushedColours;

    /// <param name="fromTheme">true: colours from the ExileApi theme; false: the built-in dark-and-gold look.</param>
    public static void PushTheme(bool fromTheme)
    {
        (ImGuiCol, Vector4)[] colours;
        if (fromTheme)
        {
            LoadFromStyle();
            colours = [(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0))];
        }
        else
        {
            LoadGold();
            colours = GoldColours();
        }

        foreach (var (col, value) in colours) ImGui.PushStyleColor(col, value);
        _pushedColours = colours.Length;
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 2f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 2f);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 10f);
    }

    public static void PopTheme()
    {
        ImGui.PopStyleVar(4);
        ImGui.PopStyleColor(_pushedColours);
    }

    // ---------------- text ----------------

    /// <summary>Text at a scale of the current font; <paramref name="bold"/> draws it twice, half a pixel apart.</summary>
    public static void Text2(ImDrawListPtr dl, string text, Vector2 pos, float scale, Vector4 color, bool bold = false)
    {
        var size = ImGui.GetFontSize() * scale;
        AddText(dl, size, pos, U32(color), text);
        if (bold) AddText(dl, size, pos + new Vector2(0.6f, 0), U32(color), text);
    }

    /// <summary>Text in the current font at a size in pixels (Hexa.NET.ImGui takes the font only as a pointer).</summary>
    public static unsafe void AddText(ImDrawListPtr dl, float size, Vector2 pos, uint color, string text) =>
        dl.AddText(ImGui.GetFont().Handle, size, pos, color, text);

    public static Vector2 Measure(string text, float scale = 1f) => ImGui.CalcTextSize(text) * scale;

    /// <summary>Small caps: capitals at full size, the rest as smaller capitals on the same baseline. Returns the width.</summary>
    public static float SmallCaps(ImDrawListPtr dl, string text, Vector2 pos, float scale, Vector4 color)
    {
        var x = pos.X;
        var full = scale;
        var small = scale * 0.78f;
        var fullH = Measure("A", full).Y;
        foreach (var ch in text)
        {
            var isSmall = char.IsLower(ch);
            var s = isSmall ? small : full;
            var glyph = char.ToUpperInvariant(ch).ToString();
            var h = Measure("A", s).Y;
            Text2(dl, glyph, new Vector2(x, pos.Y + (fullH - h) * 0.8f), s, color, true);
            x += Measure(glyph, s).X + scale * 0.6f;
        }

        return x - pos.X;
    }

    /// <summary>Letter-spaced caption, e.g. "PREVIEW".</summary>
    public static void Spaced(ImDrawListPtr dl, string text, Vector2 pos, Vector4 color, float spacing = 2.5f)
    {
        var x = pos.X;
        foreach (var ch in text)
        {
            var s = ch.ToString();
            dl.AddText(new Vector2(x, pos.Y), U32(color), s);
            x += ImGui.CalcTextSize(s).X + spacing;
        }
    }

    /// <summary>Wraps text to the width; returns the lines.</summary>
    public static string[] Wrap(string text, float width)
    {
        var lines = new List<string>();
        foreach (var paragraph in (text ?? "").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (line.Length > 0 && ImGui.CalcTextSize(candidate).X > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = candidate;
                }
            }

            lines.Add(line);
        }

        return lines.ToArray();
    }

    /// <summary>Small filled triangle pointing right or left (the font has no arrow glyphs).</summary>
    public static void Arrow(ImDrawListPtr dl, Vector2 c, float size, Vector4 color, bool left)
    {
        var h = size / 2;
        var col = U32(color);
        if (left) dl.AddTriangleFilled(new Vector2(c.X + h * 0.8f, c.Y - h), new Vector2(c.X + h * 0.8f, c.Y + h), new Vector2(c.X - h, c.Y), col);
        else dl.AddTriangleFilled(new Vector2(c.X - h * 0.8f, c.Y - h), new Vector2(c.X - h * 0.8f, c.Y + h), new Vector2(c.X + h, c.Y), col);
    }

    public static void Diamond(ImDrawListPtr dl, Vector2 c, float r, Vector4 color) =>
        dl.AddQuadFilled(new Vector2(c.X, c.Y - r), new Vector2(c.X + r, c.Y), new Vector2(c.X, c.Y + r), new Vector2(c.X - r, c.Y), U32(color));

    public static void DashedRect(ImDrawListPtr dl, Vector2 min, Vector2 max, Vector4 color, float dash = 5f, float gap = 4f)
    {
        var col = U32(color);

        void Dashes(Vector2 a, Vector2 b)
        {
            var len = Vector2.Distance(a, b);
            if (len <= 0) return;
            var dir = (b - a) / len;
            for (var t = 0f; t < len; t += dash + gap) dl.AddLine(a + dir * t, a + dir * MathF.Min(t + dash, len), col, 1f);
        }

        Dashes(min, new Vector2(max.X, min.Y));
        Dashes(new Vector2(max.X, min.Y), max);
        Dashes(max, new Vector2(min.X, max.Y));
        Dashes(new Vector2(min.X, max.Y), min);
    }

    // ---------------- controls (drawn at the cursor) ----------------

    public const float ControlHeight = 34f;
    public static readonly Vector2 ToggleSize = new(52, 28);

    /// <summary>Pill switch: accent with a dark knob on the right when on.</summary>
    public static bool Toggle(string id, ToggleNode node)
    {
        var v = node.Value;
        if (!Toggle(id, ref v)) return false;
        node.Value = v;
        return true;
    }

    public static bool Toggle(string id, ref bool value)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, ToggleSize);
        var hovered = ImGui.IsItemHovered();
        if (clicked) value = !value;

        var dl = ImGui.GetWindowDrawList();
        var max = pos + ToggleSize;
        var r = ToggleSize.Y / 2;
        if (value)
        {
            dl.AddRectFilled(pos, max, U32(hovered ? GoldHover : Gold), r);
            dl.AddCircleFilled(new Vector2(max.X - r, pos.Y + r), r - 4, U32(Knob), 24);
        }
        else
        {
            dl.AddRectFilled(pos, max, U32(ToggleOff), r);
            dl.AddRect(pos, max, U32(hovered ? GoldDim : SegmentBorder), r, 1f);
            dl.AddCircleFilled(new Vector2(pos.X + r, pos.Y + r), r - 5, U32(TextDim), 24);
        }

        if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return clicked;
    }

    private const float SegmentPad = 16f, SegmentGap = 6f;

    /// <summary>Vertical gap between two lines of a control that wraps.</summary>
    public const float LineGap = 8f;

    private static float SegmentWidth(string item) => ImGui.CalcTextSize(item).X + SegmentPad * 2;

    /// <summary>The width of the framed buttons on one line.</summary>
    public static float SegmentedWidth(IReadOnlyList<string> items) =>
        items.Sum(SegmentWidth) + SegmentGap * Math.Max(0, items.Count - 1);

    /// <summary>The widths of the framed buttons, each with the gap before it, as pieces for <see cref="Flow"/>.</summary>
    public static (float[] Widths, float[] Gaps) SegmentPieces(IReadOnlyList<string> items) =>
        (items.Select(SegmentWidth).ToArray(), Enumerable.Repeat(SegmentGap, items.Count).ToArray());

    /// <summary>
    /// Pieces left to right, a new line when the next one does not fit into <paramref name="maxWidth"/>. Returns where each
    /// piece starts, from the top left corner of the block; <paramref name="size"/> is the whole block. Every line is a control high.
    /// </summary>
    /// <param name="gaps">The gap before each piece; dropped at the start of a line</param>
    public static Vector2[] Flow(IReadOnlyList<float> widths, IReadOnlyList<float> gaps, float maxWidth, out Vector2 size)
    {
        var at = new Vector2[widths.Count];
        float x = 0, y = 0, right = 0;
        for (var i = 0; i < widths.Count; i++)
        {
            var gap = i == 0 ? 0 : gaps[i];
            if (i > 0 && x + gap + widths[i] > maxWidth + 0.5f)
            {
                x = 0;
                gap = 0;
                y += ControlHeight + LineGap;
            }

            x += gap;
            at[i] = new Vector2(x, y);
            x += widths[i];
            right = MathF.Max(right, x);
        }

        size = new Vector2(right, y + ControlHeight);
        return at;
    }

    /// <summary>
    /// Framed buttons, the selected one in the accent colour; they go on as many lines as <paramref name="maxWidth"/> needs.
    /// Returns the clicked index, or -1.
    /// </summary>
    public static int Segmented(string id, IReadOnlyList<string> items, int selected, float maxWidth = float.MaxValue)
    {
        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var (widths, gaps) = SegmentPieces(items);
        var at = Flow(widths, gaps, maxWidth, out _);
        var clicked = -1;
        for (var i = 0; i < items.Count; i++)
        {
            var pos = origin + at[i];
            var w = widths[i];
            ImGui.SetCursorScreenPos(pos);
            if (ImGui.InvisibleButton($"{id}.{i}", new Vector2(w, ControlHeight))) clicked = i;
            var hovered = ImGui.IsItemHovered();
            var on = i == selected;
            var max = pos + new Vector2(w, ControlHeight);
            dl.AddRectFilled(pos, max, U32(on ? SegmentOnBg : hovered ? SegmentHoverBg : SegmentBg), 2f);
            dl.AddRect(pos, max, U32(on ? Gold : hovered ? GoldDim : SegmentBorder), 2f, on ? 1.5f : 1f);
            var ts = ImGui.CalcTextSize(items[i]);
            dl.AddText(pos + new Vector2((w - ts.X) / 2, (ControlHeight - ts.Y) / 2), U32(on ? Gold : Text), items[i]);
            if (hovered && !on) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    // ---------------- rows ----------------

    public const float RowHeight = 58f;
    private const float LabelScale = 1.08f;

    /// <summary>A row with a control of a fixed size.</summary>
    public static void Row(string label, string help, Vector2 controlSize, Action control, bool enabled = true, Vector4? labelColor = null) =>
        Row(label, help, _ => controlSize, (_, _) => control(), enabled, labelColor);

    /// <summary>
    /// One setting: label on the left (hover it for <paramref name="help"/>), the control right-aligned, a thin line under it.
    /// When the control does not fit beside the label on one line it goes under the label, with the whole width to wrap in.
    /// </summary>
    /// <param name="measure">The size of the control when it may take this width at most</param>
    /// <param name="control">Draws the control at the cursor: the width it may take, and whether it stands under the label</param>
    public static void Row(string label, string help, Func<float, Vector2> measure, Action<float, bool> control, bool enabled = true,
        Vector4? labelColor = null)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;

        var labelSize = Measure(label, LabelScale);
        var helpWidth = string.IsNullOrEmpty(help) ? 0 : 28;
        var room = w - labelSize.X - helpWidth - 24;
        var size = measure(MathF.Max(room, 1));
        var stacked = size.X > room || size.Y > ControlHeight + 0.5f;
        if (stacked) size = measure(w);
        var labelPos = stacked
            ? new Vector2(start.X, start.Y + 14)
            : new Vector2(start.X, start.Y + (RowHeight - labelSize.Y) / 2);
        var height = stacked ? 14 + labelSize.Y + 10 + size.Y + 14 : RowHeight;

        Text2(dl, label, labelPos, LabelScale, enabled ? labelColor ?? Text : TextDim);
        if (helpWidth > 0)
        {
            var c = new Vector2(labelPos.X + labelSize.X + 13, labelPos.Y + labelSize.Y / 2);
            dl.AddCircle(c, 7f, U32(GoldDim), 16, 1f);
            var q = ImGui.CalcTextSize("?") * 0.85f;
            Text2(dl, "?", c - q / 2, 0.85f, GoldDim);
            // not through a popup or another window lying over the label
            if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(labelPos, new Vector2(c.X + 8, labelPos.Y + labelSize.Y + 2))) Tip(help);
        }

        ImGui.SetCursorScreenPos(stacked
            ? new Vector2(start.X, labelPos.Y + labelSize.Y + 10)
            : new Vector2(start.X + w - size.X, start.Y + (RowHeight - size.Y) / 2));
        if (!enabled) ImGui.BeginDisabled();
        try
        {
            control(stacked ? w : MathF.Max(room, size.X), stacked);
        }
        finally
        {
            if (!enabled) ImGui.EndDisabled();
        }

        dl.AddLine(new Vector2(start.X, start.Y + height), new Vector2(start.X + w, start.Y + height), U32(Separator), 1f);
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + height + 1));
        ImGui.Dummy(new Vector2(w, 1));
    }

    /// <summary>
    /// A heading over a group of rows: spaced capitals in the accent colour and a line under them. On a narrow page a
    /// heading that does not fit loses the spacing and wraps.
    /// </summary>
    public static void Group(string title)
    {
        ImGui.Dummy(new Vector2(1, 16));
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var lineHeight = ImGui.GetTextLineHeight();
        var caps = title.ToUpperInvariant();
        const float spacing = 1.5f;
        var spacedWidth = caps.Sum(ch => ImGui.CalcTextSize(ch.ToString()).X + spacing);
        var lines = 1;
        if (spacedWidth <= w)
        {
            Spaced(dl, caps, pos, Gold, spacing);
        }
        else
        {
            var wrapped = Wrap(caps, w);
            for (var i = 0; i < wrapped.Length; i++) dl.AddText(pos + new Vector2(0, i * (lineHeight + 2)), U32(Gold), wrapped[i]);
            lines = wrapped.Length;
        }

        var y = pos.Y + lines * lineHeight + (lines - 1) * 2 + 8;
        dl.AddLine(new Vector2(pos.X, y), new Vector2(pos.X + w, y), U32(Separator), 1f);
        ImGui.SetCursorScreenPos(new Vector2(pos.X, y + 1));
        ImGui.Dummy(new Vector2(w, 1));
    }

    public static void Tip(string text)
    {
        if (!ImGui.BeginTooltip()) return;
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 28);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }
}

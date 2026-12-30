using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace TirelessShopper.UI;

/// <summary>Reusable pieces built on top of ImGui.</summary>
internal sealed class Widgets(App app)
{
    public float Scale => app.Scale;

    public Vector2 S(float x, float y) => new Vector2(x, y) * app.Scale;

    public static void Text(string text, Vector4 color)
    {
        using var _ = ImRaii.PushColor(ImGuiCol.Text, color);
        ImGui.Text(text);
    }

    public static void Wrapped(string text, Vector4 color)
    {
        using var _ = ImRaii.PushColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
    }

    public void Icon(FontAwesomeIcon icon, Vector4 color)
    {
        using var font = app.PushIconFont();
        Text(icon.ToIconString(), color);
    }

    public void Heading(string text, string? description = null)
    {
        ImGui.SetWindowFontScale(1.25f);
        ImGui.Text(text);
        ImGui.SetWindowFontScale(1f);
        if (description is not null)
            Wrapped(description, Theme.Muted);
    }

    public void SectionTitle(string text, string? description = null)
    {
        ImGui.Dummy(this.S(0, 4));
        Text(text, Theme.Accent);
        if (description is not null)
            Wrapped(description, Theme.Muted);
        ImGui.Dummy(this.S(0, 1));
    }

    /// <summary>Shows a tooltip for the previous item, even if that is disabled.</summary>
    public void Tooltip(string text)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            return;

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.S(10, 8));
        using var tooltip = ImRaii.Tooltip();
        using var wrap = ImRaii.TextWrapPos(320 * this.Scale);
        ImGui.Text(text);
    }

    /// <summary>A button with an icon in front of its label.</summary>
    public bool Button(string id, FontAwesomeIcon icon, string label, Vector4? color = null, bool enabled = true, float width = 0, bool filled = false)
    {
        var glyph = icon.ToIconString();
        Vector2 iconSize;
        using (app.PushIconFont())
            iconSize = ImGui.CalcTextSize(glyph);
        var textSize = label.Length > 0 ? ImGui.CalcTextSize(label) : Vector2.Zero;
        var gap = label.Length > 0 ? 8 * this.Scale : 0;
        var padding = ImGui.GetStyle().FramePadding;
        var content = iconSize.X + gap + textSize.X;
        var height = ImGui.GetFrameHeight();
        var size = new Vector2(width > 0 ? width : Math.Max(content + (padding.X * 2), height), height);

        using var disabled = ImRaii.Disabled(!enabled);
        var origin = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size) && enabled;
        var hovered = enabled && ImGui.IsItemHovered();
        var held = enabled && ImGui.IsItemActive();

        var tint = color ?? Theme.Text;
        var background = filled
            ? tint.Fade(held ? 0.75f : hovered ? 1f : 0.88f)
            : color is null
                ? held ? Theme.PanelActive : hovered ? Theme.PanelHover : Theme.Panel
                : tint.Fade(held ? 0.32f : hovered ? 0.26f : 0.15f);
        var foreground = filled ? Theme.Sidebar : tint;
        var alpha = enabled ? 1f : 0.4f;

        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, background.Fade(alpha).U32(), 5 * this.Scale);
        var start = origin + new Vector2((size.X - content) / 2, 0);
        using (app.PushIconFont())
            draw.AddText(start + new Vector2(0, (height - iconSize.Y) / 2), foreground.Fade(alpha).U32(), glyph);
        if (label.Length > 0)
            draw.AddText(start + new Vector2(iconSize.X + gap, (height - textSize.Y) / 2), foreground.Fade(alpha).U32(), label);
        return clicked;
    }

    /// <summary>A square button without a background until hovered.</summary>
    public bool IconButton(string id, FontAwesomeIcon icon, string tooltip, Vector4? color = null, bool enabled = true)
    {
        var glyph = icon.ToIconString();
        var size = new Vector2(ImGui.GetFrameHeight());
        using var disabled = ImRaii.Disabled(!enabled);
        var origin = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size) && enabled;
        var hovered = enabled && ImGui.IsItemHovered();

        var draw = ImGui.GetWindowDrawList();
        if (hovered)
            draw.AddRectFilled(origin, origin + size, Theme.PanelActive.U32(), 5 * this.Scale);
        using (app.PushIconFont())
        {
            var glyphSize = ImGui.CalcTextSize(glyph);
            var tint = hovered && color is null ? Theme.Text : color ?? Theme.Faint;
            draw.AddText(origin + ((size - glyphSize) / 2), tint.Fade(enabled ? 1 : 0.35f).U32(), glyph);
        }

        this.Tooltip(tooltip);
        return clicked;
    }

    /// <summary>A small rounded label.</summary>
    public void Pill(string text, Vector4 color)
    {
        var padding = this.S(8, 2);
        var size = ImGui.CalcTextSize(text) + (padding * 2);
        var origin = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, color.Fade(0.16f).U32(), size.Y / 2);
        draw.AddText(origin + padding, color.U32(), text);
    }

    private static string ChipText(string label, int? count) => count is null ? label : $"{label}  {count}";

    /// <summary>One option of a row of mutually exclusive filters.</summary>
    public bool Chip(string label, int? count, bool active, Vector4 color)
    {
        var text = ChipText(label, count);
        using var colors = ImRaii.PushColor(ImGuiCol.Button, active ? color.Fade(0.22f) : Vector4.Zero)
            .Push(ImGuiCol.ButtonHovered, color.Fade(active ? 0.28f : 0.12f))
            .Push(ImGuiCol.ButtonActive, color.Fade(0.34f))
            .Push(ImGuiCol.Text, active ? color : Theme.Muted);
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2).Push(ImGuiStyleVar.FrameBorderSize, 0);
        return ImGui.Button($"{text}###{label}");
    }

    public bool Toggle(string label, bool value, Action<bool> set, string? help = null)
    {
        var height = ImGui.GetTextLineHeight() * 1.15f;
        var width = height * 1.8f;
        var origin = ImGui.GetCursorScreenPos();
        var textSize = ImGui.CalcTextSize(label);
        var clicked = ImGui.InvisibleButton($"##toggle{label}", new Vector2(width + (10 * this.Scale) + textSize.X, height));
        var hovered = ImGui.IsItemHovered();
        if (help is not null)
            this.Tooltip(help);

        var draw = ImGui.GetWindowDrawList();
        var track = value ? Theme.Accent.Fade(hovered ? 1f : 0.85f) : hovered ? Theme.PanelActive : Theme.Line;
        draw.AddRectFilled(origin, origin + new Vector2(width, height), track.U32(), height / 2);
        var radius = (height / 2) - (2.5f * this.Scale);
        var knob = origin + new Vector2(value ? width - (height / 2) : height / 2, height / 2);
        draw.AddCircleFilled(knob, radius, (value ? Theme.Sidebar : Theme.Muted).U32());
        draw.AddText(origin + new Vector2(width + (10 * this.Scale), (height - textSize.Y) / 2), Theme.Text.U32(), label);

        if (clicked)
            set(!value);
        return clicked;
    }

    public void Number(string label, int value, int min, int max, Action<int> set, string unit = "", string? help = null, int step = 1)
    {
        ImGui.SetNextItemWidth(130 * this.Scale);
        if (ImGui.InputInt($"##{label}", ref value, step, step * 10))
            set(Math.Clamp(value, min, max));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.Text(label);
        if (help is not null)
            this.Tooltip(help);
        if (unit.Length > 0)
        {
            ImGui.SameLine();
            Text(unit, Theme.Faint);
        }
    }

    public void EnumCombo<T>(string id, T value, Func<T, string> name, Action<T> set, float width)
        where T : struct, Enum
    {
        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo(id, name(value));
        if (!combo)
            return;

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, this.S(8, 6));
        foreach (var option in Enum.GetValues<T>())
        {
            if (ImGui.Selectable(name(option), EqualityComparer<T>.Default.Equals(option, value)))
                set(option);
        }
    }

    public void ProgressBar(float fraction, Vector4 color, float height)
    {
        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, height * this.Scale);
        ImGui.Dummy(size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, Theme.Line.U32(), size.Y / 2);
        if (fraction > 0)
        {
            var filled = new Vector2(Math.Max(size.Y, size.X * Math.Clamp(fraction, 0, 1)), size.Y);
            draw.AddRectFilled(origin, origin + filled, color.U32(), size.Y / 2);
        }
    }

    /// <summary>Text centered in the remaining space, for empty states.</summary>
    public void Empty(FontAwesomeIcon icon, string title, string hint)
    {
        var region = ImGui.GetContentRegionAvail();
        var start = ImGui.GetCursorPos();
        var line = ImGui.GetTextLineHeightWithSpacing();
        var y = start.Y + Math.Max(0, (region.Y - (line * 4)) / 2);
        using (app.PushIconFont())
        {
            var size = ImGui.CalcTextSize(icon.ToIconString());
            ImGui.SetCursorPos(new Vector2(start.X + ((region.X - size.X) / 2), y));
            Text(icon.ToIconString(), Theme.Faint);
        }

        foreach (var (text, color) in new[] { (title, Theme.Text), (hint, Theme.Muted) })
        {
            ImGui.SetCursorPosX(start.X + Math.Max(0, (region.X - ImGui.CalcTextSize(text).X) / 2));
            Text(text, color);
        }
    }
}

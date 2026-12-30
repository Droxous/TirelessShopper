using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace TirelessShopper.UI;

/// <summary>Colors and window style.</summary>
internal static class Theme
{
    // The colors of Tireless: a night blue, and the blue of an aetheryte as the only light.
    public static readonly Vector4 Background = Rgb(0x0D131D);
    public static readonly Vector4 Sidebar = Rgb(0x0A0F17);
    public static readonly Vector4 Panel = Rgb(0x18212F);
    public static readonly Vector4 PanelHover = Rgb(0x212C3D);
    public static readonly Vector4 PanelActive = Rgb(0x2B384C);
    public static readonly Vector4 Line = Rgb(0x283447);

    public static readonly Vector4 Text = Rgb(0xE6EBF2);
    public static readonly Vector4 Muted = Rgb(0x97A5B8);
    public static readonly Vector4 Faint = Rgb(0x6A788C);

    public static readonly Vector4 Accent = Rgb(0x5BC4E8);
    public static readonly Vector4 Good = Rgb(0x5FD08A);
    public static readonly Vector4 Warning = Rgb(0xF0A95B);
    public static readonly Vector4 Danger = Rgb(0xEC7368);

    public static Vector4 Fade(this Vector4 color, float alpha) => color with { W = color.W * alpha };

    public static uint U32(this Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);

    /// <summary>Applies the style. Has to be in effect before the window begins.</summary>
    public static IDisposable Push(float scale)
    {
        var colors = ImRaii.PushColor(ImGuiCol.WindowBg, Background)
            .Push(ImGuiCol.ChildBg, Vector4.Zero)
            .Push(ImGuiCol.PopupBg, Rgb(0x121A26))
            .Push(ImGuiCol.TitleBg, Sidebar)
            .Push(ImGuiCol.TitleBgActive, Sidebar)
            .Push(ImGuiCol.TitleBgCollapsed, Sidebar)
            .Push(ImGuiCol.Border, Line)
            .Push(ImGuiCol.Separator, Line)
            .Push(ImGuiCol.Text, Text)
            .Push(ImGuiCol.TextDisabled, Muted)
            .Push(ImGuiCol.FrameBg, Panel)
            .Push(ImGuiCol.FrameBgHovered, PanelHover)
            .Push(ImGuiCol.FrameBgActive, PanelActive)
            .Push(ImGuiCol.Button, Panel)
            .Push(ImGuiCol.ButtonHovered, PanelHover)
            .Push(ImGuiCol.ButtonActive, PanelActive)
            .Push(ImGuiCol.Header, PanelHover)
            .Push(ImGuiCol.HeaderHovered, PanelHover)
            .Push(ImGuiCol.HeaderActive, PanelActive)
            .Push(ImGuiCol.CheckMark, Accent)
            .Push(ImGuiCol.SliderGrab, Accent)
            .Push(ImGuiCol.SliderGrabActive, Accent)
            .Push(ImGuiCol.TableHeaderBg, Sidebar)
            .Push(ImGuiCol.TableRowBg, Vector4.Zero)
            .Push(ImGuiCol.TableRowBgAlt, new Vector4(1, 1, 1, 0.015f))
            .Push(ImGuiCol.TableBorderLight, Line.Fade(0.6f))
            .Push(ImGuiCol.TableBorderStrong, Line)
            .Push(ImGuiCol.ScrollbarBg, Vector4.Zero)
            .Push(ImGuiCol.ScrollbarGrab, PanelActive)
            .Push(ImGuiCol.Tab, Vector4.Zero)
            .Push(ImGuiCol.TabHovered, PanelHover)
            .Push(ImGuiCol.TabActive, PanelActive)
            .Push(ImGuiCol.TabUnfocused, Vector4.Zero)
            .Push(ImGuiCol.TabUnfocusedActive, PanelActive)
            .Push(ImGuiCol.ResizeGrip, Line)
            .Push(ImGuiCol.ResizeGripHovered, PanelActive)
            .Push(ImGuiCol.ResizeGripActive, Accent)
            .Push(ImGuiCol.TextSelectedBg, Accent.Fade(0.35f))
            .Push(ImGuiCol.NavHighlight, Accent.Fade(0.6f));
        var styles = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 8 * scale)
            .Push(ImGuiStyleVar.ChildRounding, 6 * scale)
            .Push(ImGuiStyleVar.FrameRounding, 5 * scale)
            .Push(ImGuiStyleVar.PopupRounding, 6 * scale)
            .Push(ImGuiStyleVar.GrabRounding, 5 * scale)
            .Push(ImGuiStyleVar.TabRounding, 5 * scale)
            .Push(ImGuiStyleVar.ScrollbarRounding, 6 * scale)
            .Push(ImGuiStyleVar.ScrollbarSize, 10 * scale)
            .Push(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.FramePadding, new Vector2(10, 6) * scale)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8, 8) * scale)
            .Push(ImGuiStyleVar.CellPadding, new Vector2(8, 5) * scale)
            .Push(ImGuiStyleVar.FrameBorderSize, 1)
            .Push(ImGuiStyleVar.WindowBorderSize, 1)
            .Push(ImGuiStyleVar.PopupBorderSize, 1);
        return new Scope(colors, styles);
    }

    private static Vector4 Rgb(uint value) =>
        new(((value >> 16) & 0xFF) / 255f, ((value >> 8) & 0xFF) / 255f, (value & 0xFF) / 255f, 1);

    private sealed class Scope(IDisposable colors, IDisposable styles) : IDisposable
    {
        public void Dispose()
        {
            styles.Dispose();
            colors.Dispose();
        }
    }
}

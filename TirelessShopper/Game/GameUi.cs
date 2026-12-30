using System.Text;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

namespace TirelessShopper.Game;

/// <summary>A value that goes along with a click. Some windows look at the type too.</summary>
internal readonly struct ClickValue
{
    public AtkValue Value { get; private init; }

    public static implicit operator ClickValue(int value) => new() { Value = new AtkValue { Type = AtkValueType.Int, Int = value } };

    public static implicit operator ClickValue(uint value) => new() { Value = new AtkValue { Type = AtkValueType.UInt, UInt = value } };

    public static implicit operator ClickValue(bool value) => new() { Value = new AtkValue { Type = AtkValueType.Bool, Byte = value ? (byte)1 : (byte)0 } };
}

/// <summary>Small helpers around native windows. Framework thread only.</summary>
internal static unsafe class GameUi
{
    public const string YesNo = "SelectYesno";
    public const string Talk = "Talk";

    /// <summary>The state flags the game sets on a click that advances dialogue.</summary>
    private const byte DialogueClickFlags = 132;

    private static readonly string[] Menus = ["SelectString", "SelectIconString"];

    public static AtkUnitBase* Get(string name)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return null;

        var addon = manager->GetAddonByName(name);
        return addon != null && addon->IsVisible && addon->IsReady && addon->UldManager.LoadedState == AtkLoadState.Loaded ? addon : null;
    }

    public static bool IsOpen(string name) => Get(name) != null;

    /// <summary>Reports a user interaction to a window, the same way its own buttons do.</summary>
    public static bool Send(string name, int argument)
    {
        var addon = Get(name);
        return addon != null && addon->FireCallbackInt(argument);
    }

    public static bool Send(string name, params ReadOnlySpan<ClickValue> arguments)
    {
        var addon = Get(name);
        if (addon == null)
            return false;

        var values = stackalloc AtkValue[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
            values[i] = arguments[i].Value;
        addon->FireCallback((uint)arguments.Length, values, true);
        return true;
    }

    public static bool Close(string name)
    {
        var addon = Get(name);
        if (addon == null)
            return false;
        addon->Close(true);
        return true;
    }

    /// <summary>Presses a button of a window. Returns false when it is disabled.</summary>
    public static bool Click(AtkUnitBase* addon, AtkComponentButton* button)
    {
        if (addon == null || button == null || !button->IsEnabled || button->OwnerNode == null)
            return false;

        var click = button->OwnerNode->AtkResNode.AtkEventManager.Event;
        if (click == null)
            return false;
        addon->ReceiveEvent(click->State.EventType, (int)click->Param, click);
        return true;
    }

    public static bool Answer(bool yes)
    {
        if (!IsOpen(YesNo))
            return false;
        Send(YesNo, yes ? 0 : 1);
        return true;
    }

    /// <summary>The question that is open, or null.</summary>
    public static string? Question()
    {
        var addon = (AddonSelectYesno*)Get(YesNo);
        return addon == null || addon->PromptText == null ? null : addon->PromptText->NodeText.ExtractText();
    }

    public static bool AdvanceDialogue()
    {
        var addon = Get(Talk);
        if (addon == null)
            return false;

        var atkEvent = new AtkEvent
        {
            Listener = (AtkEventListener*)addon,
            Target = &AtkStage.Instance()->AtkEventTarget,
            State = new AtkEventState { StateFlags = (AtkEventStateFlags)DialogueClickFlags },
        };
        var data = default(AtkEventData);
        addon->ReceiveEvent(AtkEventType.MouseDown, 0, &atkEvent, &data);
        addon->ReceiveEvent(AtkEventType.MouseClick, 0, &atkEvent, &data);
        addon->ReceiveEvent(AtkEventType.MouseUp, 0, &atkEvent, &data);
        return true;
    }

    /// <summary>The entries of the list that a dialogue shows, or null when there is none.</summary>
    public static string[]? MenuEntries()
    {
        var plain = (AddonSelectString*)Get(Menus[0]);
        if (plain != null)
            return Read(ref plain->PopupMenu.PopupMenu);
        var icons = (AddonSelectIconString*)Get(Menus[1]);
        return icons == null ? null : Read(ref icons->PopupMenu.PopupMenu);
    }

    /// <summary>Picks an entry of whatever list is open.</summary>
    public static bool Pick(int index) => MenuEntries() is { } entries && index >= 0 && index < entries.Length && Menus.Any(x => Send(x, index));

    public static bool LeaveMenu() => Menus.Any(x => Send(x, -1));

    /// <summary>The number of the list that is open, or 0.</summary>
    public static uint MenuId()
    {
        foreach (var name in Menus)
        {
            var addon = Get(name);
            if (addon != null)
                return addon->Id;
        }

        return 0;
    }

    public static int ValueCount(string name)
    {
        var addon = Get(name);
        return addon == null ? 0 : addon->AtkValuesCount;
    }

    /// <summary>A number that a window shows or keeps. Null when it has something else there.</summary>
    public static long? Number(string name, int index)
    {
        var addon = Get(name);
        if (addon == null || index < 0 || index >= addon->AtkValuesCount)
            return null;
        var value = addon->AtkValues[index];
        return value.Type switch
        {
            AtkValueType.Int => value.Int,
            AtkValueType.UInt => value.UInt,
            AtkValueType.Bool => value.Byte != 0 ? 1 : 0,
            _ => null,
        };
    }

    public static string? Text(string name, int index)
    {
        var addon = Get(name);
        if (addon == null || index < 0 || index >= addon->AtkValuesCount)
            return null;
        var value = addon->AtkValues[index];
        return value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString && value.String.Value != null
            ? value.String.ExtractText()
            : null;
    }

    /// <summary>Checks that all fixed parts of a text of the Addon sheet appear in order, whatever the client's language is.</summary>
    public static bool Matches(string shown, uint addonText)
    {
        var position = 0;
        var found = false;
        foreach (var payload in Svc.Data.GetExcelSheet<Addon>().GetRow(addonText).Text)
        {
            if (payload.Type != ReadOnlySePayloadType.Text)
                continue;
            var part = Encoding.UTF8.GetString(payload.Body.Span).Trim();
            if (part.Length == 0)
                continue;

            var index = shown.IndexOf(part, position, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return false;
            position = index + part.Length;
            found = true;
        }

        return found;
    }

    private static string[] Read(ref FFXIVClientStructs.FFXIV.Client.UI.PopupMenu menu)
    {
        var entries = new string[Math.Max(menu.EntryCount, 0)];
        for (var i = 0; i < entries.Length; i++)
            entries[i] = menu.EntryNames[i].Value == null ? "" : menu.EntryNames[i].ExtractText();
        return entries;
    }
}

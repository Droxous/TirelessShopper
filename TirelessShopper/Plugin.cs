using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using TirelessShopper.UI;

namespace TirelessShopper;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/tshop";

    private static readonly (string Option, string Description)[] Options =
    [
        ("start", "Start a shopping list, for example \"start Potions\""),
        ("stop", "Stop walking and buying, and close the shop"),
        ("lists", "Open the shopping lists"),
        ("log", "Open the log"),
        ("settings", "Open the settings"),
        ("report", "Copy a problem report"),
    ];

    private readonly WindowSystem windows = new("TirelessShopper");
    private readonly App app;
    private readonly MainWindow main;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Svc>();
        this.app = new App();
        this.main = new MainWindow(this.app);
        this.windows.AddWindow(this.main);
        Svc.Commands.AddHandler(Command, new CommandInfo(this.OnCommand)
        {
            HelpMessage = $"Open or close {App.Name}.\n" + string.Join("\n", Options.Select(x => $"{Command} {x.Option} → {x.Description}")),
        });
        pluginInterface.UiBuilder.Draw += this.windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi += this.OpenMain;
        pluginInterface.UiBuilder.OpenConfigUi += this.OpenSettings;
    }

    public void Dispose()
    {
        Svc.PluginInterface.UiBuilder.Draw -= this.windows.Draw;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= this.OpenMain;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= this.OpenSettings;
        Svc.Commands.RemoveHandler(Command);
        this.windows.RemoveAllWindows();
        this.app.Dispose();
    }

    private void OpenMain() => this.main.Open(Page.Shop);

    private void OpenSettings() => this.main.Open(Page.Settings);

    private void StartList(string name)
    {
        var lists = this.app.Config.Lists;
        if (lists.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } list)
            Svc.Chat.PrintError(lists.Count == 0 ? "There are no shopping lists yet." : $"There are the lists {string.Join(", ", lists.Select(x => x.Name))}.", App.Name);
        else if (this.app.Market is null || !this.app.IsLoggedIn)
            Svc.Chat.PrintError(this.app.Shops.Problem ?? "The game's shops are still being read.", App.Name);
        else
            this.app.Start(this.app.MakePlan(list.Wants(this.app.Character)));
    }

    private void OnCommand(string command, string arguments)
    {
        var parts = arguments.Trim().Split(' ', 2, StringSplitOptions.TrimEntries);
        switch (parts[0].ToLowerInvariant())
        {
            case "":
                this.main.Toggle();
                break;
            case "start":
                this.StartList(parts.Length > 1 ? parts[1] : "");
                break;
            case "stop":
                this.app.Desk.CancelAll();
                break;
            case "lists":
                this.main.Open(Page.Lists);
                break;
            case "log":
                this.main.Open(Page.Log);
                break;
            case "settings":
                this.OpenSettings();
                break;
            case "report":
                ImGui.SetClipboardText(this.app.MakeReport());
                Svc.Chat.Print("The problem report is copied.", App.Name);
                break;
            default:
                Svc.Chat.PrintError($"Unknown option. Try {string.Join(", ", Options.Select(x => x.Option))}.", App.Name);
                break;
        }
    }
}

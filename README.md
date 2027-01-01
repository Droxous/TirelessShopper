# Tireless Shopper

A Dalamud plugin for FFXIV that buys things for you: it finds who sells an item, goes there, buys the right amount and closes the shop again. It counts your bags before and after each purchase, so nothing is bought twice.

> **New, and not tested in the running game yet.** The decisions behind it (vendors, amounts, limits, retries, answers to other plugins) have automatic tests. Everything that touches the game only compiles against the current Dalamud so far. Start with one cheap item for gil and watch it.

## Install

Tireless Shopper needs **Tireless Navigation**. Both are meant to come from [Aethervault](https://github.com/Droxous/Aethervault):

1. Type `/xlsettings` in the game chat and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add this link, click **+**, then save:
   `https://raw.githubusercontent.com/Droxous/Aethervault/main/repo.json`
3. Type `/xlplugins`, search for **Tireless Shopper** and install it.

If you have Knightshopper, switch it off to let Tireless Shopper take over for Tireless.

## What it does

- **Finds vendors.** Search for an item or choose a currency. You see who sells it, for how much, whether it is unlocked for your character, and which vendor is quickest to reach.
- **Buys with** gil, company seals, tomestones, scrips, hunt currencies, MGP, PvP currencies, bicolor gemstones, Skybuilders' scrips, Cosmocredits and the currencies of the Occult Crescent.
- **Trades in tokens**, such as those from raids and allied societies. Gear and materials are never given away.
- **Finds another way to pay.** When another plugin asks for something in a currency that doesn't sell it, or that you don't have enough of, any other one is used that covers all of it. Tokens come last. *Settings, Other plugins* switches that off.
- **Shopping lists** that you make, save and start, with a preview of the cost, the vendors and the order. The numbers can be totals to own, or what to buy on top.
- **Checks first:** enough currency, room in your bags, bundle sizes, unique items, locks, and whether you are in a fight, a duty or a cutscene.
- **Keeps a minimum** of each currency, and if you like spends no more than a limit on one trip.
- **Never waits forever.** When it gets stuck it closes the window, talks to the vendor again, tries another vendor, and then gives up with a reason.
- **Keeps a log** of everything it bought, and has a *Copy problem report* button. Your character's name isn't in the report.

## What it can't do yet

- Things that cost gear or materials, such as upgrades of a piece you own.
- Enter the Occult Crescent, Eureka or Bozja. It buys there only while you are inside.
- Vendors whose place isn't in the game's files. It says so.
- The market board, and suggestions for better gear.

## Commands

| | |
|---|---|
| `/tshop` | opens or closes the window |
| `/tshop start <list>` | starts a shopping list |
| `/tshop stop` | stops walking and buying, and closes the shop |
| `/tshop lists`, `log`, `settings` | opens that page |
| `/tshop report` | copies a problem report |

## Other plugins

**Tireless** and **Tireless Duty** may buy without any setup, until you forbid it. Every other plugin needs your permission under *Settings, Other plugins*, where it shows up after its first try.

The calls below are offered under `TirelessShopper.` and, while Knightshopper isn't switched on, under `Knightshopper.` too, with the types that its public documentation describes. Other calls of Knightshopper aren't answered.

| Call | Types |
|---|---|
| `ApiVersion` | `int` (3 for `TirelessShopper.`, 7 for `Knightshopper.`) |
| `IsBusy` | `bool` |
| `Purchase.StartItems` | `(int currency, (uint item, uint total)[])` → `(int result, Guid id, string message)` |
| `Purchase.StartItemsExactly` | The same, but never for another currency than the one named, whatever the settings say. Of several things it buys those that it can. Only under `TirelessShopper.` |
| `Purchase.StartItemFromVendor` | `(int currency, uint item, uint total, uint vendor)` → the same |
| `Purchase.StartList` | `Guid list` → the same. Only under `TirelessShopper.` |
| `GetLists` | `(Guid id, string name)[]`. Only under `TirelessShopper.` |
| `Purchase.GetStatus` | `Guid` → `(int state, int index, int count, uint item, string message)` |
| `Purchase.IsRunning`, `Purchase.Cancel` | `Guid` → `bool` |
| `Purchase.Finished` | event `(Guid id, int state, string message)` |
| `Vendor.FindClosestVendor` | `(int currency, uint item, int subCurrency, CancellationToken)` → `Task<(uint vendor, uint shop, uint actor, uint territory, Vector3 position, int subCurrency)?>` |

- The number is always the **total to own afterwards**, worn gear included.
- `Purchase.StartList` starts one of your own shopping lists, just like the button does, and buys what is possible of it.
- `Purchase.StartItemFromVendor` can go to another vendor when the one named can't sell it, as long as other currencies are allowed in the settings.
- Currencies: 0 bicolor gemstones, 1 company seals, 2 gil, 3 hunt, 4 MGP, 5 PvP, 6 scrips, 7 tomestones, 8 Firmament, 9 Cosmocredits, 10 Occult Crescent. Under `TirelessShopper.` there is also -1: whatever pays for it, tokens too.
- Results: 0 started, 1 busy, 2 invalid currency, 3 nothing to buy, 4 not ready, so ask again, 5 not logged in, 6 not allowed, 7 not available or no room in the bags, 8 invalid quantity, 9 list not found, 10 not enough left above your minimum.
- States: 0 unknown, 1 running, 2 stopping, 3 done, 4 failed, 5 stopped.

## Build

.NET 10 and Dalamud are needed. `dotnet build -c Release`, then `dotnet test TirelessShopper.Core.Tests -c Release`. The decisions are in `TirelessShopper.Core`, which doesn't know the game, and the plugin itself is in `TirelessShopper`.

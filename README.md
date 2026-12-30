# Horizon Zero Dawn Trainer

An offline, single-player trainer for Horizon Zero Dawn Remastered on Windows. It is a standalone
app: no Cheat Engine, .NET or Python needed.

**Editing saves and the running game is new and may go wrong.** The trainer backs up your saves before each
save edit. Try it on a save you can spare first.

## What it does

- Shows whether the game is running and attached.
- **Save editor**: changes item amounts, changes, adds or removes stats on modifications you own (one to three each), deletes items, and adds weapons, outfits,
  modifications, ammo, potions, traps and resources. The lists can show everything, only the base game, or only the
  Frozen Wilds DLC.
- **Find value**: finds a number you can see in the game, such as metal shards, narrows it down as it changes, and can
  replace it.
- Copies your save files to a dated `backups` folder, and restores them.

It has no online or multiplayer features and does not bypass any anti-cheat.

## Install

1. Download `HZDTrainer.exe` (or the `.zip`) from the Releases page and put it in its own folder.
2. Open it. It creates a `config` folder beside itself. Windows may warn you because it is unsigned.

## Edit a save

1. Save in the game, then close the game. The trainer refuses to write while it is running.
2. Open the **Save editor** tab and choose the save. The newest is first.
3. Select an item and press **Change amount** or **Edit stats** or **Delete**, or press **Add item**. Hold Ctrl or
   Shift to select several items to delete. Nothing is written yet.
4. Press **Write to save**. It lists every change and asks first. Then it copies all saves to `backups`, replaces the
   chosen save, and reads it back.
5. Start the game and load that save. If anything is wrong, close the game and press **Restore a backup**.

If Steam reports a cloud conflict, keep the local files.

## Limits

- Stats go up to 300. The game's own items stop at 101, and whether it accepts more is not confirmed yet. Its bonuses
  stop growing at 300 points in total (200 for Spear damage), so stacking beyond that adds nothing.
- The game may lower amounts above its own carry limits. Going over the inventory capacity is untested.
- An item can only be added if the save already holds one of the same kind, for example any modification.
- Equipped items cannot be deleted. Unequip or swap them in the game first. A few other items are refused because
  another part of the save may refer to them.
- Whether the game accepts a save with deleted items is not confirmed yet.
- Story items, collectibles, spears and reward boxes cannot be added.
- `config/items.json` holds the item list, with `origin` set to `base` or `dlc`. Edit it, then press **Reload config**. Names, IDs and slot counts come from
  the game files. The default stats of some Frozen Wilds modifications are estimates.

The save layout is described in [docs/save-format.md](docs/save-format.md).

## Build and test

Needs the .NET 10 SDK.

```
dotnet publish Trainer -c Release -o out/Trainer
dotnet publish Dummy -c Release -o out/Dummy
dotnet publish Tests -c Release -o out/Tests
out\Tests\Tests.exe out\Dummy\HzdDummy.exe
```

Add a folder of saves as a second argument to test on copies of your own saves too. They are only read.

Publishing a GitHub release builds the app, runs the tests, and attaches the `.exe` and `.zip`.

This is an unofficial fan project, not affiliated with Sony or Guerrilla Games.

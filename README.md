# Horizon Zero Dawn Trainer

An offline, single-player trainer for Horizon Zero Dawn Remastered on Windows. It is a standalone
app: no Cheat Engine, .NET or Python needed.

**Editing saves and the running game is new in 0.3 and may go wrong.** The trainer backs up your saves before each
save edit. Try it on a save you can spare first.

## What it does

- Shows whether the game is running and attached.
- **Save editor**: changes item amounts, changes stats on modifications you own, and adds weapons, outfits,
  modifications (including the Frozen Wilds ones) and resources.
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
3. Select an item and press **Change amount** or **Edit stats**, or press **Add item**. Nothing is written yet.
4. Press **Write to save**. It lists every change and asks first. Then it copies all saves to `backups`, replaces the
   chosen save, and reads it back.
5. Start the game and load that save. If anything is wrong, close the game and press **Restore a backup**.

If Steam reports a cloud conflict, keep the local files.

## Limits

- Stats go up to 101, the highest value found in the game's own items.
- The game may lower amounts above its own carry limits. Going over the inventory capacity is untested.
- An item can only be added if the save already holds one of the same kind, for example any modification.
- `config/items.json` holds the item list. Edit it, then press **Reload config**. Names, IDs and slot counts come from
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

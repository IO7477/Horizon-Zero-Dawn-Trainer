# Horizon Zero Dawn Trainer

An offline, single-player trainer for Horizon Zero Dawn Remastered on Windows. It is a standalone
app: no Cheat Engine, .NET or Python needed.

**Version 0.2 is read-only.** It cannot add items, change stats, or edit saves yet.

## What it does

- Shows whether the game is running and attached.
- Finds a number you can see in the game, such as metal shards, and narrows it down as it changes.
- Reads confirmed addresses from `config/addresses.json`.
- Copies your save files to a dated `backups` folder.

It has no online or multiplayer features and does not bypass any anti-cheat.

## Use

1. Download `HZDTrainer.exe` (or the `.zip`) from the Releases page and put it in its own folder.
2. Open it. It creates a `config` folder beside itself. Windows may warn you because it is unsigned.
3. Start the game and load a save.

`config/items.json` holds the item list. IDs stay empty until they are confirmed. Edit the file, then
press **Reload config**.

## Build and test

Needs the .NET 10 SDK.

```
dotnet publish Trainer -c Release -o out/Trainer
dotnet publish Dummy -c Release -o out/Dummy
dotnet publish Tests -c Release -o out/Tests
out\Tests\Tests.exe out\Dummy\HzdDummy.exe
```

Publishing a GitHub release builds the app, runs the tests, and attaches the `.exe` and `.zip`.

This is an unofficial fan project, not affiliated with Sony or Guerrilla Games.

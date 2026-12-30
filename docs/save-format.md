# Save format (Horizon Zero Dawn Remastered, game version 1.5.89.0)

Worked out by reading saves and the game's own files. The general shape follows the notes in
[HZDCoreEditor](https://github.com/Nukem9/HZDCoreEditor), which describes the original PC release. No code
was copied from it.

A save is always 1,048,980 bytes, padded with zeros. Numbers are little-endian.

| Offset | Content |
| --- | --- |
| `0x000` | `GGDS`, then a header with the title, slot name and play time |
| `0x380` | MD5 of the data block (16 bytes) |
| `0x390` | length of the data block (u32) |
| `0x394` | data block |

The last 8 bytes of the data block are the offsets of the **type tables** and the **pools**. Everything before the
type tables is the **object stream**.

**Variable-length numbers** are one signed byte, or `81` + i16, or `80` + i32.

**Pools**, in order:

- Text tables: block count, block size, NUL-terminated text, then (hash, offset) pairs. The hash is CRC-32C without
  the usual inversion, with the top bit cleared.
- UTF-16 texts, each with its length.
- 256 GUID tables. A GUID reference is an i16: high byte is the table, low byte the index, -1 is empty.

**Type tables**, in order:

- Classes with the IDs of their objects (odd numbers).
- Game objects: even ID and GUID.
- The member layout of every saved class. The trainer reads the inventory through these layouts.
- Paths of game files to load with the save.

**Inventory**: `InventoryRestoreState` → `InventoryItemList` → `Items`. Each item is an `ItemRestoreState`,
`WeaponRestoreState`, `ModificationItemRestoreState` or `ToolRestoreState` with the item's game path and ID, amount,
equipment slot and modifications.

Deleting an item removes its record from `Items` and lowers the count. Its object number stays in the class table, since
every save seen so far numbers its objects without gaps. Whether the game accepts this is not confirmed yet.

A modification holds a list of 1 to 3 stats, each a rating and a stat type. The same coil or weave ID appears with one,
two or three stats in the game's own saves, so the number of stats is not tied to the item.

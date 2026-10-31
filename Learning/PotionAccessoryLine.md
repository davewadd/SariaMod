# Potion Accessory Line

## Design

The potion accessory line uses accessory slots as the primary balancing cost. Each accessory stores one or more real item instances and continuously maintains the timed buff supplied by each stored item while the accessory is equipped. Stored items are not consumed, and the player must own the item before placing it into a slot.

The three tiers are:

- Potion Pouch: pre-boss, crafted at a Loom, one stored-item slot, and 5% potion conservation.
- Alchemist's Bandolier: post-Skeletron pre-Hardmode, crafted at an Alchemy Table, one stored-item slot, +15% of baseline general movement speed, +0.9 jump speed, +2 defense, +15% duration for later potion, food, and flask buffs, and 10% potion conservation.
- Philosopher's Satchel: early Hardmode, crafted at a Tinker's Workshop from the Bandolier, a Potion Pouch, and a Philosopher's Stone. It has two stored-item slots, +15% of baseline general movement speed, +0.9 jump speed, +2 defense, +15% later-buff duration, 15% potion conservation, and the Philosopher's Stone Potion Sickness reduction.

The Bandolier and Satchel movement bonus uses Terraria's general movement-speed stat, which applies to horizontal run speed in the air as well as on the ground. Each adds a fixed +0.15 to that stat, equal to 15% of baseline speed, and also adds +0.9 to jump speed. These bonuses are additive, not multipliers of the player's already modified speed. Equipping both provides +30% of baseline general movement speed and +1.8 jump speed in total.

Only one copy of each tier may be equipped, but all three different tiers may be equipped together. Their internal slots remain independent, so the complete setup provides four permanent stored effects and consumes three accessory slots.

## Stored item rules

Accepted stored items are potions, food, and flasks that provide a timed player buff. Healing items and mana-restoring items are rejected. Strong buffs are not manually blacklisted. Buffs with negative effects are allowed, and the stored buff is maintained without a timer while the accessory remains active.

The stored item is kept inside the accessory's own `Item` data. It is saved with `ItemIO`, restored defensively, synchronized through the item's network hooks, and updated through a server-authoritative accessory-slot packet when the player changes a slot in multiplayer.

## User interface

Right-clicking an accessory opens a brown storage panel beside the source item. The panel clamps itself to the UI screen so it cannot extend off-screen. It uses vanilla `ItemSlot` drawing conventions with a bank-style brown slot background.

- The Potion Pouch and Bandolier display one slot.
- The Philosopher's Satchel displays two slots side by side.
- A left click with a valid stack inserts one item from the cursor stack.
- Left-clicking an occupied slot with an empty cursor retrieves the stored item.
- Invalid items are ignored.
- Right-clicking inside the panel closes it.
- Closing the main inventory closes it.
- The panel also closes when its source item is no longer present or the player leaves the world.
- Right-clicking the accessory in either the inventory or an equipped armor slot opens the same panel.
- Inserting an item keeps the panel open. Retrieving a stored item still closes it.
- Clicks over the whole panel are captured so a click cannot pass through to inventory items underneath. The UI intercepts vanilla item-slot clicks directly, and keeps a one-update capture after a panel action closes it so that action cannot pass through underneath.
- A valid insertion target gets a darker border aligned to the full 52-pixel vanilla slot tile and a quiet hover tick; the tile is drawn at that same scale regardless of the inventory-size setting. Insert and retrieve actions play a grab sound.
- While the pointer is over the panel, vanilla item-slot hover is suppressed so items underneath cannot supply a tooltip. The accessory's own tooltip is also suppressed while its panel is open. Hovering a storage slot forwards that slot's actual stored item through vanilla `ItemSlot.MouseHover`, preserving the normal potion tooltip.
- Tooltips for the accessory in an equipped armor/accessory slot and for items hovered in the storage panel follow both cursor axes above-left, using Terraria's measured full tooltip bounds. A fixed horizontal gap of the rendered slot width plus 8 pixels keeps the whole hovered slot visible without pinning the tooltip to the slot edge. Near screen edges the card can flip sides or use vertical slot clearance, and its complete background is clamped to the viewport. Normal inventory tooltip placement is unchanged.
- The panel can be opened by right-clicking the accessory in the inventory or an equipped armor/accessory slot.

## Buff and potion-use behavior

Stored buffs are reapplied from `UpdateAccessory`, rather than from item loading, so player state is initialized at the correct gameplay lifecycle point. The duration bonuses are applied to potion, food, and flask buffs taken after the accessory is equipped, and do not retroactively extend an already active buff. The held stored effects themselves remain unlimited.

Potion conservation is implemented as a potion-only consumption hook. Food, flasks, ammunition, and throwable items are not affected by the conservation percentages. The tier values add to 30% when all three accessories are equipped.

## Test-only potion recipes

`TestItemRecipes.cs` adds a free recipe for each registered item marked as a potion, plus drinkable items with a timed buff. This includes vanilla and modded buff potions and flask items that expose the standard drink and buff fields. Food is excluded through the standard food flags and use style. Those recipes require any pouch tier in the player's inventory, mouse cursor, or equipped armor slots. The recipe condition only applies to these potion style outputs; the existing free recipes for unrelated test items are unchanged. Removing `TestItemRecipes.cs` removes this potion recipe feature along with the other test recipes.

## Implementation locations

- `Items/Bands/PotionAccessory.cs`: accessory tiers, recipes, saved item slots, eligibility rules, accessory effects, and buff-duration/conservation hooks.
- `Items/Bands/PotionAccessoryUISystem.cs`: client UI lifecycle and safe panel anchoring.
- `Items/Bands/PotionAccessoryUIPanel.cs`: brown panel drawing and one-item slot interaction.
- `Netcode/PotionAccessoryNetworking.cs`: server-authoritative slot mutation and synchronization.
- `SariaMod.cs`: packet ID 24 registration and dispatch.
- `Performance/NetworkProfiler.cs`: packet name registration.
- `Performance/PacketSchema.cs`: packet header field schema.

The installed item textures are `Items/Bands/PotionPouch.png`, `Items/Bands/AlchemistsBandolier.png`, and `Items/Bands/PhilosophersSatchel.png`.

## Tooltip hook maintenance

`MouseText_DrawItemTooltip` is an instance method. MonoMod's runtime clone makes its receiver an explicit first parameter, so numeric parameter indices from the original method do not identify the same arguments in the hook. The former indices 3 and 4 selected opacity (`diff`) and X, causing opacity corruption and leaving Y unchanged. Always select the validated, named `Int32` X/Y parameters for both placement and diagnostics.

Run `dotnet run --project Tests/PotionAccessoryTooltipRuntimeHarness.csproj` after compiling the mod to check the real MonoMod argument mapping, installed tooltip IL, mouse tracking, slot clearance, and screen edges. The failure ledger records the runtime evidence and Omega Shenron's review. Logging includes a loaded assembly MVID and actual tooltip/slot rectangles so a new trace can be tied to the correct build.

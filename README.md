# Peacekeeper MK2

The **Peacekeeper MK2**, in SPT. The HD model with its own first-person animations and sounds, firing the game's own 5.56x45 rounds from a 32-round magazine at 652 rounds a minute, with its own parts to fit. Buy it from Peacekeeper or the flea market, and Pack-a-Punch it into the **Writ of Shamash**.

Version 1.0.0, for **SPT 4.1.6**. Made by **Kenner**.

**Dr K's SPZombies:** with Kenner's zombies mode installed, the Peacekeeper MK2 is a mystery box gun in zombies matches, and a wall buy on maps that place one. On its own it works in normal play as described here.

## Requirements

| Mod | Version | Why |
|---|---|---|
| SPT | 4.1.x (made on 4.1.6) | |

No other mod is needed.

Optional:

| Mod | What it adds |
|---|---|
| [Pack-a-Punch Hideout Module](https://github.com/Kennerz77/papHideoutModule) **2.2.1 or newer** (by Kenner) | Pack-a-Punch the Peacekeeper into **Writ of Shamash**. |
| [Dr K's SPZombies](https://github.com/Kennerz77/KennerZombiesSPT) **0.4.0 or newer** (by Kenner) | The Peacekeeper as a box gun in zombies matches, and a wall buy on maps that place one. |

## Installing

1. Close the game and the SPT server.
2. Extract the zip into your SPT folder (the one with the `SPT_Runtime` folder). You should end up with:
   - `BepInEx\plugins\Peacekeeper\` (`Peacekeeper.dll`, `icons\`, `sounds\`)
   - `SPT_Runtime\user\mods\Peacekeeper\` (`PeacekeeperServer.dll`, `bundles.json`, `bundles\`)
3. Start the server, then the game.

## Getting it

**Peacekeeper** (the trader) sells the gun, its magazine and all its parts from loyalty level 1, in roubles, and they're on the flea market too.

- **The gun:** 65,000 ₽. It comes empty, with an empty magazine fitted: load it with any 5.56x45.
- **The magazine:** 6,000 ₽, empty.
- **The parts:** 5,000 to 28,000 ₽ each.

It's never in raid loot, airdrops, quest rewards or on bots, and Fence doesn't sell it.

## The gun

- A 5x2 assault rifle for either primary slot, 3.4 kg.
- Fires the game's own **5.56x45** rounds from its own **32-round magazine**, at 652 rounds a minute, with single or full auto.
- **The magazine check** (the game's check-ammo key) takes the magazine out and turns it to look down into it. The real rounds sit inside, so you see what's loaded.
- Takes any 5.56 magazine the M4A1 takes, as well as its own (an M4A1 magazine keeps its own size).
- No magazine in the gun: none on the model either.

## Parts

The Peacekeeper has its own parts, each fitted to the gun and shown on it:

| Part | Slot |
|---|---|
| Long barrel (with a muzzle brake: faster rounds, steadier aim) | Barrel |
| Dampensator suppressor (fits either barrel) | Muzzle |
| Hellstorm handguard | Handguard |
| Laser module (for looks: no laser or light) | Tactical |
| Vertical foregrip | Foregrip |
| Skeleton stock | Stock |
| Faceted pistol grip | Pistol grip |
| Upper cover | Receiver |
| Charging handle | Charging handle |
| 48-round extended magazine | Magazine |

The game's scopes go on the top rail (the iron sights fold down).

## Writ of Shamash (with Pack-a-Punch Hideout Module)

- It goes into the machine as a plain Peacekeeper and comes out as Writ of Shamash, with its own Pack-a-Punch shot.
- In a zombies match its magazines hold double: 64, or 96 in the extended one. In normal play they hold 32 and 48, as before.
- Stripping its power makes it a Peacekeeper again.

## Selling

It sells like any other gun: traders pay their usual share for the Peacekeeper and for everything on it (parts, scope, magazine and the rounds in it). A Pack-a-Punched one also gets back what the machine cost.

## Settings (F12)

- **Normal gameplay:** whether the Peacekeeper is in your normal hideout and raids at all, or kept for the zombies mode only. Turned off, your Peacekeepers and their magazines are removed from your stash (no refund).
- **Volume:** **Shot** and **Reload and handling**.
- **Shot sound:** the Peacekeeper's own shots, or the game's SCAR-L.

## Compatibility

- Never changes another mod's files, settings or load order.
- Works with Fika co-op as it is; Fika itself isn't changed.
- Other gun and item mods work alongside it.

## Uninstalling

Delete `BepInEx\plugins\Peacekeeper\` and `SPT_Runtime\user\mods\Peacekeeper\`. The mod keeps its items out of your profile file and adds them back when the server loads, so without the mod they're simply gone, along with anything fitted on them.

## Credits

- Made by Kenner.
- Third-party game assets belong to their respective owners. This is a free, non-commercial fan mod.

## Changelog

- **1.0.0:** first release.

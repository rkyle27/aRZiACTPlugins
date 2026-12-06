# Party Cooldowns - how to use

An overlay with one row per party member: the job icon, then that member's important cooldowns.
A used skill turns grey with a clockwise sweep and the seconds left (like in game).
Skills with charges show how many charges are ready in the corner.
Hover any icon: skill name, who, and time left. Hover a job icon: name, job and level.

## Install (once)
1. ACT -> Plugins tab -> "Browse..." -> pick `PartyCooldowns.cs` in this folder -> "Add/Enable Plugin".
   ACT compiles the file itself. If ACT shows an error instead, send Claude a screenshot of it.
2. A new tab "PartyCooldowns.cs" appears with all settings. The overlay appears on screen
   (unlocked it has a yellow border and says "drag me" until you are in a party).
3. Tick "Show a test party" to see 8 fake members with cooldowns running, and set the look.
   Untick it when done.

## Settings (in the tab)
- Show overlay / Lock overlay (locked = can't be moved, hover still works)
- Background transparency, icon transparency, icon size, icon spacing, row spacing
- Which groups to show: tank mitigation, party mitigation, healer cooldowns, party buffs,
  personal shields / mits, utility (Arm's Length, Surecast, Swiftcast)
- Order: same as the party list, or by role then job (role order and job order inside each role are set with Up / Down)
- Keyboard shortcuts for show/hide and lock/unlock (click the box, press the keys; Delete clears)
- "Download missing icons" / "Download all icons again", "Open skill list"

## Level sync
Each member's level comes from the game log (in duties this is the synced level), so a level 70
duty only shows skills learned by 70, the right charges and recasts (e.g. Sentinel instead of Guardian).

## Skill list
`PartyCooldowns_Skills.txt` - one skill per line, # hides a line, the top of the file explains everything.
Saving the file reloads it by itself.

## Icons (internet use)
The first time, the plugin downloads the icons from XIVAPI (v2.xivapi.com) into the `Icons` folder and
keeps them there. What it sends: only the action id / game icon path it asks for. Nothing about you or the party.
Until an icon is downloaded, its box shows letters instead.

## Cooldown resets
Cooldowns reset on zone change and on a wipe / duty restart, like in game.

# Announcer - how to use

Plays Metem's announcer lines (the game's own voice files) on duty and PvP events, the same way the Dalamud
plugin NPCAnnouncer does - but from ACT's log lines. It works everywhere, not only in UCoB.
The sounds go through ACT's "play sound", so Discord Triggers sends them to Discord.

## Install (once)
1. Copy the whole `Announcer` folder to `ACT\Plugins\Announcer`. It must look like this:
   - `Announcer.cs`
   - `Announcer_Lines.txt`
   - `Sounds\en\*.wav` (225 English lines)
   - `Sounds\ja\*.wav` (225 Japanese lines, same file names)
2. ACT -> Plugins tab -> "Browse..." -> pick `ACT\Plugins\Announcer\Announcer.cs` -> "Add/Enable Plugin".
   ACT compiles the file itself. If ACT shows an error instead, send me a screenshot of it.
3. A new tab "Announcer.cs" appears. Pick an event next to "Test" and press "Test": you should hear a line.
4. UCoB TTS must be 1.0.3 or newer so the Announcer can wait for its speech.

## Files
- `Announcer.cs` - the plugin.
- `Announcer_Lines.txt` - which lines each event plays. Edit it in Notepad; saving reloads it by itself.
- `Announcer_settings.txt` - created by the plugin (all the settings on the tab, remembered).

## The tab
- **Announcer on** - the switch. **Language** - English / Japanese (which `Sounds` folder is used).
- **Volume** (50 %) - how loud the lines play.
- **Cooldown** (15) - after a line, events are ignored for this many seconds + the line's length.
- **Chance** (70 %) - how often an event gets a line.
- **Last events** (3) - an event among the last 3 events that got a line is skipped.
- **Last lines** (3) - a line among the last 3 played is never picked.
- One tick box per event. **Test** plays a random line of the chosen event (ignores chance / cooldown).
- **Last lines** list - what was played and when.

## Rules (like NPCAnnouncer)
- One line at a time. There is no backlog: while a line plays (or waits), new events are ignored.
- A line never starts while UCoB TTS is speaking (it waits until UCoB TTS is quiet, then plays).
  UCoB TTS does not wait for the Announcer, so a UCoB callout can still start during a line.
- Before the duty has started (and after a wipe or the duty end) only these play: duty complete, wipe, recommence.
- "Me / party": in duties = me + party members; in PvP = only me.
- Not played at all in the Wolves' Den.

## Events and the log line each one uses
| Event | Log line |
|---|---|
| Duty start | 33 director `40000001` |
| Duty complete / victory | 33 director `40000003` (PvP: always the victory lines - the log has no score) |
| Wipe / loss | 33 director `40000005` |
| Recommence after a wipe | 33 director `40000006` |
| Death (me / party) | 25 death |
| Raise (me / party) | 26 status `Transcendent` (1A2) = the player got up |
| Limit Break (me / party) | 21/22 action by me / party with a Limit Break name (English client) or a PvP LB action |
| Bursted by enemies | 21/22: 5 different attackers hit me (or party) with a burst skill / crit / direct hit / LB, each within 3 s of the last |
| Hit by a Limit Break | 21/22: a Limit Break hits me / party (not from myself) |
| Hit an enemy hard / burst | 21/22 by me / party: a Limit Break, a PvP burst skill, or (PvP) a crit / direct hit |
| Hit while under Guard (PvP) | 21/22 on me while I have Guard / Hardened Scales (26 / 30 status lines) |
| Mitigation used (PvP) | 21/22: a PvP mitigation skill by me |
| Pulled by Dark Knight (PvP) | 21/22: Salted Earth with a "draw in" effect on me |
| Cleansing & dodging CC | 21/22: an effect on me / party says "no effect" for a status |
| Enemy applied CC | 26 status on me / party named Stun, Sleep, Deep Freeze, Petrification, Bind, Heavy or Slow |
| Vuln stack / Damage Down | 26 status on me / party named Vulnerability Up or Damage Down |
| Battle High V / Flying High (PvP) | 26 status 2135 / 1730 on me |
| PvP LBs and skills (World Swallower, Phalanx, Marksman's Spite, Soul Resonance, Meteodrive, Seraphism, Tenebrae Lemurum, Contradance, Celestial River, Rising Phoenix / Flare Star / Scorch, Blota, Communio, Flarethrower) | 21/22: that action by me |
| Enemy Contradance / Biolysis from enemies / Enemy Flarethrower | 21/22: that action hits me |

Left out (ACT's log cannot show them): fall damage / death wall, entering a Rival Wings mech, stormy weather.
Their lines are in the "unused" part of `Announcer_Lines.txt`.

## Not tested
- The PvP events: your logs have no Crystalline Conflict, so none of the PvP-only rules could be checked.
- The duty / death / raise / LB / vuln / CC rules were replayed against your 12/05 (M4 + UCoB) and 12/12 (dungeon) logs.

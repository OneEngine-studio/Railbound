# AAA UI plan: match HUD and lobby

Branch `feature/aaa-ui`. Based on a look at every lobby screen (`-lobbytour`, full client, live account, read only) and the HUD
through a local match (`-uisurvey`, plus the feature tests' screenshots), build 35b2e3cd, 1920x1080.

Rules: design before code; every number on screen is real game data (nothing faked); each phase below is its own commit series,
built and checked with screenshots before the next starts.

## 1. What is wrong today

### Bugs (fix first)

| # | Where | What |
|---|---|---|
| B1 | Lobby, every tab after OPERATORS | The OPERATORS screen never fully closes: its texts (OPERATOR, UNIFORM, VEST, TACTICAL CLOAK, BACK, the operator list) show through Battle Pass, Challenges, Store and Leaderboards. |
| B2 | Lobby header | Three different top bars: PLAY has logo + profile + coins + settings; WEAPONS..STORE have a plain "RAILBOUND" text bar with no profile or coins; OPERATORS has no bar at all. |
| B3 | Lobby PLAY | The deploy button is a white box with only a play icon and "SPACE": no word, no mode, no ready state. |
| B4 | Lobby footer | The ping readout ("PING 3573 MS") runs into the "Development Build" watermark and is cut. |
| B5 | Full map (M) | The ALIVE / KILLS card sits on top of the map's column letters (D, E, F); world loot markers draw over the map; the HUD stays on underneath. |
| B6 | HUD vitals | The medkit count next to HEALTH is cut ("⊕ 2:"). |
| B7 | HUD | The grey bar across the top of the screen is the compass tape with no heading marks (fixed with the compass in phase 2). |
| B8 | Results | "VICTORY ROYALE" is another game's trademark phrase. Railbound needs its own win title. |
| B9 | Store | Operators show two letters (MG, KV, SR...) in place of a portrait. |

### Not AAA yet

- No shared look: about 20 HUD and lobby scripts each define their own colours (up to 44 in one file) and look up fonts by name;
  panels, buttons, tabs and key hints are drawn differently on every screen.
- HUD contrast: thin white text and translucent slate panels vanish against the bright sky and grass (READY under the abilities,
  the ALIVE / KILLS card, the objective card).
- 16 separate HUD canvases with hand-picked sort orders (3 to 46): overlaps like B5 happen because nothing owns the layout.
- Lobby screens are flat grey boxes on a dark gradient, with little depth, motion or hierarchy; the operator stays a dim shape behind them.
- Key hints are plain text ("[ESC] BACK", "A D CHANGE TAB"), in three styles.

## 2. Design system: "RB UI Kit"

One code-built kit (no new asset files needed) that every HUD and lobby script uses: `UI/Kit/RBTheme.cs` (tokens) and
`UI/Kit/RBWidgets.cs` (builders).

**Direction.** Railway signal: charcoal and off-white, hard edges and thin rules, one warm accent. Calm until something matters.

**Colour tokens**

| Token | Value | Use |
|---|---|---|
| Ink | #0B0D10 at 72-88% | panels |
| Ink raised | #14181D | cards, rows |
| Line | #FFFFFF at 14% | rules, outlines |
| Text | #F2F2EE | main text |
| Text dim | #F2F2EE at 60% | labels |
| Signal | #FFB547 (rail signal amber) | the one accent: you, selected, primary action, progress |
| Armor | #73B8FF (already used) | armor only |
| Heal | #7CFF9B (already used) | healing, medkits |
| Danger | #FF4D4D | damage, storm, enemies, low ammo |
| Rarity | common #B9C0C7, rare #4FA3FF, epic #B26BFF, legendary #FFB547 | items, rewards |

**Type** (fonts already in the project): Rajdhani Bold for titles and numbers, Rajdhani SemiBold for labels, Rajdhani Medium for
body. Sizes on the 1920x1080 reference: 72 screen title, 40 big number, 28 heading, 20 body, 15 label (tracking +8%), 13 caption.
Numbers use tabular spacing so counters do not jitter.

**Widgets:** panel (ink, 1 px line, 2 px signal edge when selected), button (primary signal / secondary outline / disabled),
tab bar, key cap (key drawn as a small key, follows rebinding and gamepad), progress bar, stat row, toast, modal, tooltip,
reward tile (rarity edge), list row.

**Motion:** 120 ms ease-out for hover and press, 220 ms for panels sliding 24 px, numbers count up, nothing slower than 300 ms;
honour a "reduce motion" setting.

**Sound:** one UISfx set for hover, select, back, confirm, error, reward (the two current UISfx classes merged).

**HUD legibility:** HUD text always has a soft dark shadow (or a 60% ink plate); no text thinner than SemiBold under 20 px.

## 3. Match HUD

### Layout (safe area 32 px, scales with the UI scale setting)

```
+----------------------------------------------------------------------------------+
| [minimap]  [objective]          [ compass tape with bearings ]   [net] [kill feed]|
|                                 [ ALIVE 14 | KILLS 0 | ZONE 1:11 ]                |
|                                                                                  |
|                                        +  crosshair, hit markers                 |
|                                        [loot card]                               |
|                                                                                  |
| [ toasts / pickups ]                                                             |
| [armor ##|##]                                              [abilities] [weapon]   |
| [HEALTH 100 ######]   [squad later]                        [ammo 16/64]          |
+----------------------------------------------------------------------------------+
```

### Elements

| Element | Today | Plan |
|---|---|---|
| Top bar | big blue ALIVE / KILLS slab + empty bar | one slim strip under the compass: ALIVE, KILLS, ZONE timer (signal amber while shrinking, danger when outside) |
| Compass | target-indicator tape | restyle: ticks, N/E/S/W, ping and waypoint pips in their colours, zone direction arrow |
| Minimap | square, dotted zone | rounded-square frame, grid letter in the corner, zone ring as a line (dots kept on the full map only), player cone |
| Objective card | translucent slate | ink plate, phase on one line, timer big; collapses to the top strip after 10 s |
| Vitals | health segments + cut medkit count (B6) | health bar with damage trail (white chunk fades), armor plates above (already built), medkit count as a key cap |
| Weapon card | large translucent box | compact: weapon name, fire mode, ammo big (tabular), reserve small, low-ammo danger tint, reload ring on the crosshair |
| Abilities | boxes with READY under them | key cap + icon + radial cooldown, READY as a signal-amber glow, no text |
| Kill feed | top right rows | ink rows, killer / weapon icon / victim, your name in signal, headshot mark |
| Toasts | various | one toast stack bottom left (pickups, armor, level), max 3, slide in |
| Full map (B5) | HUD on top | map owns the screen: HUD hidden, world markers hidden, legend panel restyled |
| Death / spectate / results | separate styles | same kit; results title "LAST TRAIN STANDING" (or your choice); standings already built |
| Pause / settings | Reach UI kit | restyled header, tabs and key caps to match |

## 4. Lobby

### Shell (fixes B1, B2, B4)

One persistent shell on every tab: top bar (logo, tabs with key caps Q/E, profile chip with level ring, coins, settings), footer
(key caps for the screen's actions, server status, ping in its own slot), and one content area that each tab swaps.
Switching tabs closes the previous screen for good (B1).

### Screens

| Screen | Plan |
|---|---|
| PLAY | Operator on stage, left column: mode card (map art, SOLO / 20 PLAYERS) and a big signal-amber **DEPLOY** button with state (READY / SEARCHING 0:12 / CANCEL) (B3); daily challenges as compact rows with progress bars; right column: party slots and chat (collapsed to one line until focused). |
| OPERATORS | Same shell; operator list as portrait cards with role icons; slot tabs (uniform, vest, headgear, headset) as icons; abilities as three cards with key caps. |
| WEAPONS | Keep the layout (it is the strongest screen); kit restyle, mastery bars in signal, rarity edges. |
| BATTLE PASS | Tier track with the current tier centred and glowing, claimable tiles pulsing, free / premium rows clearly labelled, rarity edges, CLAIM ALL as primary. |
| CHALLENGES | Rows with progress bars and claim buttons; summary panel kept. |
| STORE | Portrait cards (operator rendered from the stage camera into a texture, no new art) (B9); price button primary; owned / locked states. |
| LEADERBOARDS | Podium kept, restyled; empty state with a call to action. |
| Inbox, level-up, party | Same panels, toasts and modals as the kit. |

## 5. Order of work

| Phase | Work | Check |
|---|---|---|
| 0 | Bugs that are not part of a redesign: B1, B4, B5, B6, B8 (done, 56d84d22: checked with `-lobbytour` and the map test) | `-lobbytour`, map test |
| 1 | RB UI Kit (tokens, widgets, key caps, sounds) in `UI/Kit` (done, 56ff3b07 + 049ffd6a: `-uikit` sheet checked over the lobby and a match) | screenshot of the widget sheet |
| 2 | HUD: top strip, compass, minimap, vitals, weapon card, abilities, kill feed, toasts (done, 67590673..5358f3c8: ping, armor and fx tests; toasts seen in the armor test's log) | `-uisurvey` + combat test aids |
| 3 | HUD: full map, death, spectate, results (done, 1c00adbf + a4c3f192: `-matchscreens` and standings tests); pause is the Reach pack's scene UI, moved to phase 6 | map / standings tests |
| 4 | Lobby shell (top bar, footer, tab switching) (done, b07d9907 + a37163f3: the scene's Top_Header kept above every tab, amber tab underline, key-cap footers, server status kept) | `-lobbytour` |
| 5 | Lobby screens: PLAY, OPERATORS, BATTLE PASS, STORE, then the rest (done, faf6609a..bccfad90: amber DEPLOY, kit menus and tabs, Battle Pass amber, Store portraits shot on the lobby stage) | `-lobbytour` |
| 6 | Motion and sound pass, reduce-motion and UI-scale settings (done, e0bb6fe4 + 6b55efb0: HUD SCALE 80-120%, REDUCE MOTION, one UI sound set, pause menu in amber) | play test by you |

Each phase is built and screenshotted locally before the next; nothing is deployed until you say so.

## 6. Open decisions

1. Accent colour: signal amber (#FFB547), chosen.
2. Win title: LAST TRAIN STANDING (in place of "VICTORY ROYALE"), until you pick another.
3. Store portraits: render from the 3D operator (no new art) now, or wait for painted art.

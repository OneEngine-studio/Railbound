# Plan: new operators and OneEngine Store integration

Branch `feature/characters-store` (from `feature/plane-drop`, 94bc90da). Gitops: local branch `feature/store-integration`
(not pushed). Store repo: local branch `feature/railbound-integration` (not pushed). Nothing is deployed or pushed to a registry.

## Part 1: new playable characters

### 1.1 What the five archives hold (checked in Unity 2023.1 batchmode, imported as Humanoid)

See section 1.4 for the measured numbers. Short version:

| Archive | Rig | Verdict |
|---|---|---|
| Male Military Soldier | Mixamo (`mixamorig:*`, 65 bones), maps to Humanoid | **Good** |
| teci_pilot | none (static mesh, no skin) | **Not usable**: no skeleton, no textures |
| CYBORG SOLDIER RX-1000 | Blender Auto-Rig Pro with face controls | **Not usable**: see 1.4 |
| Modern Military Ghillie Soldier | none (AI-generated static mesh) | **Not usable**: no skeleton |
| Sci-Fi Character 08 | Unreal mannequin skeleton, maps to Humanoid | **Good**, after texture and polygon work |

A static mesh cannot be animated. Both static models can be rigged (for example by uploading the FBX to mixamo.com) and then
go through the same pipeline; that is a manual step for the artist, not something to fake in code.

### 1.2 How they go in (the existing pipeline, `docs/character-skins.md`)

Every playable model is a "skin": its meshes are moved onto the MIL-R5 skeleton by `CharacterSkinBaker`, so the gameplay
retargeter, hand and leg IK and ragdoll drive it unchanged. Skins sync by id for players (`PlayerSkinNet`, an owner-written
`NetworkVariable<FixedString32Bytes>`) and bots (`BRNetBot.skinId`, server-written). The lobby operator list and the Store
pick up every usable catalog entry, and portraits are rendered from the model itself.

Work:
1. `CharacterSkinBaker`: accept the Unreal mannequin skeleton by mapping its bone names to the Mixamo names it already uses
   (`pelvis` -> Hips, `spine_01..03` -> Spine..Spine2, `clavicle_l` -> LeftShoulder, `upperarm_l` -> LeftArm, `thigh_l` -> LeftUpLeg,
   `calf_l` -> LeftLeg, `ball_l` -> LeftToeBase, fingers `index_01_l` -> LeftHandIndex1, ...). Twist bones fall back to their parent.
2. Import: copy only what a skin needs into `Assets/Project/character/<name>/` (no .blend/.glb/.obj, no Unreal project). Textures:
   4K TGA sources are resized to 2K PNG and packed into HDRP mask maps (R metallic, G AO, A smoothness) by an editor step;
   materials are HDRP/Lit made in code (`CharacterSkinImport`).
3. Sci-Fi 08 ships several heads, hats and bags in one file: bake ONE outfit (one head, one hat or none, one bag set), drop the
   rest, so the skin stays in the budget of the current ones (8k-30k triangles).
4. Catalog entries (`CharacterSkinSetup`): ids `ranger` (Male Military Soldier) and `vector` (Sci-Fi 08), prices, bots allowed.
   Same prices in the Nakama module `OPERATOR_PRICES` (`op_ranger`, `op_vector`), or the server refuses to sell them.
5. Check: bake log (bones that fell back, scale), lobby screenshots (operator select, Store card portrait), and a local match
   with two clients and bots where each client wears a new skin (`-skin <id>`) and sees the other's skin and bots wearing them.

### 1.3 What went in

| id | name | model | coins (`OPERATOR_PRICES`) |
|---|---|---|---|
| `ranger` | Ranger | Male Military Soldier, desert colourway | 3000 |
| `ranger_urban` | Ranger Urban | same model, the pack's second (urban) colourway of the same atlas | 3000 |
| `vector` | Vector-08 | Sci-Fi Character 08, outfit 1 | 4000 |
| `vector_shadow` | Vector-08 Shadow | same, the pack's texture set 2 | 4000 |
| `vector_arctic` | Vector-08 Arctic | same, the pack's texture set 3 | 4000 |

All five are bot-eligible. The catalog now has 10 usable skins; the lobby Store pages them (two rows of up to 7 cards, `<` `>`).

### 1.4 Measured (Unity 2023.1 batchmode import as Humanoid, `NewOperatorImport` / `CharacterSkinBaker` logs)

| Archive | Humanoid | Triangles | Skinned / static meshes | Size | Textures |
|---|---|---|---|---|---|
| Male Military Soldier | valid, 52 bones mapped, none missing | 9,870 | 1 / 0 (65 bones, 121 blend shapes) | 2.01 m bounds, file scale 0.01 | one atlas in two colourways, bump (normal), metallic, AO (PNG) |
| teci_pilot | no: 0 bones mapped | 30,757 | 0 / 1 | 1.90 m | none (6 empty materials) |
| CYBORG SOLDIER RX-1000 | maps (45 bones) but only 4 meshes are skinned | 304,093 | 4 / 53 (helmet, chest, hands, fingers, weapon are static) | **21.4 m** bounds | none in the FBX (15 empty materials) |
| Modern Military Ghillie Soldier | no: 0 bones mapped | 17,326 | 0 / 1 | 1.80 m | base colour, normal |
| Sci-Fi Character 08 | valid, 52 bones mapped, none missing | 250,243 (every head, hat and bag at once) | 13 / 0 | 1.87 m | 4K TGA sets (3 colour variants) |

Why the three are not usable:
- **teci_pilot, Ghillie**: no skeleton at all; a static mesh cannot be animated. They need rigging first (mixamo.com), then the
  normal pipeline.
- **RX-1000**: 53 of its 57 meshes (armour, helmet, hands and every finger) are static parts parented to bones in Blender's
  Auto-Rig Pro, which Unity imports as rigid children with a 21 m scale problem; 304k triangles is ten times the budget; and the
  FBX carries no textures. Fixing it is a modelling job (skin the parts, decimate, bake textures), not an import setting.

Bake results:
- `ranger`, `ranger_urban`: 9,870 triangles worn, aligned with scale 1.090, 44 limb links re-posed, 0 bones fell back to the hips.
- `vector*`: left out bags 1-4, bags and belts, hats 1-2, head 1 and the 67k-triangle shoe details 2; body decimated in the
  editor (`MeshDecimator`) from 61,938 to 24,774 triangles (18,582 collapses, seam and UV-border vertices locked); 37,872
  triangles worn, scale 1.063, 34 limb links re-posed, 0 bones fell back. Textures resized to 2K and packed into HDRP mask maps.

## Part 2: OneEngine Store integration

### 2.1 What the store offers today (`one_engine_store`)

| Feature | Where | Notes |
|---|---|---|
| Accounts: email + password, email codes, password reset | Platform API `/v1/auth/*` | Argon2id, rotating refresh tokens |
| Social login: Google (desktop PKCE, loopback) | `/v1/auth/google`, `/v1/auth/providers` | the only social provider |
| Library / ownership | `/v1/library`, `/v1/library/:id/claim` | Railbound is free; ownership checked on the server |
| Downloads, updates, blocked builds | `/v1/products/:id/builds/latest`, depot | |
| Launch tickets to Nakama | `/v1/launch-tickets`, `/internal/tickets/redeem`, a Nakama hook | single use, 60 s, `oe:<userId>` |
| Play time | launcher only: process lifetime on that PC | not on the server, not per account |
| Coins (Stripe) | separate payments service | out of scope here (see 2.6) |
| Achievements | **none** | to build |

### 2.2 Sign-in

- **From the launcher** (Steam-like): the launcher already starts `Railbound.exe --oe-ticket=...`. The game signs in to Nakama with
  `AuthenticateCustom(ticket)`; the Nakama `beforeAuthenticateCustom` hook redeems the ticket at the Platform API with the service key
  (server to server) and swaps it for the identity `oe:<storeUserId>`. Store display name becomes the Nakama username.
  The store's hook is merged into Railbound's Nakama module (one JS module per server). Its "deny device/email auth" part is NOT
  taken: guest login stays as the fallback.
- **In the game, without the launcher**: the login screen offers SIGN IN WITH ONEENGINE (email + password, create account, email
  code), CONTINUE WITH GOOGLE (shown only when the store reports a Google client), and PLAY AS GUEST. The game talks to the Platform
  API for the store sign-in, asks it for a launch ticket (claiming the free game first if needed), and signs in to Nakama with that
  ticket, so Nakama only ever trusts tickets it redeemed itself. No password or store token reaches Nakama; the store refresh token
  is not stored by the game (the Nakama session is, as today).
- **Guest progress**: when a store account signs in for the first time on a PC that has a guest account, the game offers to move the
  guest's progress into it. RPC `railbound_adopt_guest` (player session of the NEW, empty store account + the device id) moves the
  `oe:` identity onto the guest account and deletes the empty one; the game then signs in again. Refused when the store account
  already has progress or the guest account already belongs to a store account.
- Endpoint for the store API comes from `ServerConfig` (like Nakama); test builds may point both at 127.0.0.1 only.

### 2.3 Achievements (server-authoritative)

- Definitions in the Nakama module (id, name, description, stat, goal, hidden, coin reward). Unlocks are computed only from data the
  client cannot forge: the game server's `railbound_report_match`, the player's level, owned operators, season tier, and server-counted
  play time. A client RPC can read them, never set them.
- Stored in the write-protected profile (`player_economy/profile`, field `achievements`). Unlock sends notification 104 (toast in the
  lobby) and pays its coins once.
- Store side (new): Platform API keeps product achievement definitions and per-user unlocks. Nakama registers the definitions on
  start (`PUT /internal/products/railbound/achievements`) and reports unlocks of store accounts (`POST /internal/achievements/unlock`,
  service key; the API checks the id against the registered definitions). Unlocks that fail to send are kept and retried.
  The launcher reads `GET /v1/products/:id/achievements` (definitions with global unlock %) and `GET /v1/me/achievements`.

### 2.4 Play time

- The game sends `railbound_playtime` every 60 s while running. The server counts at most the real time since the last beat
  (capped at 90 s per beat, nothing after a gap), so a client cannot add hours. Stored in `player_stats/playtime` (write-protected).
- Store accounts: Nakama forwards the counted seconds to the Platform API (`POST /internal/playtime`) at most every 5 minutes;
  the launcher shows the account's play time (all PCs) instead of only this PC's process time.
- Play-time achievements use the server count.

### 2.5 Also fitting

- The in-game ticket names the build (`buildId` = game version): a build the store has blocked cannot sign in ("Update the game").
- The lobby shows the account kind (OneEngine name or GUEST) and, for guests, a SIGN IN WITH ONEENGINE action.

### 2.6 Not in this change

- Store coins (Stripe, payments service): real money and a separate service; joining them to Nakama coins needs its own design.
- Friends/presence in the launcher, cloud saves.

### 2.7 UI (RB UI Kit, design first)

- **Login screen**: left column on the login screen (it replaces the old sign-in dock and the centre logo with its status line): RAILBOUND title, a panel "SIGN IN" with ONEENGINE (primary, signal amber),
  GOOGLE (secondary, only when offered), divider, PLAY AS GUEST (ghost). Email form slides in the same panel (220 ms): email,
  password, SIGN IN, CREATE ACCOUNT, FORGOT. Code entry: six boxes. Errors inline under the field, never a blocking popup.
  Started by the launcher: one line "SIGNING IN WITH ONEENGINE" with the spinner, no buttons.
- **Guest progress modal**: RB modal, guest level and matches (real numbers from the server), MOVE PROGRESS / START FRESH.
- **Achievements**: a lobby screen (from the profile card): header count `12 / 30` and a progress bar; a grid of tiles (icon glyph,
  name, description, progress bar with real progress, unlock date); locked hidden ones show "Hidden". Unlock toast in the lobby.
- **Launcher**: Game page gets an "Achievements" section (count, bar, tiles in the launcher's own design system) and the server
  play time in Library and Activity.

### 2.8 Tests (all local)

- Platform API: vitest for the new routes (definitions, unlock validation, idempotency, service key, play time).
- Nakama: a local Nakama 3.37 in Docker with the module and a local Platform API; node test `store-test.js`: ticket sign-in,
  spent/expired ticket refused, guest still works, adopt guest, achievements only from the game server, store receives unlocks,
  play-time capping.
- Game: full client against the local Nakama + Platform API: start with a ticket (as the launcher does), in-game email sign-in,
  guest fallback, achievements screen and toast; screenshots of every new screen.

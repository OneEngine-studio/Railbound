# Dynamic weather and new environment props: integration plan

Branch `feature/weather-and-props`, from `feature/characters-store` (1.1, d0640e8f).

Inputs:
- `Assets/DynamicWeatherSystem`: "URP Dynamic Weather System" 1.1.0.
- `Downloads/env_model`: 11 model archives.

## 1. What the survey found

### 1.1 The weather package is URP-only, and MAP-2 is HDRP

The package README says *"URP only — Built-in and HDRP are not supported"*. Measured against MAP-2's real setup (batchmode probe of the scene):

| Package module | What it does | In MAP-2 (HDRP 15) | Verdict |
|---|---|---|---|
| LightModule | sets `sun.intensity` to the state value (0.25–1.3) and `RenderSettings.ambientLight` | The sun `MorningSun` is **130,000 lux**. Setting it to 1.3 makes the map pitch black. HDRP ignores ambient mode. | **Breaks the map**; replaced |
| FogModule | `RenderSettings.fog` | HDRP ignores it. MAP-2 fog is a Volume `Fog` override (volumetric, mean free path 800 m). | No effect; replaced |
| SkyModule | tints the skybox material | `RenderSettings.skybox` is empty. The sky is a `PhysicallyBasedSky` plus volumetric clouds. | No effect; replaced |
| Rain / Snow | particles with `Universal Render Pipeline/Particles/Unlit` | That shader is not in the HDRP build, so the default particle material renders wrong. | Kept, with an HDRP material |
| Lightning | a 2nd directional light at intensity 3, `Random` timing | 3 lux does not show in HDRP. Random timing differs on every client. | Replaced (HDRP lux, deterministic) |
| Wind | drives a WindZone | MAP-2 has a `Wind` WindZone at the root. | Reused idea (drive the scene's WindZone) |
| Audio | crossfades looping clips | Works in any pipeline. | **Kept as is** |
| WeatherCycle / WeatherManager | `UnityEngine.Random` schedule, local coroutine transitions | Every peer would pick a different weather. | Replaced by a server-seeded timeline |

So the package cannot be dropped in. It stays in `Assets/DynamicWeatherSystem`, untouched, and supplies:
- the data model (`WeatherStateData` and `LerpInto`);
- the rain and snow particle modules;
- the `AudioModule`;
- its audio clips.

A Railbound-side layer drives HDRP natively.

### 1.2 Models (`env_model`)

| Archive | Format | Size / content | Use |
|---|---|---|---|
| aaa-crate-finished | FBX + 4 PNG (4K) | single crate | cover crates |
| abandoned-building-shop-old-house | FBX + 40 PNG (4K, 504 MB) | multi-material shop building | POI landmark |
| fences-concretes-metal-desert-old-pack | FBX + 17 PNG | 5 fences | perimeter / cover |
| low-concretes-fences-pack | FBX + 70 PNG | 14 concrete barrier variants | cover |
| hut-gameready-realistic-fbx | FBX + 4 PNG (8K diffuse) | hut | POI building |
| old-house-with-rusty-roof | GLB (137k tris) | AI-generated (Tripo) single mesh | landmark house (solid) |
| old-rusty-roof-house | GLB (133k tris) | AI-generated stilt house | landmark house (solid) |
| rusty-roof-house | GLB (172k tris) | AI-generated house | landmark house (solid) |
| realistic-broken-pillars | GLB (28k tris) | broken pillars | ruins cover |
| watchtower | FBX + 3 PNG | watchtower | overlook |
| **halo-3-map-retextured-and-remodelled** | GLB 82 MB | a remodel of a level from *Halo 3* | **Not imported**: it recreates another game's map (third-party IP). It is also a whole map, not a prop. |

- None of the archives carries a licence file. These look like Sketchfab downloads, often CC-BY. **Check each licence before release.** Credits go in `Assets/Project/Art/EnvProps/CREDITS.md`.
- Unity has no GLB importer in this project. A small converter turns the 4 GLB files into OBJ geometry; their textures ship next to them as JPEG, so no new package is needed.
- The 4K/8K textures would cost several GB of VRAM. They are imported at **2048 max** (1024 for small props), compressed (BC7, BC5 normals).
- Metallic, AO and roughness are packed into HDRP **mask maps** (R metal, G AO, A smoothness).

### 1.3 How MAP-2 and the match are built (constraints)

- The MAP-2 scene and its terrain are **not in git**. A build copies them from the main checkout. Map fixes therefore live in code that runs when MAP-2 loads, on the server and on every client. `TerrainRockColliders` and `MatchLook` already work this way.
- The terrain is 4×4 tiles of 1 km.
- Bots path on a **baked NavMesh** (55k tris, a `NavMeshSurface`). They side-step what the NavMesh does not know with raycasts.
- Match state replicates through `BRMatchCoordinator`, a NetworkBehaviour added at runtime on the scene's `[BR] Zone Manager` NetworkObject. The drop route is already a server-written `NetworkVariable<DropRouteData>` keyed on **server time**.
- NGO: client and server must be built from the same commit. A new NetworkVariable changes the wire format, so this ships as **version 1.2** with a matching server image.

## 2. Design

### 2.1 Props: static, deterministic, zero network cost

- **Assets**: `Assets/Project/Art/EnvProps/<Pack>/`. Each pack gets:
  - one prefab per usable piece;
  - HDRP/Lit materials with mask maps;
  - LODGroup (LOD0 original, LOD1 ≈ 35 %, LOD2 ≈ 12 % through the project's `MeshDecimator`, then culled).
- **Colliders** follow the laws of physics:
  - Every piece is a **static collider** on the `Default` layer, which bullets, footsteps, grenades and vehicles already hit (the same as the existing villages).
  - Box-like pieces (crates, barriers, fences, pillars) get **BoxColliders** fitted to the mesh parts.
  - Buildings get a **MeshCollider of a decimated copy** (≤ 4k tris). It is exact enough for cover and cheap for the physics broadphase.
  - Static colliders have no Rigidbody, so they cost nothing per frame and cannot be pushed around or drift between peers.
- **Bots**: each placed piece gets a **carving `NavMeshObstacle`** (static, carve-only-stationary). The baked NavMesh gets holes on the server, and bots path around the new buildings.
- **Placement**: a placement table (`EnvPropLayout` ScriptableObject in `Resources`) lists piece id, position and rotation. An editor tool (`Railbound/Map/Plan Env Props`) computes it once from MAP-2. Spots must:
  - be flat (slope and height spread probes);
  - be clear of every existing collider, spawn point and the water;
  - be inside the playable circle;
  - keep a minimum distance from the existing POIs.

  At runtime `MapEnvProps` (RuntimeInitializeOnLoad, MAP-2 only) instantiates the table. Every peer builds the same world from the same data: there is no random number and no NetworkObject, so **nothing new crosses the network** and the NetworkPrefab list is unchanged.
- **Server**: the dedicated server builds the colliders and obstacles too. Renderers are switched off there.

### 2.2 Weather: server-seeded deterministic timeline

**What crosses the network**: one `WeatherPlanData` struct (seed, start server time, id), held in a server-written `NetworkVariable` on `BRMatchCoordinator`. It is about 20 bytes, sent once per match and to late joiners.

**Timeline** (`WeatherTimeline`, pure functions):
- It maps `(seed, seconds since start)` to *(state A, state B, blend t)*.
- It also gives the lightning strikes as *(time, position)*.
- Every value comes from a hash of (seed, segment index). Any peer, at any moment (late join or reconnect), gets the same answer without replaying history.
- The time base is `NetworkManager.ServerTime`, so clients agree to within their clock-sync error (tens of ms).

**Match schedule**:
- The drop starts **Clear** (visibility for the drop).
- The weather then changes every 3–5 minutes, with 45 s blends, between Clear, Overcast, Fog, Rain and Storm.
- Snow is **not** in the jungle map's cycle.

**Client view** (`MatchWeatherView`, never on a headless server):
- **HDRP Volume** at priority 30 (above the map's 0–1, below MatchLook's 40):
  - Fog: mean free path from 800 m down to 70 m in fog, base height, tint and albedo. The tint pulls the fog (which takes its colour from the blue sky) back to grey.
  - Fog is forced **on** in every kind but Clear, even when the player's Fog setting is off. Otherwise that setting would see through fog and rain. Plain fog is nearly free; volumetric fog still follows the setting.
  - Sky clouds: MAP-2 draws them with HDRP's 2D **cloud layer**. The project's HDRP assets do not support volumetric clouds (`supportVolumetricClouds: 0`), so the weather drives the cloud layer's opacity, tint and exposure. Volumetric cloud values are set too, for a quality level that supports them.
  - Exposure compensation, and a lower auto-exposure floor in bad weather (dark but readable). Fixed exposure gets a matching value.
- **Sun disk and flare** dim with the cloud cover.
- **Sun**: scaled *relative to the map's own 130,000 lux* (overcast ≈ 25 %), never set in absolute units.
- **Wind**: the scene's WindZone (trees, grass) and the cloud wind.
- **Rain / Snow**: the package's particle modules, following the camera, with an HDRP material.
  - Rain falls at its state speed (8–12 m/s, terminal velocity for drops) and is tilted by the wind vector.
  - Particle **world collision**: drops die on roofs and terrain, so it does not rain inside buildings.
- **Lightning**:
  - A strike lights an HDRP directional flash (lux, no shadows) and a flicker curve.
  - Thunder comes after **distance / 343 m/s** (speed of sound), and the farther the strike, the quieter the thunder.
  - Strike times and positions come from the timeline, so all players see the same strike.
- **Audio**: the package's `AudioModule` crossfades rain and wind loops. Sources route through `AudioRouter` (the SFX slider applies).

**Gameplay**:
- Weather is visual and audible only. It changes no hit, damage or movement rule, so it is fair and adds no server cost.
- Every player sees the same fog at the same moment, because the timeline is shared.

**Off switches**: `-noweather` (performance tests and QA comparisons). The server logs `[Weather] plan seed=… state=…` for QA.

### 2.3 What stays unchanged

- MAP-2 scene and terrain (not edited).
- The NetworkPrefab list.
- Loot, spawns, zone, drop, bots' brains.
- MatchLook.
- The URP package code.

## 3. QA (to be run before release)

1. **Compile and import**: 0 errors. All prefabs have colliders and LODs. No pink materials (screenshot of each prop).
2. **Server build (headless)**: MAP-2 loads, props built with colliders, no renderer errors. `[Weather] plan` is logged.
3. **Two clients plus the local match server** (local stack):
   - both log the same plan id and seed, and the same weather state and blend at the same server time;
   - lightning strike times and positions match;
   - a late joiner gets the current weather instantly.
4. **Physics**: scripted probes on the server and a client.
   - Raycasts against every placed prop hit, at identical points on both.
   - A player cannot walk through walls.
   - NavMesh paths go around the props.
5. **Regression**: drop, loot, zone, bots, kill feed, match end. 0 exceptions in the client and server logs. Frame time compared with `-noweather`.

## 4. Build and ship

- Version **1.2**.
- The Linux server image and the Windows release client are built from the same commit.
- The image is pushed to the registry and the branch to GitHub. A gitops PR bumps the tag; merging it (the deploy) waits for the user's go.

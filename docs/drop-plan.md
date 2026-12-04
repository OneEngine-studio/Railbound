# The drop: plane, jump, freefall, parachute, landing

Design plan for how every match starts. Built with our own models (C-17 cargo plane, parachute, parachute pack), in the
Railbound look (amber kit HUD), with the genre's familiar flow: a plane crosses the map, everyone chooses where to jump,
falls, opens a parachute and lands.

## 1. Timeline of one match start

| Phase | Where the player is | What happens | Duration (MAP-2) |
|---|---|---|---|
| Warmup (exists) | on the ground at a spawn | countdown; top banner "BOARDING IN 0:10" | 10 s |
| Boarding | fades in aboard the plane | screen fades 0.4 s; the route appears on the minimap; "DOORS OPEN IN 0:05" | until the plane reaches the map edge |
| Green light | aboard | rear ramp opens, green light, chime: "JUMP [SPACE]" | while the plane is over the map |
| Last call | aboard | the last 6 s over the map: "LAST CALL 0:06", pulse | 6 s |
| Auto-eject | thrown out | anyone still aboard at the far edge jumps automatically | instant |
| Freefall | in the air | steer, dive or brake; open the parachute at any time | about 8–15 s |
| Parachute | under canopy | steer to a landing spot; opens on its own at 55 m above ground | about 6–12 s |
| Landed | on the ground | canopy collapses, pack comes off, weapons usable | from here the match is normal |

- The plane's route is new every match: a straight line through a random point within 35 % of the map radius of the centre,
  in a random direction. It starts 150 m outside the playable circle and ends 150 m past it.
- The plane flies at the highest terrain point + 320 m, at 26 m/s. On MAP-2 (300 m radius), it is over the map for about 23 s
  and in the air for about 35 s in total.
- The storm's first phase waits until the plane has left the map plus 20 s. Bots stay passive until they land.

## 2. Controls and feel

**Aboard** (invisible, cannot be hurt or shoot)
- The camera orbits the plane: the mouse looks around, the wheel zooms 25–60 m.
- [SPACE] / gamepad A jumps, only while the doors are open.

**Freefall**
- Mouse: heading. With no key held, the player sinks at 32 m/s and drifts forward at 14 m/s.
- [W] dive: head-down pose, 48 m/s down and 22 m/s forward. The FOV widens, the camera shakes slightly and the wind gets louder.
- [S] brake: flat pose, 22 m/s down and 6 m/s forward.
- [A] / [D] strafe at 10 m/s.
- [SPACE] opens the parachute (from 1 s after the jump).

**Parachute**
- Opening takes 0.8 s: the canopy inflates with a thump, and the speed blends down over 1 s with no snap.
- With no key held: 7 m/s down and 10 m/s forward.
- [W] pull forward: 13 m/s forward and 9 m/s down. [S] flare: 4 m/s forward and 5 m/s down.
- [A] / [D] turn at 60°/s, and the body and canopy bank into the turn.

**Landing**
- Triggers when the ground (or a roof) is less than 1.2 m below.
- The canopy collapses and falls away over 1.5 s, the pack is removed, and there's a landing sound and the land-to-idle animation.
- No fall damage on a drop landing.

Players can be shot in freefall and under the parachute, as in other battle royales. Aboard the plane they can't.

## 3. Edge cases (error handling)

- **Hitting a tree, cliff or building in freefall:** a sphere cast ahead of the player catches it. Above parachute height, the
  parachute opens at once; lower down, the player lands.
- **Steering off the map:** steering is held inside the storm's starting circle plus 60 m, so nobody can glide out of the map.
- **Stuck in the air:** if a player is still airborne 90 s after jumping, they are placed on the ground below.
- **No ground found under the player:** the terrain height is used. If there's no terrain either, the player lands at their
  old ground spawn. All three cases are logged.
- **Bad route:** if the route can't be built (no terrain, map radius 0), the match starts the old way, on the ground, and logs why.
- **Joining after the plane has left:** the player starts on the ground at a spawn, as today. Joining while the doors are open:
  the player boards.
- **Disconnecting while aboard or in the air:** the server treats it as leaving, exactly as today.
- **Reconnecting:** the player comes back on the ground where their body is.
- **Leaving to the lobby mid-drop:** handled by the existing leave path. The new wind and plane sounds belong to the match
  scene, so the scene-end fade stops them.
- **Missing model or animation:** a warning is logged once, with a fallback: a plain box plane, no canopy model, or no pose.
  The drop still works.

- **Storm and ground guards (found in QA):** the plane flies in from outside the storm's opening ring, and the player and
  bot "ground guards" put anyone hanging 30 m up back on the ground. Characters in the drop are exempt from storm damage,
  the zone warnings and both guards.

## 4. Bots

- Bots board too. Each bot is given a landing spot (its current ground spawn).
- The server makes each bot jump when the plane is nearest that spot, with ±2 s of jitter so they don't all jump at once.
  It then flies the bot along the same freefall and parachute path to the spot.
- Everyone sees bot canopies in the sky. A bot's AI wakes up when it lands.

## 5. Networking

The design adds no new network objects.

- **Route:** the coordinator replicates the route: start, end, altitude, speed and departure server time. Every machine
  computes the plane's position from the server clock, so the plane is in the same place on every screen.
- **Drop state per character:** one byte (aboard, freefall, parachute, landed). The owner writes it for players; the server
  writes it for bots. Remote machines show or hide the body, pack, canopy and pose from it.
- **Movement:** stays owner-authoritative, as player movement already is. The server refuses damage to anyone aboard.
- **Compatibility:** this changes the netcode, so the server image is redeployed from the same commit as the client.

## 6. Visuals

- **Plane:** HDRP materials from the supplied textures.
  - The rear ramp (the separate `DropDoor` part) swings open at green light.
  - A red/green jump light by the ramp (blinking in the last call), and a real shadow sweeping across the terrain.
    (Wing-tip contrails: not built yet.)
  - After the route it flies on 600 m and is removed.
- **Pack:** worn on the back from boarding until landing. The canopy lines attach to it.
- **Canopy:** the player's own canopy is amber. Everyone else's uses the model's own colours.
- **Poses (as built):** JU's own in-air animation state on every machine. The whole body pitches belly-down (70°, 88° in a
  dive, 45° braking) and banks with strafing; under the canopy it hangs upright with the hands on the risers (IK).

## 7. HUD (RB kit, amber accent)

- **Top centre:** the flight banner with the phase text and a key cap: BOARDING / DOORS OPEN IN 3 / JUMP [SPACE] /
  LAST CALL 0:06.
- **Under the banner:** "14 ABOARD".
- **Right edge:** an altitude bar marking the parachute's opening height, the metres above ground and the fall speed.
- **Prompts:** "DEPLOY [SPACE]" in freefall, a "STEER [A][D]" hint under the canopy, and nothing once landed.
- **Minimap and full map:** the route line and a plane marker while aboard and in the air. (As built: the minimap keeps its
  zoom; the whole route shows on the full map [M]. The drop HUD hides while the full map is open.)
- **States:** prompts fade 0.2 s; no interface sound on auto-eject, just the wind. Everything follows HUD SCALE and REDUCE MOTION
  (REDUCE MOTION turns off the camera shake and FOV kick).

## 8. Sound

- Engine drone inside the cabin, muffled. Outside, a positional jet roar from the plane.
- Ramp alarm and hydraulics at green light, and a jump whoosh.
- Wind loop whose volume and brightness follow the fall speed.
- Canopy open thump and a flutter loop, then a landing thud (the existing `Player_Land`).
- As built: the eight clips (cabin drone, jet, wind, flutter, canopy open, jump, ramp alarm, ramp hydraulics) are synthesized
  for this game (no third-party recordings), 48 kHz mono, in `Resources/Audio/Drop`. Ground ambience ducks aboard and in the air.

## 9. Assets

| Model | Source | In the game |
|---|---|---|
| C-17 plane | 39k triangles, 2K textures | used as is, with HDRP materials; ramp door kept as a separate part |
| Parachute | 580 triangles | used as is |
| Parachute pack (hip bag) | 12k triangles, 70 MB FBX, 25 × 4K textures | mesh saved as a mesh asset; textures packed to 1K HDRP mask maps (about 20 MB in total instead of 220 MB) |

## 10. QA plan

- **Automated test `-droptest DIR`** (full client against a server):
  - Logs every phase with time, altitude and speed, and takes screenshots aboard, in freefall, under the parachute and landed.
  - Checks: landed inside the map; health unchanged; parachute opened at or above 55 m (or by hand); time in the air; bots
    landed; no exceptions.
- **Variants:**
  - jump at the first moment;
  - jump at the last call;
  - never jump (auto-eject);
  - dive straight into a hill;
  - open the parachute at once (longest glide);
  - leave to the lobby mid-air (no sounds left).
- **Two clients on a local Docker server:** each sees the other's plane position, canopy and landing.
- **Cloud check after the deploy.**

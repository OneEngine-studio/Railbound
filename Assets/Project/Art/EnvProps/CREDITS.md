# Environment props: sources

The models came from the `env_model` download (11 archives). None of the archives carries a licence file. They look like Sketchfab downloads, which are often CC-BY and then need an in-game or store-page credit. **Confirm each licence before a public release.**

| Folder | Archive | Notes |
|---|---|---|
| Crate | aaa-crate-finished | FBX |
| AbandonedShop | abandoned-building-shop-old-house | FBX; its ground plane is dropped |
| DesertFences | fences-concretes-metal-desert-old-pack | FBX; 5 fences, ground planes dropped |
| ConcreteBarriers | low-concretes-fences-pack | FBX; 14 barriers, AO ground planes dropped |
| Hut | hut-gameready-realistic-fbx | FBX |
| Watchtower | watchtower | FBX, scaled ×2.8 |
| RustyHouseA | old-house-with-rusty-roof-3d-model-free | GLB (Tripo AI mesh) converted to OBJ, scaled ×10 |
| RustyStiltHouse | old-rusty-roof-house-3d-model-free | GLB (Tripo AI mesh) converted to OBJ, scaled ×11 |
| RustyHouseB | rusty-roof-house-3d-model-free | GLB (Tripo AI mesh) converted to OBJ, scaled ×10 |
| BrokenPillars | realistic-broken-pillars | GLB converted to OBJ |

**Not imported:** `halo-3-map-retextured-and-remodelled-4k-pbr`. It is a remodel of a level from *Halo 3* (third-party IP), and a whole map rather than a prop.

**Textures:**
- Reduced to 2048 (buildings) or 1024 (small props).
- HDRP mask maps are packed from the separate metal / AO / roughness maps (R metal, G AO, A smoothness).
- The conversion and texture preparation used `tools/env-props/prep_env.py`.

## Town textures (`Assets/Project/Resources/Towns`)

The MAP-2 towns (`MapTowns.cs`) use tileable texture sets from [ambientCG](https://ambientcg.com). They are **CC0** (public domain), so no credit is required and commercial use is allowed.
- Sets: Bricks105, Plaster007, PaintedPlaster017, Concrete042A, CorrugatedSteel005, CorrugatedSteel006A, Planks037A, PaintedMetal006.
- Downloaded as 2K JPG and reduced to 1K.
- Each set keeps the colour map and the OpenGL normal map. The HDRP mask is packed from the metalness, AO and roughness maps (R metal, G AO, A smoothness = 1 - roughness).

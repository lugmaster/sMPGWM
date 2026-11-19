# sMPGWM — Infinite Procedural Space Background

## Implementation plan for coding agent

**Project:** sMPGWM — 2D top-down multiplayer space shooter  
**Engine:** Godot 4.7.x Mono / C#  
**Target:** Stable 60 FPS gameplay; visual background generated locally on each client  
**Status:** Proposed implementation; prototype and benchmark before production integration

## 1. Objective

Create a reusable, visually rich **infinite 2D space background** made from layered procedural nebulae and stars, with **independent parallax scrolling** for a sense of depth. The background must:

- Appear continuous while the camera moves, without visible seams, resets, or obvious tile repetition.
- Support a large, chunk-organized multiplayer universe without requiring an enormous background texture.
- Be deterministic for a given universe seed and camera/world position.
- Run entirely as client-side visual presentation; never require network replication of nebula pixels or texture data.
- Be artist-adjustable through exposed per-layer parameters.
- Remain reusable as an independent game system rather than depending on inventory, UI, gameplay entity, or networking internals.

**Key architectural rule:** Separate **procedural background generation**, **parallax/camera mapping**, and **gameplay chunk loading**. A visual layer is not required to have the same boundaries as a gameplay chunk.

## 2. Five-layer visual design

Use the following as initial *tunable presets*, not hard-coded constants. Define a parallax factor as the fraction of camera translation applied to the sampling position; **1.0 = world-anchored**, **0.0 = screen-anchored**. Lower values appear farther away.

| Order (back → front) | Layer | Initial factor | Purpose | Rendering notes |
| --- | --- | ---: | --- | --- |
| 1 | **Deep Space** | `0.05` | Near-black base, subtle gradients and very tiny/dim distant stars | Lowest contrast; avoid visually busy noise |
| 2 | **Distant Nebula** | `0.15` | Huge diffuse blue/violet cloud structures | Large-scale noise, soft density mask, low opacity |
| 3 | **Main Nebula** | `0.35` | Detailed colored gas clouds, filaments, pockets of empty space | Multi-octave noise, domain warp, density shaping, gradients |
| 4 | **Starfield** | `0.60` | Sharper stars with variation in brightness and size | Deterministic positions; optionally subtle twinkle; avoid excessive overdraw |
| 5 | **Foreground Haze** *(optional)* | `1.15` | Faint wisps moving slightly faster than the world | **Render above the player** only if intentional; low opacity and gameplay readability are priorities |

**Visual grouping:** Noise octaves within a nebula constitute its *texture/shape*, not independent parallax layers. Parallax applies to the complete visual layer. An optional separate gameplay-world star/object layer (factor `1.0`) may be added later for objects that require genuine, stable world locations; it must not be confused with decorative stars.

## 3. Proposed architecture

A possible conceptual scene arrangement (adapt to the project's existing root/scene conventions):

```text
SpaceBackground (Node2D or dedicated presentation root)
├── DeepSpaceLayer        (viewport-filling CanvasItem + shader)
├── DistantNebulaLayer    (viewport-filling CanvasItem + shader)
├── MainNebulaLayer       (viewport-filling CanvasItem + shader)
└── StarfieldLayer        (viewport-filling CanvasItem + shader or deterministic stars)

ForegroundHazeLayer       (separate draw order / CanvasLayer above gameplay, optional)
```

`SpaceBackground` orchestrates visual settings and camera-relative coordinates. Each individual layer owns its material/parameters. Keep layer logic composable and reusable. Integrate with the game's camera via an explicit method or signal; do not let each layer independently discover gameplay state.

### Rendering strategy

**Prototype first:** Render each procedural layer only across the visible viewport and sample from an effectively unbounded deterministic field. Do **not** generate a texture for every gameplay chunk initially.

1. Use Godot `canvas_item` shaders for the procedural nebula layers.
2. Pass camera position, viewport-to-world scale, parallax factor and seed/seed-derived offsets as required.
3. Derive sampling positions from a stable coordinate space and camera movement (not from time and not solely from local `UV`).
4. When the camera moves, the viewport samples another portion of the *same* field. Crossing a gameplay chunk boundary must not reset the shader.
5. Use a fixed seed per universe; optional distinct per-layer seed offsets prevent correlated patterns.
6. Treat Godot `Parallax2D` as an optional helper, not a requirement. Its content repetition behavior is useful for tiling but not sufficient by itself for a nonrepeating procedural universe.

### Coordinate/parallax contract

For an axis-aligned, unrotated camera, conceptually:

```text
sample_position = screen_offset_in_world_units + camera_world_position * parallax_factor
```

This is a conceptual formula, **not drop-in GLSL**. The implementation must correctly account for canvas orientation, zoom, viewport size, camera center and coordinate units. In particular, `screen_offset_in_world_units` must be centered relative to the viewport, and the camera-to-shader translation must be in the same units as the procedural noise scale.

With the player centered on screen, a layer with factor `0.35` should translate visually by 35% of the camera's world-space displacement (after projection), while world-anchored objects translate by 100%.

Use high-level/double-precision world or chunk-origin coordinates where required for a very large universe. GPU shader floats have limited precision: implement a camera-relative origin/rebasing scheme if visible jitter or noise instability occurs far from `(0, 0)`. **Do not assume shader floats remain precise at arbitrary world distances.** When rebasing, preserve the procedural field's identity across origin changes (e.g. high/low split, stable tile origin with local offsets, or another carefully tested method).

### Multiplayer separation

- Background rendering is **cosmetic and client-side**.
- Clients can share the same universe seed/configuration but can freely vary viewport size, graphics quality and camera position.
- No background pixels, per-frame positions or generated textures should be synchronized over the network.
- Decorative parallax stars are not gameplay entities. Any star, station, planet, nebula region or other feature with gameplay significance must be represented by world data and coordinates separately.

## 4. Procedural nebula shader design

Recreate the main *ideas* of Blender node-based procedural nebula tutorials in Godot shaders rather than trying to port Blender's shader nodes one-to-one.

| Blender concept | Godot-side implementation idea |
| --- | --- |
| Noise / Musgrave-like layering | Noise function, layered fractal Brownian motion (FBM), or noise texture sampling |
| Voronoi / cellular structures | Cellular/Voronoi shader function if artistically useful |
| Mapping / vector math | Explicit coordinate scale, rotation, translation and warp |
| ColorRamp | Gradient texture or parameterized multi-stop colors |
| Mix / multiply / add | `mix()`, arithmetic, compositing |
| Emission/glow appearance | Bright colors plus optional HDR/bloom pipeline; validate actual project renderer configuration |

Nebula construction should be exposed as independently adjustable stages:

1. **Large-scale mask:** broad dense gas regions separated by substantial empty space.
2. **Mid-scale detail:** layered FBM or related noise for cloud bodies.
3. **Fine detail:** limited high-frequency wisps and edges.
4. **Domain warping:** distort sampling coordinates to create irregular, organic swirls.
5. **Density shaping:** thresholds/curves/smoothstep for boundaries and transparency.
6. **Colorization:** gradient between dark space, cool gas, warm gas, and highlights.
7. **Compositing:** alpha and blending calibrated to preserve gameplay readability.

Start with modest octave counts and expose parameters such as `noise_scale`, `octaves`, `warp_strength`, `density_threshold`, `opacity`, palette/gradient and `seed_offset`. Avoid an expensive full-screen shader with many unbounded noise evaluations.

**Potential future enhancement:** Introduce a deterministic *large-scale nebula region distribution* (sparse regions with unique centers, palettes and intensity) above the continuous noise field, so the universe has recognizable cloud areas and long stretches of empty space. This is not required for the first prototype.

## 5. Performance and fallback design

The game targets **60 FPS**, meaning the total frame budget is about **16.67 ms**; the background receives only a fraction of it. Measure actual GPU frame costs before choosing a production implementation.

Prototype options in this order:

1. **Fully procedural per-pixel viewport shader** — minimal texture memory and naturally continuous sampling; could be GPU-heavy.
2. **Hybrid** — use seamless/precomputed noise texture samples for some octaves and procedural warping/compositing for appearance.
3. **Generated/cacheable textures** — bake background regions to textures when needed and reuse them; only if benchmarks justify the complexity.

If caching is required, use **globally continuous coordinates** for texture generation and include an overlap/margin where sampling/filtering requires it. Never seed each chunk independently without continuity guarantees, and do not accept obvious borders as a byproduct of caching. Implement cache eviction for inactive visual regions independently from gameplay chunk lifecycle.

Implement graphics presets, at minimum:

- **Low:** reduced cloud/detail complexity, no optional foreground haze.
- **Medium:** default layered cloud and star rendering.
- **High:** enhanced fine detail and optional foreground haze.

Do not use an arbitrary fixed hardware assumption: benchmark on project-relevant resolutions (at least 1080p and 1440p), zoom settings and representative camera motion.

## 6. Rendering and UX requirements

- Background layers must cover the full viewport during camera translation and zoom; resizing must not expose unrendered edges.
- Avoid gaps, popping or seams when the camera crosses gameplay chunk boundaries.
- Background structures should retain their pattern while the camera moves; do not use `TIME` to make the entire noise field drift by default.
- If twinkling or slow cloud animation is added, it must be subtle, optional and independent from player/camera movement.
- Distinct color/opacity settings for each layer; the ship, projectiles, enemies, pickups and UI must remain readable.
- Foreground haze is optional and intentionally above gameplay; its opacity should never obscure critical combat cues.
- Account for Godot draw order / `CanvasLayer` behavior instead of assuming one parent hierarchy guarantees all desired overlap.
- Avoid allocation-heavy per-frame C# work; camera/material parameters should update without rebuilding scenes or resources each frame.

## 7. Phased implementation tasks

### Phase A — Standalone visual proof of concept

- [ ] Create an isolated test scene with a camera and a simple spaceship marker.
- [ ] Implement one viewport-filling procedural nebula shader.
- [ ] Expose seed, scale, warp, density, gradient and opacity settings.
- [ ] Verify that translation samples a continuous field and not a screen-locked texture.
- [ ] Test camera zoom and viewport resizing.

**Exit condition:** camera movement reveals new cloud shapes continuously with no viewport edges or obvious tile repetition.

### Phase B — Five-layer parallax setup

- [ ] Create the five configurable visual layer definitions listed above.
- [ ] Set initial parallax factors `0.05`, `0.15`, `0.35`, `0.60`, `1.15`.
- [ ] Implement independent seed offsets, palettes, scales and opacities.
- [ ] Add deterministic decorative star distribution.
- [ ] Place optional foreground haze in the correct draw order.
- [ ] Confirm camera translation produces expected relative motion at each depth.

**Exit condition:** depth is clearly visible during movement and layer positions remain stable when the camera stops or revisits a location.

### Phase C — Infinite-universe correctness

- [ ] Move the camera across multiple simulated world/gameplay chunk boundaries.
- [ ] Return to previously viewed positions and verify matching visual output for the same seed/configuration.
- [ ] Test large world positions and floating-origin/rebasing scenarios.
- [ ] Document whether the implementation uses shader-only rendering or cached background tiles.
- [ ] Ensure multiplayer simulation does not depend on the background renderer.

**Exit condition:** no seams, resets, coordinate jitter or unintended changes in the sampled visual field under tested movement/origin scenarios.

### Phase D — Profile and optimize

- [ ] Measure baseline and background-enabled frame/GPU times at 1080p and 1440p.
- [ ] Profile stationary, panning and zooming cameras.
- [ ] Tune octave counts, texture fetches, transparency and draw passes.
- [ ] Implement Low/Medium/High presets.
- [ ] Only add texture baking/cache infrastructure if results justify it.

**Exit condition:** rendering satisfies the project's 60 FPS budget on chosen target hardware; record actual measurements rather than claiming generic performance.

### Phase E — Project integration

- [ ] Wrap the background implementation in a reusable scene/system interface.
- [ ] Connect to the existing camera or game presentation layer without coupling to chunk-loader internals.
- [ ] Store visual presets and seed configuration in reusable project resources or agreed configuration objects.
- [ ] Verify correct layering against real ships, weapons, UI and effects.
- [ ] Document how artists change palettes, scales, density and parallax factors.

**Exit condition:** backgrounds are reusable, adjustable and isolated from gameplay/network architecture.

## 8. Acceptance criteria

The implementation is ready to merge when all applicable conditions are demonstrated:

1. The camera can pan in any direction over a large simulated area without visible seams, repetition caused by texture tiling, or blank edges.
2. All five defined visual layers exist as configurable presets; optional haze can be toggled off.
3. Different parallax factors produce visibly different apparent motion, and the layers remain coherent when the camera reverses direction.
4. Same seed + same sample coordinate + same visual settings yield the same backdrop (allow for negligible GPU numerical differences).
5. Crossing gameplay chunk boundaries does not alter the visual field.
6. The renderer remains independent of multiplayer synchronization and gameplay chunk streaming.
7. Camera zoom, resizing and large-coordinate cases are tested and documented.
8. Background contrast does not compromise combat readability.
9. Performance numbers are recorded and a graphics-quality fallback is available.

## 9. Scope boundaries and agent instructions

**In scope:** visual prototype, deterministic procedural noise, camera/world-coordinate mapping, five-layer parallax, starfield, optional haze, benchmarking, reusable configuration and integration.

**Out of scope for initial version:** gameplay-affecting nebula effects, physical volumetric 3D rendering, network transmission of procedural textures, fully simulated galaxy generation, collision/navigation for background stars, and a complex texture-cache system before profiling shows it is needed.

Follow existing sMPGWM conventions: Godot/C#, small modular systems exposing interfaces/events where appropriate, `var` when practical, minimal comments, no decorative icons in code comments, avoid unnecessary LINQ/allocations in hot paths, and prioritize predictable efficient implementations.

**Implementation preference:** begin with a simple, measurable shader-based proof of concept. Preserve the ability to swap rendering internals later without changing camera, seed or layer configuration contracts.

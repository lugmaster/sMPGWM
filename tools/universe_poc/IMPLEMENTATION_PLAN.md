# Universe Workshop: consolidated implementation and handover plan

## 1. Status, scope and confirmed decisions

For current usage, see [README.md](README.md). For implementation details and future conversation context, see [TECHNICAL_REFERENCE.md](TECHNICAL_REFERENCE.md). This plan retains the design requirements and acceptance criteria.

This is the authoritative consolidated target specification. It replaces the earlier incremental plan, including scene/role restrictions and collection-only orb authoring.

**Implementation status (2026-11-20):** the scene/layer transition, 260-pixel editor, explicit individual orb library, strict publication validation, version-three owned collection pins, extraction, and verified individual previews are implemented. The specification below remains the target contract. Current verification evidence is recorded in `PERFORMANCE.md`; older measurements there describe earlier baselines.

The baseline already provides recipe collections, independent universe settings, two-stage deterministic selection, world-seeded rendering, verified caches/exports, arbitrary nonempty role/size combinations, and protected Default entries. Preserve these features and their regression coverage.

The user confirmed that **Load orb preset / Save orb preset use a reusable individual preset library**, so a saved orb can be used in different collections. The target has three authored libraries, but generation still takes exactly two saved inputs: an orb collection revision and a universe generation preset revision, plus the world seed.

Latest required changes:

1. Changing **PixelPlanets type** immediately updates the available layers and their defaults. No separate Apply action is needed to make the selected type and editor agree.
2. Make the **Orb preset** editor column narrower.
3. Remove the persistent **Selected preset** label/dropdown. Replace its workflow with explicit **Load orb preset** and **Save orb preset** actions.
4. An individual orb may be saved only with **at least one valid frame/color tuple**, in addition to all other validation requirements.
5. Keep every supported scene eligible for any nonempty role subset and any nonempty size subset. Keep both existing Default entries read-only.

Scope is `tools/universe_poc`. Preserve uncommitted work, saved histories, exports, Godot/C# game code, upstream scenes/shaders, licensing, geometry and localhost protections. No legacy `runs/` cleanup, gameplay changes or network-payload changes are requested.

## 2. Domain model and save boundaries

| Entity | Responsibility and publication rule |
| --- | --- |
| PixelPlanets type | Supported construction scene, such as Terran Dry or Star. Does not constrain roles or sizes. |
| Body role | Sun, Planet, Moon; stored as `suns`, `planets`, `moons`. Choose any 1..3. |
| Size-type | `ultra_large`, `large`, `medium`, `small`. Choose any 1..4. World diameters belong to universe settings. |
| Color preset | Named, immutable exact RGBA definition compatible with one scene's slots/groups. |
| Orb working draft | Isolated editable state. May be incomplete or have zero tuples. Not a published preset or generation input. |
| Saved orb preset | Reusable named recipe, stable semantic ID, immutable revision, nonempty roles/sizes and at least one valid unique tuple. Owns referenced colors and provenance. |
| Orb preset library | Independent list/load/save/revision/Save As storage for individual orbs. |
| Orb collection draft | Editable membership of pinned saved orb revisions. Editing an orb does not mutate a member snapshot in place. |
| Saved orb collection | Named immutable membership revision with owned snapshots. May lack coverage, but every newly published member must be valid and nonempty. |
| Universe generation preset | Named immutable geometry/population/diameter/orbit/placement/export settings. Contains no recipes or memberships. |
| Generation request | Exact saved collection and universe IDs/revisions, world seed and versioned policies. |

### Incomplete collection versus incomplete orb

A collection containing a valid sun-only preset may be saved despite missing planet/moon coverage. An empty collection may also be saved as work in progress. Neither can generate until all twelve cells are covered.

An orb with zero tuples cannot be published to the individual library or installed as a new/updated member of a saved collection. **Save collection must not silently save the active orb draft or bypass Save orb preset validation.** It may publish already pinned members while an unsaved orb draft exists, but must clearly state that the draft is not included.

Removing the last tuple changes only the working draft. The last saved orb revision and all collection snapshots remain intact. Save orb preset and Save orb preset as are unavailable until the draft is valid; direct backend requests fail without installing files or changing revision pointers.

If draft recovery is implemented, unfinished drafts may persist in workspace storage, explicitly labelled and excluded from saved-orb selection and generation.

## 3. Identity, palettes and tuples

A saved orb contains:

- Stable opaque `orb_preset_id`, required display name, schema version and immutable revision/content hash.
- Nonempty, duplicate-free `body_roles` and `size_types` with known values only.
- One scene type and matching validated resource path.
- Exact layer ID/boolean map, orientation, light origin, dither, palette slot/group schema and fixed 4096 source resolution.
- Versioned surface seed policy and saved seed salt. Preview seed is sample metadata, not a fixed runtime seed.
- At least one unique tuple and all exact referenced color definitions.
- Upstream scene/shader, adapter, engine and renderer compatibility identities and construction settings.
- Optional owned checksum-verified thumbnails with sample seeds/recipe metadata. Missing previews do not make a valid recipe unsavable.

A tuple contains only `frame_index` and immutable `color_preset_id`/content reference. Store **0..8**, show **Frame 1..9**, render phase **frame_index / 9**, and preserve original indices for subsets.

Colors contain name, format version, scene/slot/group compatibility and exact RGBA values including alpha. Hidden-layer colors remain present. Canonical identity uses compatible slots and exact colors, not labels. Renaming does not create a new color identity; editing colors does. Saved tuples retain their original references.

Uniqueness is `(frame_index, canonical_color_content_id)`. Palette aliases cannot duplicate sampling weight. Adding an existing tuple returns a clear duplicate result without changing count. Different frames with one color, or one frame with different colors, are valid. Different orbs may share equivalent tuples.

Allocate a new draft's semantic ID and salt before its first preview; its first save preserves that identity so saving alone cannot change the preview's surface seed. Save on a loaded writable orb retains its semantic ID and publishes a new revision. **Save orb preset as** creates a genuinely separate preset with a new semantic ID; its world surfaces may consequently differ. Revalidate or hide inherited samples after Save As rather than labelling old-ID pixels as current. **Save collection as** copies a container while preserving member IDs and pins. Load never assigns a new ID. Renames never reseed surfaces.

If an envelope revision and construction hash differ, store them in distinct explicit fields; do not overload one revision value or create a self-referential hash. Old orb/collection revisions are immutable.

Generated bodies retain semantic orb ID, pinned revision, name snapshot, tuple ID, frame index, color identity, resolved seed, source identity and image checksums. Future mechanics reference stable IDs, not names.

## 4. Eligibility, coverage and selection

Every supported scene permits all **seven nonempty role subsets** and **fifteen nonempty size subsets**, independently. Black Hole and Galaxy remain excluded from the supported scene catalogue. No scene-specific role masks belong in the new editor, APIs, validation or generation.

Sun-only, planet-only, moon-only, planet/moon, sun/planet, sun/moon and all-role presets are valid, including for all four sizes. Reject empty, duplicate or unknown eligibility values. Scene changes preserve eligibility.

Eligibility applies once to the entire orb and all its tuples. Roles `{planets, moons}` and sizes `{large, small}` cover their four Cartesian-product cells. Per-role size exceptions require separate presets.

Generation readiness requires every cell of the **3-role by 4-size matrix** to have a valid nonempty member, even when universe settings disable populations. Individual orbs need not cover all cells. Malformed recipes, unknown colors, unsupported scenes and invalid layers cannot count toward coverage or be silently skipped.

For each body:

```text
eligible = saved collection members containing requested role AND requested size
sort eligible by stable orb_preset_id
orb = uniform seeded choice(eligible)
tuple = uniform seeded choice(sorted unique tuples of orb)
```

Choose with replacement. Do not flatten tuples across orbs, select a scene first, or weight by tuple/role/size counts or duplicate memberships. A collection cannot contain duplicate semantic IDs, including two revisions of the same orb. Three eligible orbs with 1, 2 and 9 tuples each receive first-stage probability 1/3.

Use separate versioned deterministic streams for orb and tuple selection, keyed by world seed, stable layout index and stable body ID; tuple selection also includes orb ID. Names, editor/directory order, timestamps, Python `hash()`, cache state and full run-manifest hashes must not seed these choices.

## 5. Immediate scene/layer synchronization

### Observed baseline problem

The dropdown changes the visible selection, while `scene()` and layer controls still follow `orb.scene_type`. That field changes only in the separate **Apply type and clear tuples** handler. The editor can show a new type with the previous scene's layers. Replace this two-step state model.

### Required transition on PixelPlanets type change

Treat a committed dropdown change as one editor transition:

1. Resolve the chosen scene from the validated catalogue; update draft scene ID and resource path.
2. Immediately replace layer controls and the layer map with exactly that scene's IDs and upstream default-enabled booleans. Do not retain old keys, even if scenes share similar names.
3. Rebuild compatible palette slots/groups and the color chooser. Initialize an appropriate palette for the new scene; never reinterpret old slot positions.
4. Clear the active draft's old scene-dependent tuples and candidate selection. Show an explicit scene-change/reset notice requiring new tuple review. Keep saved revisions intact and retain the pre-switch draft for Undo switch or equivalent recovery, so the reset is not silent data loss.
5. Invalidate previews. Disable tuple acceptance and orb publication until valid new tuples exist. Do not auto-render on type changes.
6. Preserve semantic ID, name, roles, sizes and seed salt. Preserve finite generic rotation/light/dither values supported by the adapter. Type changes must not reset or restrict eligibility.

Remove **Apply type and clear tuples** as a prerequisite. Never show a selected type with another type's layer controls. Selecting the already active type is a no-op and must not erase custom layers or tuples.

Type change and **Load orb preset** are distinct operations. Loading restores the saved scene and exact layer booleans/colors/settings, not upstream defaults. Use shared validated scene binding with explicit reset-versus-restore semantics; generic form synchronization must not overwrite loaded state.

Preview jobs carry an editor/draft generation token and exact recipe/color/seed/provenance snapshot. Switching scene, loading another orb or creating a draft invalidates the previous token. Cancel obsolete rendering where practical; regardless of timing, an old result must not repopulate current frames or become acceptable. Test rapid A-to-B-to-A changes. Backend tuple acceptance must still reject mismatched construction, palette, seed or provenance.

## 6. Narrow editor and explicit orb load/save

Remove the **Selected preset** label and persistent `#orb-select` dropdown. Do not replace it with another always-visible selector that automatically loads on selection. Keep collection/universe selectors elsewhere.

The compact editor provides:

| Action | Behavior |
| --- | --- |
| New orb preset | Open an isolated draft with its own semantic ID and salt; do not append an empty member to a collection. |
| Load orb preset | Open a chooser of saved individual presets and explicit revisions. Confirming Load restores an exact working copy. Selecting a row alone does not discard the draft. |
| Save orb preset | Validate and publish only the active orb, preserving its draft/loaded semantic ID and producing an immutable revision. Return/display the saved ID/revision and clear only the orb dirty state. |
| Save orb preset as | Publish a validated copy under a new identity/name, without altering the source or collections. |

Keep name, roles/sizes, type/layers, palette, construction and preview controls, plus candidate and tuple inspection. Show the current name and saved/unsaved status without a Selected preset dropdown. The load chooser may be a dialog or expandable browser; support keyboard use, escape/cancel and focus return.

Replacing a dirty draft requires an explicit discard decision or recoverable preservation. Cancelled loads leave it unchanged. Loading does not render, add membership or save. Missing/deleted/corrupt revisions produce an error, never substitution.

**Save eligibility:** nonblank name, 1..3 known unique roles, 1..4 known unique sizes, valid construction/provenance, compatible referenced colors and at least one valid unique tuple. Nine generated but unaccepted candidate frames do not satisfy this requirement. Enforce independently in UI and backend for Save and Save As. Explain disabled states, especially “Add at least one frame/color tuple before saving.”

**Width target (handover design choice):** reduce the current desktop 260–320 px column to a 240–260 px border-box column, targeting 260 px at a 1440 px viewport. Give recovered width to frames/tuples. Use compact spacing and wrapping, not tiny text or clipped controls. Retain full-width single-column mobile layout and no page-level horizontal overflow at 390 px. Breakpoints may adapt to content, but desktop screenshots must show a narrower editor.

## 7. Connecting saved orbs to collections

Provide explicit member actions outside the compact orb editor:

- Add a saved individual orb revision to the collection draft.
- Load/edit a member's pinned snapshot, including when a portable collection's original library entry is unavailable.
- Replace a member with an explicitly chosen saved revision of the same semantic ID.
- Remove a member from the draft; this does not delete the reusable orb.

Saving an orb does not add it to a collection, update pins, publish a collection or change universe settings. A newer revision may be indicated, but adopting it is explicit. Adding an existing ID/revision cannot duplicate membership; a different revision of an existing ID requires explicit replacement.

Collection save publishes only reviewed member pins and copies complete recipes, exact referenced colors, attribution and optional matching previews. The collection remains usable without the individual library, another collection, drafts or caches. Unsaved orb edits never enter saved collections or generation jobs.

Missing coverage is allowed on collection save when members are valid. An invalid or zero-tuple new/updated member fails atomically, preserving the previous pointer and membership.

## 8. Storage, protected defaults and migration

Target structure, retaining the current `preset.json` header convention:

```text
tools/universe_poc/
  orb_presets/<orb-id>/
    preset.json
    revisions/<revision-id>.json     # complete individual orb + exact colors
    previews/                       # optional owned samples and checksums
    attribution/LICENSE.PixelPlanets
  orb_collections/<collection-id>/
    preset.json
    revisions/<revision-id>.json     # member pins + self-contained snapshots
    previews/
    attribution/LICENSE.PixelPlanets
  universe_presets/<preset-id>/
    preset.json
    revisions/<revision-id>.json     # geometry/settings only
  defaults/                         # bundled definitions, samples, attribution
  workspace/                        # isolated incomplete drafts, renderer copies
  cache/{orb_sources,orb_derivatives}/
  exports/<short-run-id>/
    inputs.json
    manifest.json
    recipes.json
    assets/
    overview.png
    orb_catalogue.png
    layouts/layout_01/{layout.json,map.png,screen.png}
  diagnostics/{collection_jobs,universe_jobs}/
```

Use safe opaque IDs, canonical JSON, immutable revisions, checksums and atomic pointer publication. Give individual orbs a distinct manifest kind. Explicitly version any changed collection contract; do not reinterpret or rewrite historical manifests. Pins identify exact individual revisions; snapshots allow independent generation.

Both existing **Default** collection and **Default** universe entries remain protected by stable identity in storage, APIs and UI. Saving, renaming, copying over or changing their preview data is forbidden. Their name is reserved ignoring case/outer whitespace. Startup installs absent defaults only and preserves existing data. User copies require new container IDs and different names.

Default currently contains **Default Sun** (Star, suns, all sizes) and **Desert** (Terran Dry, planets/moons, all sizes), each with frames 1, 4 and 7. Keep actual upstream palettes and verified samples; do not describe the red/purple dry-terran palette as a newly authored sand palette. Loading these snapshots for individual customization must not indirectly modify Default collection pins. An independently saved orb's later changes never update Default automatically.

Migration requirements:

1. Continue reading version-two snapshots without the new library. Offer explicit extraction/import of valid members into the library, preserving semantic identity and salt without changing the source collection/export.
2. Detect identical IDs across collections. Reuse identical imported revisions; present differing constructions as distinct revisions for explicit selection. Never silently overwrite the library's current revision.
3. Historical zero-tuple members remain available for recovery as drafts. They cannot enter the new library or new saved membership until valid. Do not delete or silently remove them from historical records.
4. Keep explicit format-one conversion. Group compatible constructions conservatively, convert frame numbers to indices, canonicalize colors/tuples and require reviewed names/salts when old seeds differ. Do not silently union eligibility or promise preservation of old pixels.
5. Extraction is not required to view exports or generate from a valid self-contained collection.

Engine/PixelPlanets paths, timeouts and service settings remain local application configuration. Universe presets hold geometry/export settings only. World seed is a run input.

## 9. Deterministic rendering and export contract to preserve

World seed affects both procedural surfaces and selection. One surface seed is shared by each semantic orb throughout a world, across its frames/colors, roles/sizes and layouts. There is no additional per-body surface-variation draw.

Preserve `orb_model.py`'s versioned contract: canonical JSON arrays encoded as UTF-8 (sorted object keys, compact separators, nonfinite values rejected), SHA-256, `shared-preset-sha256-v1`, and surface mapping `digest % (2**31 - 1) + 1`. The surface digest inputs are the policy version, world seed, semantic orb ID and salt. Bounded choices use a versioned SHA-256 counter stream with rejection sampling. Algorithm changes require a new version.

Names, eligibility ordering and tuple ordering do not reseed surfaces or independent geometry. More layouts preserve earlier layout seeds, body IDs and selections. A new world seed changes inputs; it need not change every choice/pixel for every possible pair of seeds.

Preview and runtime share the same resolver. Preview shows nine phases for a named color and explicit Preview world seed. Tuples remain recipes, not frozen images. Accept only current construction/color/seed/provenance frames. Retain actual sample checksums/seeds through save/load/copy when available; hide stale thumbnails rather than representing them as current.

Resolve layouts and choices first, then prepare only distinct selected tuples. Capture 4096-square RGBA sources. Derive outputs directly from originals:

```text
final_pixels = round(4096 * selected_body_world_diameter / largest_sun_world_diameter)
```

Diameter changes create derivatives without changing orb/collection revisions or recapturing matching sources. Preserve alpha, layers, palette values and light-orientation correction.

Source cache identity includes resolved scene/settings/layers/colors, phase, surface seed, resolution and renderer/upstream/engine fingerprints. Derivative identity includes source checksum, dimensions and resize implementation. Verify files/provenance before reuse. Cache availability cannot affect selection.

Missing renders require compatible local dependencies; validate all required missing sources before unavailable capture work. Verified exact caches can be used without the renderer. Serialize GPU work, reuse cleared viewport behavior, process sources with bounded memory and retain bounded map sprite caches. Cancel the actual renderer process; never publish partial worlds as complete.

Record both input IDs/revisions/names, seed policy, generator version, renderer/engine/upstream fingerprints, actual GPU/driver provenance, image/resize/font dependencies, selected recipes/seeds and output checksums. Bit-identical GPU rerenders require a verified compatible environment. Completed exports own actual images and remain viewable without Godot. Use short run hashes with full-hash collision checks and atomic completion publication.

Progress distinguishes validation, layout/selection, sources, derivatives and maps. Diagnostics separate captures, cache hits, preparation/layout/map times, retries and process/renderer memory.

## 10. Universe settings and run workflow to preserve

Universe settings retain dimensions, populations, body diameters, orbits, placement budgets, layout count and export controls, without recipes or collection membership.

Default geometry remains 192,000 x 108,000 world units, 1 ultra-large, 3 large, 6 medium and 12 small systems, 3,500 internal gap and 8,000 inter-cluster gap, plus existing orbital/body dimensions and tested budgets. Keep one shuffled big-star anchor per quadrant, real-envelope clearance, boundaries, exact populations and local connectivity. No center-anchored ultra-large system, factions or mandatory travel lanes.

The run form keeps exactly two named selectors: **Orb preset collection** and **Universe generation preset**, initially resolving protected Default identities, plus **World seed**. The individual library adds no third run selector.

Show exact revisions, coverage and dependency readiness. Enable generation only for a saved valid pair and revalidate on the backend. Pin submitted revisions at admission. If the CLI permits omitted revisions, resolve once and return that pair before work. Missing/deleted selections require refresh/reselection, never substitution. Later saves and unsaved edits cannot affect jobs.

Retain keyboard access, responsive layouts, lazy thumbnails, progress/cancellation and hover/focus help with units/defaults/limits. Help must not shift controls during clicks. Preserve localhost host/origin checks, bounded JSON requests, safe paths and manifest-owned verified image serving. Serve any new browser modules through explicit static routes.

## 11. Implementation map and sequence for the next agent

| Area | Remaining work for this handover |
| --- | --- |
| `web/app.js`, `web/index.html` | Remove Selected preset and Apply dependency; atomic scene transitions; isolated drafts; load chooser, individual save/save-as, explicit membership updates and separate dirty states. |
| `web/styles.css`, `web/builder_help.js` | Narrow desktop editor; usable wrapping/accessibility; save prerequisite and publication guidance; retain mobile layout/stable help. |
| `orb_model.py` | Strict nonempty published-orb validation, separate draft/recovery validation; preserve eligibility, tuple identities, hashes and revisions. |
| `recipe_store.py`, `recipe_service.py` | Individual manifest kind and palette ownership; list/load/save/copy revisions; pin/copy members; preserve defaults, previews and atomic writes. |
| `serve.py` | Individual list/load/save APIs, explicit saved-member add/replace paths, owned orb preview routes. Suggested new route family: `/api/recipes/orb/*`. Preserve security/error boundaries. |
| `recipe_renderer.py`, `collection_renderer.py` | Preserve shared resolution/caches; prevent obsolete jobs crossing scene/load transitions. |
| `recipe_generate.py` | Consume collection-owned pins/snapshots without live-library lookup; adapt only for changed schema. Preserve geometry and sampling. |
| `convert_legacy.py` | Explicit extraction into the library without rewriting history; retain conservative format-one conversion. |
| Tests/docs | Replace Apply/Selected-preset browser assumptions; test individual publication and save boundaries; distinguish verification evidence from targets. |

Suggested order:

1. Define individual manifest, revision and member-pin contracts, draft/publication boundaries and backward-readable collection handling.
2. Implement storage/APIs and atomic save/load/Save As; test empty-tuple/protected-ID failures before UI glue.
3. Implement isolated drafts, immediate scene/layer/palette synchronization and stale-job rejection.
4. Build the compact editor/load chooser, then explicit member add/replace and collection save.
5. Implement/review extraction of valid historical orbs and recovery of incomplete drafts.
6. Verify the criteria below and update usage/evidence documentation. Do not declare new work complete from older passing suites.

## 12. Acceptance criteria and verification

### Editor behavior

- Switch between different layer schemas (for example Star, Terran Dry and Gas Giant 2). Without an extra click, controls, draft keys, layer defaults and palette groups match the selected scene.
- No Apply-type step is needed. Same-type selection preserves custom state. Scene changes preserve ID/name/salt/roles/sizes and supported generic controls, clear old tuples, explain the reset and permit prior-draft recovery.
- Load an orb with non-default layers and exact alpha. Values survive save/load/reload without resetting to upstream defaults.
- Delayed previews from prior scenes, prior loaded orbs or A-to-B-to-A transitions never replace current frames or become acceptable, even when cancellation loses a race.
- Selected preset is absent. Explicit Load chooses saved names/revisions and handles dirty drafts, cancellation and failed loads safely.
- Desktop editor meets the narrower 240–260 px target with usable controls and more frame/tuple space. Verify desktop and 390 px mobile, keyboard navigation, focus and help.

### Individual save and collection boundaries

- New drafts, generated-but-unaccepted candidates, zero tuples after deletion, empty roles/sizes, invalid layers/colors and duplicate tuples cannot publish an orb. UI explains; API rejects without partial revision files or pointer changes.
- Exactly one valid tuple is sufficient when other fields are valid. Save/load preserves identity, palette alpha, layers, original frame index and sample provenance. Save As creates a separate editable orb and leaves its source unchanged.
- Save one orb, add that revision to two collections, then publish a newer orb revision. Both existing pins and generated selections stay unchanged until explicitly replaced/resaved.
- A collection remains portable and usable from owned snapshots when the library is unavailable. Duplicate ID membership is rejected, without tuple-count weighting.
- Save collection cannot publish an empty active draft or invalid supplied member. Missing-coverage collections with valid members can save but cannot generate. Removing membership does not delete the orb.
- Both protected Defaults remain unchanged through save/rename/copy-over/extraction/preview paths. Reserved-name aliases fail; independent named copies remain editable.
- Import preserves semantic IDs/salts and historical collection bytes. Conflicting extracted revisions require explicit selection; zero-tuple history remains recoverable only as drafts.

### Preserved behavior

- All 10 supported scenes accept all 7 role subsets and all 15 size subsets. Include sun-only/all-sizes, planet/moon, planet-only, moon-only and sun/planet, plus empty/unknown/duplicate rejection.
- Full 12-cell collection coverage stays independent of population settings. Malformed members cannot count or be silently skipped.
- Two-stage uniform choices, order/rename invariance, shared per-orb surfaces, changed seeds and stability of earlier layouts remain tested.
- Cold runs capture selected distinct sources only; warm runs verify/reuse them; different diameters reuse originals; new seeds change surface inputs. Preserve cancellation, corrupt-cache rejection, portability and provenance.
- Quadrant/orbit/population/gap/connectivity/boundary/locality/attribution regressions pass. No upstream shader or game-code changes.

Use focused domain/storage/API tests and an isolated real-browser authoring-to-export run. Exercise at least one real layer-changing preview and saved-layer restore with the configured renderer. Record actual resolution, timings and screenshots; reduced-resolution exports must not be claimed as full default workload verification.

Deliverable: a corrected narrow editor with explicit reusable-orb load/save, no publication of empty orbs, portable collections pinning saved revisions, and the deterministic two-input universe pipeline preserved.

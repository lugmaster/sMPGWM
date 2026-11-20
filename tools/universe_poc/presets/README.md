# Curated universe presets

Create collections in **Preset builder**. Choose a body role and allowed type,
edit its actual palette slots and layer checkboxes, and capture nine phases of one seeded appearance.
Select the frames and sizes you want before adding them. Capturing a batch does
not accept its images. Changing recipe controls requires another capture; changing
size selection reuses the existing originals. Identical recipes can reuse verified
candidate pixels from the disposable cache.

Save a named preset, then choose a saved revision in **Universe generator**.
Generation uses only accepted images and never launches Godot. Empty required
role/size pools appear in readiness checks. You may save an incomplete collection
and finish it later. If body diameters change, rebuild derivatives before saving:
this reads retained originals without a GPU capture.

## Format 1

Each preset lives in a directory named by a server-owned 32-character hexadecimal
ID. Its `preset.json` stores `format_version`, `id`, human-readable `name`, and
`current_revision`. Display names never become filesystem paths.

`revisions/<sha256>.json` is an immutable canonical JSON manifest containing:

- `format_version`: currently `1`.
- `settings`: the complete settings snapshot.
- `entries`: accepted assets sorted by stable identity, without duplicate weights.
- `files`: preset-relative paths and full SHA-256 checksums for every referenced
  PNG, recipe, derivative metadata file, and attribution file.

An entry records `asset_id`, `source_id`, plural `role`, `size_category`, `type`,
`display_name`, `diameter_world`, `dimensions`, `sprite`, `thumbnail`, `source`,
`sha256`, `source_sha256`, `recipe`, and `resize`. Source recipes retain exact
RGBA palette strings, editable slot mapping, independent seed, original frame
number, normalized phase, base orientation, lighting, dithering, source resolution,
compatible roles, engine version, and upstream/adapter fingerprints. Derivative
identity includes the source identity, role, size, world diameter, pixel dimensions,
and Pillow resize recipe/version.

`recipe.layers` maps the selected type's layer names to boolean visibility. The
checkboxes match PixelPlanets' layer options and start from scene defaults. They
remain fixed throughout a nine-frame batch and participate in cache/source
identities. Old recipes without this field use upstream visibility defaults when
reopened; saved pixels and revisions are never rewritten. Use **Use recipe** on
an accepted entry to restore its palette and layer controls for a new capture.

Originals and recipes live under `sources/<type>/<source-id>/`. Derivatives live
under `collections/<role>/<size>/<type>/<asset-id>/` with `sprite.png`,
`thumbnail.png`, and `asset.json`. Attribution lives in
`attribution/LICENSE.PixelPlanets`. All original images are 4096 square; the final
largest sun remains 4096 square, and each smaller image is resized directly from
its original with LANCZOS. Thumbnails are separate browser images.

Copy the entire preset directory to back it up or share it. It is independent of
workspace drafts, candidate caches, PixelPlanets source, and old exports. Save As
creates another independent preset. Removing an entry in a draft never deletes
images required by a historical revision. No automatic asset garbage collection
is performed. Curated preset directories are intentionally eligible for version
control; inspect binary size and the repository's asset policy before committing.

Files are installed immutably and verified before the revision is published. The
current-revision pointer is replaced atomically after publication. Missing files,
changed checksums, stale dimensions, and incompatible format versions produce
errors rather than replacement renders. The legacy scalar JSON preset format is
incompatible and is not migrated automatically.

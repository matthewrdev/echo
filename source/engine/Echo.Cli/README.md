# Echo CLI reference

Use the executable path because shells usually provide a built-in `echo`.

```bash
ECHO_CLI=/Applications/Echo.app/Contents/MacOS/echo
# From a source checkout, use ECHO_CLI=./scripts/echo
"$ECHO_CLI" --help
"$ECHO_CLI" images import --help
"$ECHO_CLI" runtime-info
```

Project commands accept both `--project PATH images list` and `project PATH images list`. Give each flag and value as a separate argument when calling from Python or Node. Keep stdout and stderr separate. On Mac, Echo Host queues reconstructions across projects. Inside a project, pass the run ID to queries and exports so a newer run cannot change the selection.

## Command index

- [Projects and storage](#projects-and-storage) — `project`, `project-catalog`, `storage`
- [Photos and capture](#photos-and-capture) — `images`, `sets`, `mobile`, `drone`, `field`
- [Settings and input selection](#settings-and-input-selection) — `config`, `gps-polygons`, `hints`, `artifact-preview`, `preflight`
- [Processing and recovery](#processing-and-recovery) — `pipeline`, `run`
- [Runtime and job queue](#runtime-and-job-queue) — `doctor`, `runtime-info`, `host`, `jobs`, `monitor`
- [Inspection and measurements](#inspection-and-measurements) — `inspect`, `geo`, `quality-report`, `depth-range`, `measure`, `geo-probe`, `point-photos`, `project-image-geometry`, `trace`
- [Previews and rendering](#previews-and-rendering) — `preview`, `render`
- [Exports and terrain](#exports-and-terrain) — `export`, `export-gis`, `export-map`, `merge-maps`, `stitch-terrain`
- [Standalone models](#standalone-models) — `inspect-glb`, `compare-glb`, `combine-glb`, `compress-glb`, `decode-glb`, `triangles-glb`, `default-camera`, `remesh`, `survey`

Prefix each form with `"$ECHO_CLI"`. Replace uppercase placeholders, omit square brackets around optional arguments and choose one alternative separated by `|`. Supply each option once, with a space before its value. Use `-p` for `--project` and `-h` for `--help`.

For scripting, see [output and run control](#output-and-run-control). For worked examples, see [reproducible runs](#reproducible-runs), [remeshing](#remesh-a-standalone-glb) and [drone mapping](#drone-mapping).

### Projects and storage

- `project init PATH [--name NAME]` — Create an Echo project.
- `--project PATH project info` — Read the project and its current revision.
- `--project PATH project rename --name NAME [--rename-folder]` — Change the project display name and optionally rename its folder in place.
- `--project PATH project delete --confirm PROJECT_ID` — Delete the project after confirming its ID.
- `--project PATH project archive --name NAME [--run RUN_ID]` — Copy originals, settings, exports and their dependencies into a sibling project. The source is unchanged.
- `--project PATH project clone --name NAME [--artifacts PATH,PATH]` — Copy photos and settings into a new sibling project, including selected artifacts and their dependencies.

- `--project PATH project-catalog list` — List named artefacts, geographic polygons, terrain layers and DEM sources. All artefacts share the project's top-level images and image sets.
- `--project PATH project-catalog import FILE` — Replace the catalogue from JSON.

Import replaces the catalogue. Keep the `default` artefact. Use `project-catalog import --help` for the JSON fields and filter rules.

Define each boundary once in `geoPolygons`. Set `usesClipFilters` to `true` on the artefact to leave its output unrestricted until a clipping filter is enabled. Each filter references the shared IDs in `polygonIds`.

- `kind: "geographic"` selects input cameras by `cameraLocation` or `frustumIntersection`.
- `kind: "clip"` uses `polygonMode: "include"` to keep the union of selected areas or `"exclude"` to cut areas out. Exclusions take precedence where areas overlap. A single ID cannot be both kept and cut out. Clipping affects fusion and meshing without changing camera selection.

Any clip filter supersedes legacy crops, even when disabled. Without clip filters or `usesClipFilters`, legacy `geoPolygonIds` still selects all named polygons when omitted. Importing `gps-polygons` replaces the default artefact’s clipping filters with the imported crops.

- `--project PATH storage list` — List saved processing artifacts.
- `--project PATH storage plan [--artifact artifacts/STAGE/KEY | --unused [--keep-runs IDS]]` — Preview a deletion and obtain its confirmation token.
- `--project PATH storage delete --confirm TOKEN [--artifact artifacts/STAGE/KEY | --unused [--keep-runs IDS]]` — Apply the matching deletion plan. Separate retained run IDs with commas.

Review `storage plan` first. Repeat the same selection with its token to delete. For project or photo deletion, get the project ID from `project info`.

### Photos and capture

- `--project PATH images import DIRECTORY [--set NAME] [--limit N] [--events ndjson|none]` — Import supported photos and retain their original metadata.
- `--project PATH images import --manifest FILE [--events ndjson|none]` — Import an explicit JSON list of photo paths and set names.
- `--project PATH images derive-iphone-poses` — Derive camera pose hints from supported iPhone photos.
- `--project PATH images deduplicate [--settings FILE] [--apply --revision N]` — Preview trimming. Add `--apply --revision N` to discard the selected photos.
- `--project PATH images list [--set NAME] [--query TEXT]` — List photos with optional set and text filters.
- `--project PATH images restore IMAGE_ID` — Restore a discarded photo.
- `--project PATH images delete IMAGE_ID [IMAGE_ID ...] --confirm PROJECT_ID` — Delete photos after confirming the project ID.
- `--project PATH images enable IMAGE_ID [IMAGE_ID ...] --value true|false` — Select which photos can be used for processing.
- `--project PATH images metadata IMAGE_ID` — Read a photo’s original metadata tags.
- `--project PATH images payload IMAGE_ID GROUP:TAG` — Read the original binary value of a metadata tag.

- `--project PATH sets list` — List image sets.
- `--project PATH sets assign IMAGE_ID --set NAME` — Assign a photo to an image set.
- `--project PATH sets rename OLD_NAME --name NEW_NAME` — Rename an image set and preserve its photo membership and artefact filters.
- `--project PATH sets remove NAME` — Remove an image set, keeping photos and saved runs. Filters retain the name and no longer match that set.

- `--project PATH mobile receive [--stdio] [--events ndjson]` — Receive photos from Echo iOS into this project over paired HTTPS. Prints a temporary pairing record. Stop with Ctrl-C. `--stdio` also stops when stdin closes or receives a line.

- `drone scan --source CARD_ROOT` — Scan a drone card or copied card directory on macOS. Return site groups with photo import manifests.

- `field check PHOTOS_DIRECTORY [REVIEW_JSON]` — Review capture quality and suggested viewpoints.
- `field video MOVIE OUTPUT_DIRECTORY` — Extract sharp, distinct frames for import.
- `field scan FILE.echoscan OUTPUT_DIRECTORY` — Export a saved LiDAR mesh, photos and camera metadata.
- `field path CAPTURE_DIRECTORY` — Read the recorded camera path.
- `field notes CAPTURE_DIRECTORY` — List capture notes.
- `field note CAPTURE_DIRECTORY TEXT [PHOTO]` — Append a field note.

### Settings and input selection

- `--project PATH config show` — Read the project settings.
- `--project PATH config import FILE` — Replace project settings with validated JSON from a file.
- `--project PATH config reset` — Restore new-project processing defaults and clear every artefact's settings override.

- `--project PATH gps-polygons list` — List the default artefact's effective output clips.
- `--project PATH gps-polygons import FILE` — Update shared geographic polygons by ID and replace the default artefact’s clipping filters with a JSON array of objects with id, mode (include or exclude) and vertices (latitude and longitude in degrees). Use `[]` to clear clipping while retaining the shared polygons.

- `--project PATH hints list` — List saved reconstruction hints.
- `--project PATH hints import FILE` — Add hints from a JSON file.
- `--project PATH hints camera IMAGE_ID [--lat N --lon N --alt N --alt-datum TEXT] [--yaw N --pitch N --roll N] [--uncertainty N --vertical-uncertainty N]` — Add a camera position or attitude hint.
- `--project PATH hints overlap IMAGE_ID OTHER_ID` — Tell image matching that two photos overlap.
- `--project PATH hints tie IMAGE_ID OTHER_ID --ax X --ay Y --bx X --by Y` — Identify the same point in two photos.
- `--project PATH hints disable HINT_ID` — Disable a saved hint.

- `--project PATH artifact-preview --artifact ID [--source DEM_ID]` — Preview enabled inputs and filter counts for a new run, or read a DEM grid over the artefact.

- `--project PATH preflight objects --image-id ID [--run RUN_ID]` — Return a single-photo mask using cached ADE20K weights. Labels are base64 row-major bytes, 0 background, 1 people, 2 vehicles. Supply a run for editable sparse-point exclusions.
- `--project PATH preflight vegetation [--run RUN_ID]` — Suggest up to 16 editable vegetation exclusion boxes from a saved run’s cloud labels. Review before adding to exclusionRegions.
- `--project PATH preflight [--artifact ID]` — Check selected photographs and resource budgets. Estimate full export time from matching complete traces and explain the latest failure.

### Processing and recovery

- `--project PATH pipeline plan [--target STAGE]` — Show which stages are needed for a target.
- `--project PATH pipeline reset --from STAGE` — Invalidate saved processing work starting at the given stage.

Planning defaults to `export`. Starting a run defaults to `alignment`. Choose a target from `features`, `matching`, `alignment`, `depth`, `cloud`, `fusion`, `mesh`, `texture` or `export`.

- `--project PATH run start [--target STAGE] [--settings FILE] [--artifact ID] [--alpha-scene-graph] [--events human|ndjson|none] [--json] [--headless] [--outputs full|stages|final] [--trace summary|detailed] [--colour-tuning on|off|0..1] [--edge-softening on|off|0..16] [--lens-flare-correction on|off] [--subject-distance auto|off|METRES] [--boundary-trim off|conservative|aggressive|subject|subject-and-surroundings] [--packing-ratio auto|1:1|1:2|1:4] [--reuse-islands on|off] [--reuse-colour-tolerance 0..32] [--reuse-variation-tolerance 0..64]` — Start a reconstruction with optional settings overrides.
- `--project PATH run resume RUN_ID [--events human|ndjson|none] [--json] [--headless] [--outputs full|stages|final] [--trace summary|detailed]` — Continue from checkpoints using the original inputs.
- `--project PATH run list` — List saved runs.
- `--project PATH run status [RUN_ID] [--events human] [--json]` — Read the run status. The default is latest.
- `--project PATH run cancel [RUN_ID]` — Request cancellation. The default is latest.
- `--project PATH run events [RUN_ID] [--events human] [--json]` — Read saved run events. The default is latest.

Use `--artifact ID` to select a named artefact. Scene graph runs require `--alpha-scene-graph`. To reject an unexpected project or revision, add `--project-id ID` and `--revision N` to `run start`. Status, cancellation and event queries default to the latest run.

| Run option | Effect |
| --- | --- |
| `--outputs` | `full` includes live previews, `stages` publishes completed stages and `final` publishes them together at completion. Omit to use the project preference. All modes keep checkpoints. |
| `--headless` | Suppress live previews. |
| `--trace` | `summary` aggregates batch timings by default. Use `detailed` for individual spans and overlap measurements. |
| `--colour-tuning`, `--edge-softening` | Defaults are 0.5 and 4 pixels respectively. |
| `--packing-ratio` | Automatic packing uses a grid up to 2048 pixels. Explicit ratios set grid resolution relative to the atlas. |
| `--reuse-islands` | Off for new projects. Colour and variation tolerances default to 3 and 6 RGB levels. |

### Runtime and job queue

- `doctor` — Check processing dependencies and capabilities.

- `runtime-info` — Read runtime, system and build information.

- `host start` — Start the local host.
- `host serve` — Run the host in the foreground.
- `host status` — Check host state.
- `host pause` — Hold queued jobs while the active worker continues.
- `host resume` — Release the queue.
- `host stop` — Stop the host when the queue is empty.

- `jobs submit --project PATH [--follow] [--run RUN_ID] [run start options]` — Queue an isolated worker. Follow streams NDJSON.
- `jobs preview ID` — Sample up to 4096 points from the latest committed 3D stage of an active job.
- `jobs list` — Show the durable job registry.
- `jobs watch` — Stream registry changes.
- `jobs inspect ID` — Read job details.
- `jobs follow ID` — Replay and stream job events as NDJSON.
- `jobs pause ID` — Suspend the worker in memory.
- `jobs resume ID` — Continue a paused job.
- `jobs cancel ID` — Request cancellation.

Supply `--job-id UUID` on submission to choose a job ID. Use a job UUID for queue controls and a run ID for saved results. See [Local processing on Mac](#local-processing-on-mac) for queue behavior.

- `monitor settings [SETTING on|off]` — Read or change a [menu bar preference](#menu-bar-preferences).

### Inspection and measurements

- `--project PATH inspect [--run RUN_ID] [--summary] [--known-project TOKEN] [--known-snapshot TOKEN]` — Inspect project reconstruction and georeference data.

- `--project PATH geo [--run RUN_ID] [--summary]` — Alias for inspect.

- `--project PATH quality-report [--run RUN_ID]` — Read quality statistics for one saved reconstruction.

- `--project PATH depth-range [--run RUN_ID] [--settings FILE]` — Estimate per-photo depth search bounds from a saved alignment without processing images or changing the project.

- `--project PATH measure volume [--run RUN_ID] [--surface model|hull]` — Measure a closed model or its inferred hull. Open or inconsistent meshes have no volume.

- `--project PATH geo-probe --lat DEGREES --lon DEGREES [--alt METRES] [--accuracy METRES] [--run RUN_ID]` — Test a GPS coordinate against the saved model on macOS. Omit altitude to query the topmost surface intersection.

- `--project PATH point-photos --x X --y Y --z Z [--tolerance DISTANCE] [--run RUN_ID]` — Find calibrated source pixels and distances to the first mesh hit. A tolerance filters occluded or missed points.

- `--project PATH project-image-geometry (--image FILE | --image-id ID) --geometry FILE.json --output NEW_FILE.json [--run RUN_ID] [--sample-step PIXELS] [--max-jump MODEL_UNITS] [--reference-image-ids ID,ID] [--focal-pixels PIXELS] [--review-image-ids ID,ID]` — Project image-space points, polylines and polygon outlines onto a saved mesh. External images can use overlapping capture matches or controlPoints in the geometry file.

- `--project PATH trace list [--all] [--run RUN_ID]` — List performance trace attempts.
- `--project PATH trace show ATTEMPT_ID [--run RUN_ID] [--summary]` — Read a performance trace or its summary.
- `--project PATH trace export ATTEMPT_ID --output NEW_FILE [--format html|json] [--run RUN_ID]` — Write a performance trace to a new file.

### Previews and rendering

- `--project PATH preview cameras STAGE [--run RUN_ID] [--camera IMAGE_ID]` — List stage photos, saved poses and match pairs. Save a calibration object as JSON for `--camera-file`.
- `--project PATH preview features IMAGE_ID --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS]` — Draw point, line and junction features over the source photograph.
- `--project PATH preview matching IMAGE_ID IMAGE_ID --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--limit 250]` — Draw point and line correspondences across two photographs. The order controls the left and right panels.
- `--project PATH preview alignment --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--view front|back|left|right|top|oblique --cameras all|none|ID,ID | --camera IMAGE_ID]` — Draw sampled sparse points with camera frustums, or render from an aligned photo's pose.
- `--project PATH preview depth IMAGE_ID --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--mode depth|confidence]` — Colour a saved per-photo depth or confidence map. Dark pixels mark missing depth. Default mode is depth.
- `--project PATH preview cloud --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--view front|back|left|right|top|oblique --cameras all|none|ID,ID | --camera IMAGE_ID]` — Draw sampled dense points, optionally with camera frustums, or render from an aligned photo's pose.
- `--project PATH preview fusion --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--view x|y|z --slice VOXEL_INDEX | --camera IMAGE_ID]` — Draw a signed-distance slice or project sampled near-surface voxels from an aligned photo's pose.
- `--project PATH preview mesh --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--view front|back|left|right|top|oblique | --camera IMAGE_ID | --camera-file POSE.json] [--mode solid|wireframe|normals]` — Render the completed untextured mesh using macOS and Metal. Defaults to an oblique solid view.
- `--project PATH preview texture --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--view front|back|left|right|top|oblique | --camera IMAGE_ID | --camera-file POSE.json] [--mode textured|solid|wireframe|normals|density] [--density-scale absolute|auto] [--density-unit m|cm|cm2|unit]` — Render the textured surface using macOS and Metal.
- `--project PATH preview export --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--view front|back|left|right|top|oblique | --camera IMAGE_ID | --camera-file POSE.json] [--mode textured|solid|wireframe|normals|density] [--density-scale absolute|auto] [--density-unit m|cm|cm2|unit]` — Render the saved GLB using macOS and Metal.

- `render FILE.glb --output NEW_FILE.png` — Render a standalone Echo GLB on macOS.
- `--project PATH render --output NEW_FILE.png [--run RUN_ID] [--width PIXELS] [--height PIXELS] [--view front|back|left|right|top|oblique | --camera-file POSE.json] [--mode textured|solid|wireframe|normals|density] [--density-scale absolute|auto] [--density-unit m|cm|cm2|unit]` — Render an Echo-exported GLB to a new PNG using macOS and Metal.

Both forms accept the rendering options shown on the project form. Camera JSON contains `centre`, a column-major world-to-camera `rotation` (right, down, forward), `focalPixels`, `photoWidth`, `photoHeight` and optional `imageId`. Maximum dimensions are 8192 pixels per side and 16,777,216 pixels total.

### Exports and terrain

- `--project PATH export mesh --format glb|glb-draco|gltf|obj|stl|dae|fbx|usdz|ply|3mf --output NEW_DIRECTORY [--run RUN_ID] [--size-mm MILLIMETRES] [--include-metadata]` — Export a saved mesh to a new directory.
- `--project PATH export cloud --format ply|splat|pts|xyz|dxf|las|geo-las|laz|copc|e57 --output NEW_DIRECTORY [--run RUN_ID] [--crs EPSG:CODE]` — Export the saved dense cloud.
- `--project PATH export guide-tiles --output NEW_DIRECTORY [--run RUN_ID] [--tile-depth 1..4] [--detail-tile TILE_ID] [--leaf-texture-size PIXELS]` — Package saved Scene graph tiles using the run’s processing settings.
- `--project PATH export model-lods --triangle-budgets 10000,50000,200000 --output NEW_DIRECTORY [--run RUN_ID]` — Export up to eight textured GLB model resolutions from one saved mesh.
- `--project PATH export scene-graph --format osg --output NEW_DIRECTORY [--run RUN_ID]` — Export a saved alpha Scene graph hierarchy for OpenSceneGraph as scene.osg with native textured .osg tile assets.
- `--project PATH export images --output NEW_DIRECTORY [--run RUN_ID]` — Export the saved run's enabled photos.

For GLB and GLB Draco, `--include-metadata` embeds location, provenance and quality. For 3MF, `--size-mm` scales the longest axis of a closed hull. LAZ, COPC, E57 and projected cloud exports use PDAL. Supply up to eight increasing triangle budgets for model LODs.

- `--project PATH export-gis --output NEW_DIRECTORY [--run RUN_ID]` — Export geographic artifacts to a new directory. On macOS, include a GeoTIFF model projection when a saved mesh is available.

- `--project PATH export-map --output NEW_DIRECTORY --crs EPSG:CODE --resolution METRES [--run RUN_ID] [--relative-heights]` — Export a mesh-derived orthophoto, DSM, DTM and classified LAZ from a saved textured run on macOS. Requires PDAL and GDAL. Use `--relative-heights` to explicitly export elevations relative to the run origin.

- `merge-maps MAP_DIRECTORY MAP_DIRECTORY […] --output NEW_DIRECTORY --max-seam-error METRES` — Merge overlapping absolute-height mapping exports on the same grid after checking elevation agreement.

- `stitch-terrain MANIFEST --output NEW_DIRECTORY` — Build terrain from elevation and imagery, with optional registered photo overlays, a footprint and textured Echo wall runs.

### Standalone models

- `inspect-glb FILE` — Read mesh and texture properties from a GLB.

- `compare-glb FILE REFERENCE` — Compare exported model properties against a reference GLB.

- `combine-glb INPUT OUTPUT.glb [--weld-distance D] [--atlas-size N] [--jpeg-quality 1..100]` — Flatten static GLB, OBJ or PLY geometry into a single base colour atlas. Rebuild normals and discard other material channels.

- `compress-glb ECHO_GLB OUTPUT [--jpeg-quality QUALITY]` — Write a Draco GLB from an Echo export after verifying decoded UV triangle counts.

- `decode-glb ECHO_GLB NEW_OUTPUT` — Write a plain GLB for geometry analysis. Applies node transforms and rebuilds normals without simplifying.

- `triangles-glb FILE NEW_OUTPUT [--ignore-node-rotations]` — Write world-space triangles as nine little-endian float32 values per face, without a header.

- `default-camera FILE` — Compute a camera location and visible focal point for a static GLB in Z-up coordinates.

- `remesh FILE [(--triangles N --texture-size PIXELS | --levels NAME:TRIANGLES:PIXELS[:BITS],...)] --output NEW_PATH [--min-island-ratio R] [--rebake] [--compression none|draco] [--jpeg-quality 1..100]` — Choose a target or supply `--min-island-ratio` alone for cleanup. See [remesh examples](#remesh-a-standalone-glb).

- `survey splat MODEL.splat --output FILE.png [--view VIEW]` — Render a Gaussian splat cloud.
- `survey section MODEL.glb --level VALUE [--angle DEGREES] --output FILE.csv` — Export horizontal or vertical section segments.
- `survey contours MODEL.glb --level VALUE --interval VALUE --output FILE.csv` — Export contour segments in model coordinates.
- `survey inclination MODEL.glb --output FILE.png [--view VIEW]` — Render surface inclination.
- `survey orthographic MODEL.glb --output FILE.png [--view VIEW]` — Render an orthographic image.
- `survey sun MODEL.glb --lat LAT --lon LON --date ISO8601 --output FILE.png [--view VIEW]` — Estimate sunlight and occlusion.
- `survey change MODEL.glb --reference OTHER.glb --tolerance VALUE --output FILE.png [--view VIEW]` — Compare co-registered models.

## Output and run control

- Data commands write one JSON value to stdout. Help writes text. With default settings, import and run progress goes to stderr. Use `--events none` to suppress live progress. For a silent start or resume, add `--json` if you want the final JSON result.
- With `--events ndjson`, import, start, and resume write one JSON object per stdout line. Dispatch on `type` and allow unknown fields and event types. A successful import ends with `imageImportCompleted` and an `imported` array. Run records include `runId` and `sequence`. A run that starts ends with `runCompleted`, `runCancelled`, or `runFailed` when the process shuts down normally.
- Check the process exit code. `0` indicates success, `2` invalid arguments or input, `3` an operation error, `4` an unexpected error, `5` a missing requirement, `6` a busy project, and `130` cancellation. In machine-readable modes the CLI writes a JSON error with `schemaVersion`, `error`, and `exitCode` to stderr. Other diagnostics can precede the error.
- Start and resume wait for completion. On Mac, the client follows a worker owned by Echo Host. Use a separate invocation of `run cancel RUN_ID` to request a checkpoint-aware stop, and `run status RUN_ID` to read the resulting state. Read retained events with `run events RUN_ID` as NDJSON.

## Local processing on Mac

Echo starts a per-user host on demand. It runs one reconstruction at a time. Desktop, paired phone and CLI requests share the queue. Closing Desktop or disconnecting a follower leaves the job running. Use Ctrl-C on a synchronous run to request cancellation.

```bash
"$ECHO_CLI" --project "$project" preflight
"$ECHO_CLI" jobs submit --project "$project" --target export
"$ECHO_CLI" jobs list
"$ECHO_CLI" jobs follow "$job_id"
```

Use the returned job UUID for `jobs inspect`, `pause`, `resume`, `cancel` or `follow`. Use `jobs preview ID` to sample the latest available 3D stage during processing. Follow replays NDJSON and streams new events. Use the separate `runId` for exports and checkpoint recovery. A paused worker retains its memory. `host pause` holds the queue while the current worker continues. Use `host resume` to release it. `host stop` requires an empty queue. After an unexpected host exit, `host start` checks the recorded worker and resumes scheduling. Use `jobs submit --project PATH --run RUN_ID` to retry an interrupted reconstruction from checkpoints.

The private registry, settings copies and event logs live under `~/.echo/host`. Project artifacts and checkpoints stay with the project. New submissions record the current project identity and revision, and reject changed inputs before processing. Scripts can require specific values with `--revision NUMBER --project-id ID`.

### Menu bar preferences

Use Echo → Settings → Host or the CLI bundled in Echo.app. Running `echo monitor settings` prints the current preferences as JSON. Each update changes one preference. macOS may ask you to approve login items or notifications. Keep the monitor running to receive alerts.

```bash
"$ECHO_CLI" monitor settings
"$ECHO_CLI" monitor settings login on
"$ECHO_CLI" monitor settings notifications on
"$ECHO_CLI" monitor settings started on
"$ECHO_CLI" monitor settings queue-completed off
```

The master switch `notifications` preserves the individual preferences for `started`, `completed`, `failed`, `cancelled`, `stalled`, `queue-completed`, `disconnected` and `low-disk`. All categories default to on. The monitor reports an unchanged processing stage, message and progress after ten minutes and warns below 10 GB free on an active project volume. Queue completion means no pending jobs remain, including after a cancellation or failure. Permission reflects the monitor’s last macOS check.

## Convert and inspect static geometry

```bash
"$ECHO_CLI" combine-glb scan.obj scan.glb --weld-distance 0.001
"$ECHO_CLI" combine-glb scene.glb merged.glb --atlas-size 1024 --jpeg-quality 90
"$ECHO_CLI" triangles-glb merged.glb mesh.bin
```

`combine-glb` flattens static GLB mesh instances, Wavefront OBJ with local diffuse materials, or ASCII and little-endian PLY with indexed faces. Use triangles or convex polygons. It rebuilds normals, preserves UV splits when welding and packs base colours into one atlas. Use non-tiling UVs when combining images. The export drops other material channels, vertex colours, animation and metadata. A weld distance uses source units.

`triangles-glb` writes the active scene as a headerless stream of nine little-endian float32 values per triangle in XYZ vertex order. It accepts plain and Draco geometry without requiring UVs or materials. Pass `--ignore-node-rotations` to use separate scale and translation only.

## Remesh a standalone GLB

Use a static GLB with one mesh instance, embedded geometry and one base colour atlas on `TEXCOORD_0`. No Echo project is required. The CLI reads uncompressed and Draco meshes. On Linux, build the CLI with Bash and a C++17 compiler installed to compile the bundled Draco library. Echo applies node transforms, rebuilds normals and writes an unlit JPEG-textured model. It does not copy model metadata or other material channels.

```bash
"$ECHO_CLI" remesh boulder.glb --triangles 200000 --texture-size 1024 --compression draco --output smaller.glb
"$ECHO_CLI" remesh boulder.glb --levels close:300000:4096:exact14,far:25000:512:18 --rebake --output levels
"$ECHO_CLI" remesh boulder.glb --min-island-ratio 0.05 --output cleaned.glb
"$ECHO_CLI" default-camera boulder.glb
```

Island cleanup is optional. It counts triangles connected by shared positions across UV seams and keeps islands with at least the largest face count multiplied by the ratio, rounded down to a minimum of one. Use a ratio above zero through one, alone or with a remesh target. Cleanup alone keeps the retained triangles and re-encodes the atlas as JPEG.

`default-camera` prints Z-up camera and focal coordinates. It uses the area-weighted surface normal and aims at the first surface hit toward the bounding box centre.

Choose a new file for a single model or a new directory for named levels. Use `--levels name:triangles:pixels[:bits],...` with unique names. Position precision defaults to full precision (0). Request up to 24 bits or use `exact14` to accept a 14-bit encoding only when decoded positions are identical. Single outputs default to plain geometry and named levels default to Draco. JPEG quality defaults to 90. The Draco encoder compares each candidate with a full precision decode. The JSON field `positionBits` reports the selected precision, with zero indicating full precision.

Echo preserves UV seams by default. Add `--rebake` to simplify across seams and transfer the original colours to a new square atlas without source photos. With named levels, levels already within the triangle budget keep their original UVs. Use a non-tiling texture with UVs inside the unit square. Check `aboveBudget` in the JSON result before publishing. Mesh boundaries and topology can still limit reduction.

## Fieldwork and survey tools on Mac

```bash
"$ECHO_CLI" field scan survey.echoscan scan-output
"$ECHO_CLI" field video walk.mov frames
"$ECHO_CLI" field check frames
"$ECHO_CLI" field note "$capture" "Repeat the shaded pass"
"$ECHO_CLI" field notes "$capture"
"$ECHO_CLI" field path "$capture"
"$ECHO_CLI" --project "$project" project archive --name "Survey archive"
"$ECHO_CLI" --project "$project" export cloud --format splat --output splats
"$ECHO_CLI" survey splat splats/cloud.splat --output cloud.png
"$ECHO_CLI" survey section model.glb --level 0 --output profile.csv
"$ECHO_CLI" survey contours model.glb --level 0 --interval 1 --output contours.csv
"$ECHO_CLI" survey inclination model.glb --view front --output slopes.png
"$ECHO_CLI" survey orthographic model.glb --view top --output plan.png
"$ECHO_CLI" survey sun model.glb --lat 41.25 --lon 0.9 --date 2026-06-18T14:00:00Z --output light.png
"$ECHO_CLI" survey change model.glb --reference earlier.glb --tolerance 0.1 --output change.png
```

Pass a saved mobile review JSON after the photo directory for alignment checks. Video frames have no GPS. Notes and paths use an Echo mobile capture directory. Survey distances use model units. Comparisons sample the current surface against an already aligned reference. Sunlight calculations assume east, up and south axes and include shadows from the loaded geometry only. Orthographic PNGs have no georeference. Use `export-map` for projected rasters.

Use `--project PATH point-photos --x X --y Y --z Z --tolerance 0.02` to project a local model point into calibrated source photos. The tolerance is the maximum separation from the first mesh hit in model units. Omit it to inspect all in-frame candidates, including occluded ones.

Use `preflight vegetation --run RUN_ID` for exclusion suggestions from saved cloud labels. `preflight objects --image-id ID --run RUN_ID` uses locally installed classification weights for a person and vehicle mask. Review suggestions before applying exclusions. `export cloud --format splat` converts a saved dense cloud to Gaussian primitives with locally estimated geometry and source colours. It does not optimise appearance against the original photos.

## Reproducible runs

```bash
"$ECHO_CLI" --project "$project" config show > settings.json
"$ECHO_CLI" --project "$project" run start --target export --settings settings.json --headless --events ndjson
"$ECHO_CLI" --project "$project" export-gis --run "$run_id" --output "$output"
```

Edit the exported settings file to set values for an experiment. `--settings` supplies a complete run configuration and leaves the saved project settings alone. Explicit subject-distance, boundary trimming and texture flags apply on top of the file. The run saves the effective configuration in its snapshot, which resume reuses.

On long camera tracks with `--subject-distance auto` and automatic depth bounds, fusion can prefer closer views where two nearby cameras frame the same point. The fusion stage reports the distance beyond which this preference applies. Wide views still contribute terrain outside the close cameras’ coverage. Stereo and the point cloud keep their full automatic range. Manual subject distances, `--subject-distance off` and explicit depth bounds disable this preference.

Use `"$ECHO_CLI" --project "$project" run start --target export --boundary-trim subject-and-surroundings` to override boundary trimming for one run. New projects use Subject & Surroundings. Fast selects Conservative. Balanced and Detailed select Subject & Surroundings. Existing projects retain their saved choice. Older snapshots without this field use Off.

| Mode | `--boundary-trim` | `meshBoundaryTrim` in JSON | Effect |
| --- | --- | --- | --- |
| Off | `off` | `off` | Skip boundary trimming. Other cleanup still applies. |
| Conservative | `conservative` | `balanced` | Remove weak outer edges while protecting narrow features. |
| Aggressive | `aggressive` | `aggressive` | Trim deeper into weak edges, potentially losing narrow features. |
| Subject | `subject` | `subject` | Crop closely to the focus of overlapping camera views. Off-centre terrain may be lost. |
| Subject & Surroundings | `subject-and-surroundings` | `guide` | Keep a wider margin of terrain around the subject. |

The flag also accepts `balanced` and `guide` as aliases. Trimming runs before final simplification, requires at least three depth maps and skips tiled outputs and separate measurement hulls. Changing it reuses fusion. Both subject modes apply stricter opening checks, prioritise well-observed surfaces in adaptive model textures and apply island cleanup after cropping. Subject & Surroundings adds the median short dimension of the camera footprints at the observed central depths.

With both `meshCompleteSurface` and `meshCloseInteriorHoles` enabled, visibility cleanup requires three non-grazing views through a completed triangle at its centre, corners and edge midpoints before removing it. Final hole repair uses the same evidence to preserve openings. The `meshMaximumHoleRadius` setting still limits the size of repairs.

New projects default to `"semanticMode": "optimisedSky"` with `semanticResolutionDivisor` set to `2`. Echo runs one sky prediction per aligned photo and uses the requested resolution to refine the mask with local colours. It protects foreground measurements from alignment and uses the horizon for additional blue-sky detection when the camera is georeferenced. Depth and texture share the corrected mask. The verified 17.5 MB model downloads from Hugging Face on first use. Inference runs locally.

Optimised sky and `"hybrid"` use Lightweight material classification when vegetation optimisation, vegetation exclusion during matching or cliff depth recovery is enabled. This requires the 228 MB scene model. Select `"lightweight"` for adaptive tile selection, `"hybrid"` for colour-guided tiled sky refinement, `"full"` for exhaustive tiles, `"singlePass"` for a single scene prediction or `"off"` to disable classification. Existing projects retain their saved mode. Start a new run to use changed settings. Resuming retains the saved run configuration.

On macOS, `export-gis` includes a GeoTIFF projection and PNG sidecars when a saved geographic mesh can be rendered. Read the export manifest for the produced files and any omissions. Use `geo-probe --lat DEGREES --lon DEGREES` on a saved geographic mesh to query its topmost surface. Pass `--alt METRES` to place a point in the run's altitude reference instead.

Use `drone scan --source CARD_ROOT` on macOS to get proposed site groups and flight sets from a mounted or copied card. Each group's `photos` array is an `images import --manifest` input. Photos without GPS appear in the `Unassigned` group.


### Drone mapping

Run through Texture or Export, then use `export-map --crs EPSG:CODE --resolution METRES --output NEW_DIRECTORY` on macOS. The export uses local PDAL and GDAL, configurable through `ECHO_PDAL` and `ECHO_GDAL_BIN` (the GDAL executable directory). The orthophoto, DSM, and DTM share a projected grid. Elevation cells without support use no-data. The orthophoto derives from the textured mesh and its source render is capped at 4096 pixels per side. The classified LAZ and elevation rasters use WGS84 ellipsoidal heights when known. Pass `--relative-heights` to explicitly use heights relative to the scene origin.

Import surveyed targets with `hints import FILE`. Each JSON hint has a distinct `id`, a `type` of `ground-control` or `survey-check`, a `position` with WGS84 latitude, longitude, ellipsoidal altitude, `altitudeDatum` set to `WGS84 ellipsoid`, and `uncertaintyMetres`. Specify two registered image IDs with `imageId` and `otherImageId`, and their normalized full-resolution observations as two-element arrays named `pixel` and `otherPixel`. Three or more consistent, non-collinear controls fit a geographic similarity transform and constrain the final bundle adjustment. Check points are held out of both. The alignment artifact and map package include `survey-control.json` with per-point residuals and horizontal and vertical check-point RMSE when measurable.

For RTK or PPK camera positions, import `camera` hints with `position.uncertaintyMetres` for horizontal accuracy and `verticalUncertaintyMetres` for vertical accuracy, or set `--uncertainty` and `--vertical-uncertainty` on `hints camera`. Provide WGS84 ellipsoidal heights to use both accuracy terms during geographic bundle adjustment.

Use `merge-maps MAP_DIRECTORY MAP_DIRECTORY --output NEW_DIRECTORY --max-seam-error METRES` to combine separately reconstructed overlapping parts of a survey. Export all parts to the same projected CRS, pixel grid, and WGS84 ellipsoidal height reference. The merge publishes the three raster products and classified LAZ after checking elevation disagreement in connected DSM overlaps. The mosaic manifest records the seam errors. Later input tiles take priority where data overlap.

### Stitch textured walls into terrain

In the macOS app choose **File → Build Terrain from Input…**, or run the command below. Use a saved terrain input with GDAL-readable elevation and RGB imagery covering the same area. Add geographically aligned, textured ECHO walls by their exact saved run IDs. Each wall needs one connected crop with one open rim. Give adjacent crops room for their terrain transitions.

```bash
"$ECHO_CLI" stitch-terrain terrain.json --output new-guide
```

```json
{
  "elevation": "elevation.tif",
  "imagery": "ortho.tif",
  "verticalDatum": "NAVD88",
  "footprint": "area.geojson",
  "photoOverlays": ["registered-faces.tif"],
  "gridLongEdge": 512,
  "terrainTextureSize": 8192,
  "maxSeamErrorMetres": 5,
  "walls": [
    { "project": "wall/wall.echo", "run": "SAVED_RUN_ID", "heightOffsetMetres": 22.1 }
  ]
}
```

Paths are relative to the manifest. You can omit `walls` until textured reconstructions are ready. An optional WGS84 GeoJSON polygon selects terrain by grid cell centre. Optional `photoOverlays` are georeferenced RGBA rasters blended over the aerial image in list order. Fit ground photographs to the terrain before supplying them as overlays. Use `attribution` to include source credits in the exported GLB. A height offset is added to the saved wall's elevation before fitting and must be supplied if the wall and elevation raster have different or unknown height references. Determine that offset from aligned terrain or surveyed evidence. The command checks the maximum difference along each rim, removes the terrain beneath the crop, and fills the transition collar. It blends the collar texture and keeps the original wall geometry and atlases, including 8K originals. Terrain image detail still depends on the source imagery.

The output directory contains `cliff.glb`, `cliff.geo.json`, and `terrain-stitch.json`. A failed seam leaves the destination absent.

### Project image geometry

Run through Mesh or Export, then project marked image pixels onto the saved mesh.

```bash
"$ECHO_CLI" --project "$project" project-image-geometry --run "$run_id" \
  --image-id "$capture_id" --geometry marks.json --output projected.json
```

```json
{
  "features": [
    {"id": "pin", "geometry": "point", "pixels": [[620, 285]]},
    {"id": "edge", "geometry": "polyline", "pixels": [[620, 285], [672, 310]]},
    {"id": "outline", "geometry": "polygon", "pixels": [[620, 285], [672, 310], [650, 350]]}
  ]
}
```

Pixels use the full-resolution, orientation-corrected image, with the origin at its top left. Use `--image FILE` to fit an external photo against registered captures. Limit matching to overlapping captures with `--reference-image-ids ID,ID`, or supply at least six well-distributed `controlPoints` in the geometry document. Each control has a `pixel` pair and a model-frame `position` triple. Use `--focal-pixels` for controls on a plane.

The sidecar contains model XYZ points, surface normals, breaks and review flags. Misses have a null position. Pass `--review-image-ids ID,ID` to include corresponding pixels and distance to the first mesh hit from other registered views.

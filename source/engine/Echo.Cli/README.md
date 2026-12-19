# Echo CLI

Use the executable path because shells usually provide a built-in `echo`.

```bash
ECHO_CLI=/Applications/Echo.app/Contents/MacOS/echo
# From a source checkout, use ECHO_CLI=./scripts/echo
"$ECHO_CLI" --help
"$ECHO_CLI" images import --help
"$ECHO_CLI" runtime-info
```

Project commands accept both `--project PATH images list` and `project PATH images list`. Give each flag and value as a separate argument when calling from Python or Node. Keep stdout and stderr separate. On Mac, Echo Host queues reconstructions across projects. Inside a project, pass the run ID to queries and exports so a newer run cannot change the selection.

## Output and run control

- Data commands write one JSON value to stdout. Help writes text. With default settings, import and run progress goes to stderr. Use `--events none` to suppress live progress. For a silent start or resume, add `--json` if you want the final JSON result.
- With `--events ndjson`, import, start, and resume write one JSON object per stdout line. Dispatch on `type` and allow unknown fields and event types. A successful import ends with `imageImportCompleted` and an `imported` array. Run records include `runId` and `sequence`. A run that starts ends with `runCompleted`, `runCancelled`, or `runFailed` when the process shuts down normally.
- Check the process exit code. `0` indicates success, `2` invalid arguments or input, `3` an operation error, `4` an unexpected error, `5` a missing requirement, `6` a busy project, and `130` cancellation. The CLI writes a JSON error with `schemaVersion`, `error`, and `exitCode` to stderr. Other diagnostics can precede the error.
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

Edit the exported settings file to set values for an experiment. `--settings` supplies a complete run configuration and leaves the saved project settings alone. Explicit subject-distance and texture flags apply on top of the file. The run saves the effective configuration in its snapshot, which resume reuses.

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

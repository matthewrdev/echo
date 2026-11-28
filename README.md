# Echo

Echo is a native macOS photogrammetry app that turns overlapping photographs into textured 3D models.

- Inspect image features, matches, camera alignment, depth maps and point clouds.
- Watch reconstruction previews and review processing steps and timings.
- Use Metal acceleration on supported Macs, with automatic resource planning.
- Resume interrupted work and reuse compatible saved results.
- Export coloured point clouds, textured GLB models and georeferenced data for GIS tools.

Reconstruction quality is experimental. Inspect results before relying on their geometry or scale.

## Get started

Install Xcode and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), then run:

```bash
./macos.command
```

Create a project, import overlapping JPEG, PNG, TIFF, HEIC or HEIF photographs, and choose a processing stage. On macOS, Echo imports HEIC and HEIF directly, keeping the originals and their metadata alongside the JPEGs used for processing. Convert camera RAW files before importing. Each stage's saved results remain available for inspection and reuse.

To build a standalone Release app:

```bash
./scripts/package-mac.sh
open dist/Echo.app
```

The package includes the processing runtime. Apple Silicon is the default; pass `osx-x64` to build for Intel. Packaging uses `Developer ID Application: alpha outdoors pty. ltd. (65MZ7WPY52)` for distribution outside the Mac App Store. Install that certificate and its private key in Keychain before packaging. Set `CODESIGN_IDENTITY` to another Developer ID Application certificate name or SHA-1, or `-` for an ad-hoc local build.

To notarise and create a distribution ZIP, store credentials interactively in Keychain once, then use that profile when packaging:

```bash
xcrun notarytool store-credentials echo-notary
NOTARYTOOL_PROFILE=echo-notary ./scripts/package-mac.sh
```

Use the signing certificate's team when creating the profile. Notarisation staples Apple's ticket to the app and creates `dist/Echo.zip`. Without `NOTARYTOOL_PROFILE`, the app is signed but not notarised. Run either packaging script with `--help` for details.

## iPhone and iPad

Echo iOS captures and imports original photographs, runs the Echo C# reconstruction engine locally through a NativeAOT framework, and transfers captures to desktop Echo over Wi-Fi. Projects have **Workflow**, **Map** and **Results** tabs. Camera and import actions live in the toolbar. Tap a photograph to inspect its image and searchable EXIF, GPS, TIFF and XMP metadata.

Choose **Process on iPhone**, select overlapping photos, and run either a sparse preview or the full pipeline. Low, Medium, High and Ultra presets, applied globally or per stage, control image resolution, feature count, matching, depth, fusion, mesh and texture quality; individual settings are editable. Global presets select up to 40, 75, 110 or 150 photos respectively, progressively sampled for GPS coverage, height and viewing direction where available. Higher budgets retain the lower-budget selection; photos without usable GPS use chronological coverage; the selection can be refined manually. The processing limit can be raised to 200 without limiting the number of originals in a capture. The progress view shows each stage, real work counters, elapsed times and an activity log. Keep Echo open while processing; cancellation, time budgets, thermal pause/resume and memory-pressure handling preserve the originals and earlier runs.

Each successful run is saved independently. The workflow uses the desktop stage order: features, matching, alignment, depth, dense cloud, fusion, mesh, texture and GLB export. New runs retain stage previews for offline inspection. Older runs retain their existing sparse and GLB views. Map supports road, satellite and hybrid imagery, camera frustums colored by the desktop tilt legend, and include/exclude processing polygons. Polygons crop fusion and meshing through the shared desktop crop implementation and require a GPS-referenced reconstruction; they do not discard source photos.

Install .NET 11 and XcodeGen (`brew install xcodegen`), run `bash scripts/build-ios.sh`, then open `ios/EchoMobile.xcodeproj`. Select the EchoMobile scheme and your signing team to run on an iPhone or iPad. Camera capture requires a physical device; the simulator can browse captures, import photos and run the Echo engine. Debug builds include Ansight; see [Ansight setup](ansight-readme.md).

On the Mac, open a project and choose **File → Receive from iPhone**. On the phone, open a capture, choose **Send to Mac**, and scan the pairing code. Keep both devices on the same Wi-Fi and the receiver window open. After transfer, close the receiver and process the project in desktop Echo. Originals remain on the phone; retrying a transfer does not duplicate imported photos. Pairing expires when the receiver closes.

To bring results back, reopen the receiver and choose **Saved results → Get desktop results** on the phone. Completed runs provide camera poses, up to 20,000 sparse preview points, registered/unregistered photo lists, and exported textured models up to 100 MB and 500,000 triangles. Downloaded reviews and models work offline; source-photo previews are cached when opened. The full-screen camera supports portrait and landscape, an optional 3×3 grid, default-on switchable feature guidance and a draggable, hideable mini-map with live camera direction and previous photo frustums. Guidance compares reduced frames only with the last photo taken in the current camera session, shown as a thumbnail; it shows geometrically checked, descriptor-matched line segments and a yellow/green/blue match-quality indicator. These estimate overlap confidence, not reconstruction completeness. The Ghost icon perspective-warps that reference into the live view using verified matches; it hides when the fit is unreliable or stale. Touch and hold the icon to change opacity. The capture map uses Apple Maps and requires a connection for uncached map imagery. Optional capture location, altitude and camera tilt/roll are stored in photo metadata and travel with the photo.

Use a capture’s context menu or **Project actions** to rename it, manage storage or delete it. Storage cleanup can remove intermediate stage files while keeping GLBs, delete individual runs, or clear all processing results without removing original photos. Deleting a project removes its local originals and runs after confirmation; desktop copies are unaffected.

## Command line

Use `./scripts/echo` from a source checkout or `/Applications/Echo.app/Contents/MacOS/echo` from the installed app. Use the executable path in scripts because shells usually provide a built-in `echo`.

```bash
./scripts/echo project init /path/to/project.echo --name "Cliff"
./scripts/echo --project /path/to/project.echo images import /path/to/photos
./scripts/echo --project /path/to/project.echo run start --target export --events ndjson
```

Use `--help` for commands and `doctor` to check dependencies. Start a run with `--settings FILE` to use a JSON settings file without editing the project defaults. Resume keeps the run's saved inputs and settings. See the [CLI scripting reference](src/Echo.Cli/README.md) for JSON and progress formats.

Use **Export saved run** in the desktop toolbar or `./scripts/echo export --help` for mesh and point-cloud exports. **Survey export** supports local coordinates, Earth-centred WGS84, or a projected EPSG code. LAZ, COPC, E57, and projected CRS exports require a local PDAL installation. Echo checks the standard Homebrew locations and `PATH`, and `ECHO_PDAL` can specify an executable. Run `./scripts/echo doctor` to check available PDAL writers. **3MF print export** scales a closed mesh to the requested longest side in millimetres.

```bash
./scripts/echo --project cliff.echo export cloud --format laz --crs EPSG:7856 --output survey
./scripts/echo --project cliff.echo export mesh --format 3mf --size-mm 150 --output print
./scripts/echo --project cliff.echo export images --output source-photos
```

Export a geographically aligned run with `./scripts/echo --project /path/to/project.echo export-gis --run latest --output /path/to/new-folder`, or use **Georeference → Export geographic data** in the desktop. The bundle includes GeoJSON, GeoPackage and CSV, plus a Redpoint calibration when a saved GLB is available. Known WGS84 ellipsoidal heights also enable 3D Tiles and LAS point clouds. On macOS, exports include a GeoTIFF model projection when a saved mesh is available. The export manifest explains unavailable outputs; `QGIS.txt` contains import instructions. In Redpoint's contributor portal, load the matching GLB and use **Location → Import Echo georeference**, then save the scene.

Use **Georeference → Test GPS** to enter decimal latitude/longitude or pick a location on the map, then inspect its marker and horizontal accuracy radius on the model. Clicking the model reads back coordinates for copying. With altitude blank, Echo uses the topmost intersecting surface and reports multiple intersections; an entered altitude must use the model’s known altitude reference. The probe checks coordinate placement without changing calibration or independently establishing GPS accuracy.

In the 3D crop editor, use **Paint crop** to draw a convex outline that projects through the model from the current view. New painted, box and cylinder regions default to **Include**; switch to **Exclude** for cutouts. Save the regions and process again from Fusion to apply them while reusing the full cloud. Escape cancels a stroke and **Undo last paint** removes the latest painted region. Dragging a mesh or Option-dragging while editing orbits around the surface point under the pointer; empty space retains the current pivot.


Colour tuning and texture seam softening default to strength `0.5` and a `4`-pixel atlas strip. Add `--colour-tuning off --edge-softening off` to `run start` to disable them, or supply a strength from `0` to `1` and a width from `0` to `16`. These overrides affect only that run; project settings stay unchanged.

Subject distance defaults to automatic: the camera footprint and reliable foreground observations limit distant background reconstruction. Use `run start --subject-distance auto`, `--subject-distance off`, or a positive maximum camera depth in metres such as `--subject-distance 500`. The same controls are in the desktop's Depth settings. Explicit near/far depth bounds take precedence over the automatic subject limit; a custom subject limit still caps those bounds. CLI overrides apply only to the new run, and the chosen automatic distance is recorded in the depth artifact and activity log.

## Development

The desktop uses SwiftUI, AppKit and SceneKit/Metal. The CLI and processing subsystems use C#/.NET with explicit service registration at their entry points.

```bash
./scripts/build.sh         # Build and run C# and native tests
./scripts/check-format.sh  # Check formatting and code conventions
```

With the reference photo catalogue available locally, run `./scripts/check-reconstruction.sh /path/to/3d-assets /path/to/new-results all` to reconstruct the pinned Can Lolo, Northern Buttress and Je T’aime photo sets from scratch. Each case records quality checks, main-hull topology, timing and sampled peak memory. Use `--memory-mib` to test a resource budget, and `--max-seconds` or `--max-peak-mib` to enforce performance limits. The results directory must be new; reference datasets are not bundled with the repository.

See [AGENTS.md](AGENTS.md) for code conventions.

## Licensing

See [LICENSE](LICENSE) and [third-party notices](THIRD_PARTY_NOTICES.md). Sky suppression and vegetation handling are enabled by default. Image classification downloads a model on first use and processes photographs locally; the notices explain its sources, caching and licensing restrictions. These controls can be disabled in processing settings.

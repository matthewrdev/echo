# Echo

**Echo uses photogrammetry to turn overlapping photos of outdoor spaces into detailed, georeferenced 3D models.**

* **Automate the full pipeline with the [Echo CLI](source/engine/Echo.Cli/README.md).** Script everything from photo import to export, run individual stages, resume from checkpoints and stream progress as JSON.
* **Process faster on [Apple silicon](#why-apple-silicon).** Echo uses Metal for parallel image processing and Accelerate for camera alignment.
* **Check accuracy.** Use the quality report to review camera alignment, reprojection errors and checkpoint measurements.
* **Capture on iPhone and iPad.** Run smaller reconstructions on device and transfer original photos and results to your Mac over the local network.
* **Inspect every stage in the native Mac app.** Review photo matches and camera alignment, explore depth maps and dense clouds, then compare meshes and textured models across runs.

![Echo desktop showing a reconstructed cliff](docs/screenshots/desktop-model.jpg)

[Explore an Echo model in the browser](https://matthewrdev.github.io/echo/viewer/) · [How photogrammetry works](docs/photogrammetry-workbook.html) · [Reconstruction benchmarks](benchmarks/README.md)

## Why Apple silicon?

Reconstructing a cliff from hundreds of photos means comparing millions of pixels, working out where each camera was and keeping large depth maps in memory.

* **Metal runs image comparisons in parallel on the GPU.** To estimate depth, Echo tests how well a patch of rock lines up across neighbouring photos at different distances. The GPU can test many pixels and distances at once.
* **[Accelerate](https://developer.apple.com/documentation/Accelerate/solving-systems-of-linear-equations-with-lapack) speeds up the maths behind camera alignment.** Echo refines camera positions and angles until matching features line up more closely. Apple’s optimised linear algebra routines solve the equations at each step in double precision.
* **Unified memory lets the CPU and GPU share data.** Echo uses [shared Metal buffers](https://developer.apple.com/documentation/metal/mtlresourceoptions/storagemodeshared) so both processors can work with the same depth data without copying it between system RAM and separate GPU memory.

Memory capacity matters too. A single 8K × 8K texture takes 256 MiB uncompressed at four bytes per pixel. Photos, depth maps, geometry and temporary buffers all draw from the same pool.

## Get started

For Mac, the suggested minimum is an M4 with 32 GB of unified memory. We recommend an M5 or later with 64 GB.

Install Xcode 27 or later and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). Echo’s build scripts use the selected Xcode when compatible, otherwise discover Xcode 27 or later in `/Applications`. Set `DEVELOPER_DIR` to choose a specific installation. Clone this repository and run:

```bash
./macos.command
```

The launcher builds and opens Echo. To make a standalone app with its own processing runtime:

```bash
CODESIGN_IDENTITY=- ./scripts/package-mac.sh
open dist/Echo.app
```

See `./scripts/package-mac.sh --help` for distribution signing and notarisation.

## Desktop workflow

1. **Create a project** and add overlapping photos from a folder or iPhone using **+** in Photos. JPEG, PNG, TIFF, HEIC and HEIF are supported; convert camera RAW files first.
2. **Choose processing settings** and run the pipeline. Keep good overlap and photograph the subject from several positions; GPS helps place the result geographically.
   On Mac, Echo Host keeps processing when you quit Desktop. Open the Echo menu bar item to pause, resume or cancel jobs and enable completion alerts.
3. **Inspect each stage.** Check photo matches and registered cameras, then review depth, the dense cloud, mesh and texture. Saved runs remain available for comparison. Open **Quality report** from the workspace toolbar or a saved run for registration statistics, camera connections, reprojection errors, calibration and checkpoint results. Reports can be saved or shared as PDFs; unavailable measurements are labelled explicitly.
4. **Export the result.** Use **Export saved run** for a textured GLB or point cloud. Processing timings show where the run spent its time.

| Inspect photo matches | Review processing timings |
| --- | --- |
| ![Photo matching in Echo](docs/screenshots/desktop-matching.jpg) | ![Reconstruction timings in Echo](docs/screenshots/desktop-performance.jpg) |

Inspect the reconstructed cliff as a dense point cloud, with camera positions visible around the scene.

![Echo's dense point cloud viewer showing a reconstructed cliff and camera positions](docs/screenshots/desktop-dense-cloud.png)

| Review depth maps over the source photos | Inspect texture atlas coverage and padding |
| --- | --- |
| ![Echo's depth map viewer showing a coloured depth overlay on a cliff photograph](docs/screenshots/desktop-depth-maps.png) | ![Echo's texture atlas viewer showing packed surface patches, padding and unused space](docs/screenshots/desktop-texture-atlas.png) |

## Command line

From a source checkout:

```bash
./scripts/echo project init /path/to/cliff/cliff.echo --name "Cliff"
./scripts/echo --project /path/to/cliff/cliff.echo images import /path/to/photos
./scripts/echo --project /path/to/cliff/cliff.echo run start --target export --events ndjson
```

Projects are normal folders containing a named `.echo` file, imported photos, and saved results. Open the `.echo` file in Echo; copy the whole folder when moving or sharing a project. To convert an older package, run `./scripts/echo --project /path/to/cliff.echo project migrate-layout`.

Use `./scripts/echo doctor` to check dependencies and `./scripts/echo --help` to explore commands. The installed app also includes the CLI at `/Applications/Echo.app/Contents/MacOS/echo`. See the [CLI reference](source/engine/Echo.Cli/README.md) for settings, resumable runs, exports and scripting.

## iPhone and iPad

Echo mobile captures photos, runs smaller reconstructions on-device, and transfers originals and results over the local network. Install XcodeGen, run `bash scripts/build-ios.sh`, then open `source/ios/EchoMobile.xcodeproj` and select your signing team. [Ansight development setup](source/ios/ANSIGHT.md).

Use **Workflow → Before you leave** to check capture quality or resume from a reference photo. In the camera guidance menu, choose a subject and enable **Automatic shutter** to capture subsequent overlapping views. **Send to Mac** also offers live transfer for new shots.

To copy a desktop capture to your phone, open the project on your Mac, select **Images**, then choose **+ → Receive from iPhone…** in the toolbar, then open a mobile capture and choose **Workflow → Import from Mac**. Pair by QR code, select a capture set or individual photos, and import. Originals retain their metadata; retries skip photos already in the capture. Both devices must be on the same network. JPEG, PNG and HEIC/HEIF originals up to 40 MB each are supported; unavailable originals are identified in the list.

## Maps

Maps use Mapbox on macOS, iPhone and iPad. Add a public `pk.…` access token in **Settings → Maps** on Mac or **About Echo → Map provider settings** on mobile. The token stays in local app settings. Development launches can also supply `ECHO_MAPBOX_TOKEN`; never commit tokens. Map imagery requires an internet connection.

## Development

`source/macos` contains the SwiftUI/AppKit desktop app, `source/ios` the mobile app, `source/shared` their shared Swift code, `source/engine` the C# processing subsystems, and `source/tools` developer tools.

```bash
./scripts/build.sh         # Build and run C# and Swift tests
./scripts/check-format.sh  # Check formatting and code conventions
```

To try the browser viewer, run `python3 -m http.server 8000 --directory docs` and open [localhost:8000/viewer](http://localhost:8000/viewer/). It includes a sample Echo reconstruction and can open your own GLB files locally. The `docs` folder can also be served by a static web host.

## License

See [LICENSE](LICENSE) and [dependency notices](licenses/README.md), including the terms for optional scene-classification weights.

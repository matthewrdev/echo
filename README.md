# Echo

**Photogrammetry for outdoor spaces, built for macOS and accelerated with Metal.**

Echo is a photogrammetry engine, specialised in turning outdoor spaces into high fidelity, georeferenced 3D assets.

It features: 

* A rich command line tool that allows incremental processing of photogrammetry data.
* A Swift-based native desktop app that lets you inspect every step—from photo matching and camera alignment to depth maps, dense clouds, meshes and the finished model.

Echo is optimised specifically for Apple Silicon; Metal and Apple Accelerate are heavily used to optimise data processing.


Recommended specs:

* Minimum: M4 series chip or above with 32GB of unified RAM.
* Recommended: at least a base level M5 chip with 64GB of RAM.

Higher specs should lead to faster processing times.

![Echo desktop showing a reconstructed cliff](docs/screenshots/desktop-model.jpg)

[Explore an Echo model in the browser](https://matthewrdev.github.io/echo/viewer/) · [How photogrammetry works](docs/photogrammetry-workbook.html)

## Get started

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

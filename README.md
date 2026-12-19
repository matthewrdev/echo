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

Apple silicon combines high-performance CPU cores and a parallel GPU on a single chip. Echo uses the CPU for precision work like refining camera positions and the GPU for the millions of independent comparisons involved in matching photos and estimating depth.

* **Metal on macOS and iOS** lets Echo share GPU code across Mac, iPhone and iPad. The [mobile build](scripts/build-mobile-metal.sh) uses the same Swift bridge and Metal kernels as the Mac for feature matching and depth estimation.
* **Metal compute kernels** run the same calculation across many inputs in parallel. For [depth estimation](source/engine/Echo.Depth.Metal/Native/StereoCost.metal), the GPU compares image patches across neighbouring photos for many pixels and candidate depths at once.
* **Threadgroup memory** lets GPU threads share frequently used values locally, reducing repeated reads from main memory. Echo’s [point matcher](source/engine/Echo.Compute.Metal/Native/01PointDescriptors.metal) compares 32 features from each photo in a tile. That gives 1,024 comparisons, with each feature’s data reused across 32 matches.
* **[Accelerate](https://developer.apple.com/documentation/Accelerate/solving-systems-of-linear-equations-with-lapack)** provides CPU routines optimised for double-precision linear algebra. During [camera alignment](source/engine/Echo.Optimization.Accelerate/AccelerateBundleLinearSolver.cs), Echo uses a Cholesky factorisation to solve for camera adjustments in place, avoiding a second copy of the matrix.
* **Unified memory** lets the CPU and GPU work on the same data without a transfer between system RAM and separate GPU memory. Echo uses [shared Metal buffers](https://developer.apple.com/documentation/metal/mtlresourceoptions/storagemodeshared) for [image data and candidate depths](source/engine/Echo.Depth.Metal/Native/MetalDepthSession.swift).
* **Metal’s recommended working set size** tells Echo how much memory the GPU can use efficiently. Echo combines that recommendation with the Mac’s physical memory size to [set a GPU memory budget](source/engine/Echo.Compute.Metal/Native/ComputeDevice.swift), leaving room for CPU processing and macOS.

## Why C#?

C# lets us use the same language for the CLI and the numerical code at the heart of reconstruction. We get a straightforward build and control over memory layout, SIMD instructions, CPU parallelism and when to hand work to Metal.

### Portability and deployment

* **Shared .NET libraries** let the macOS CLI and the [iOS engine](source/engine/Echo.Mobile/Echo.Mobile.csproj) use the same C# implementations of feature matching, depth estimation and meshing. A fix or optimisation in one of those libraries benefits both platforms.
* **The .NET SDK** restores dependencies and builds the CLI and engine together. With [Xcode and the SDK](#get-started) installed, one command builds the C# solution end to end — `dotnet build Echo.slnx -c Release`.
* **Native AOT** compiles C# ahead of time into native machine code. Echo ships its [mobile engine](source/engine/Echo.Mobile.Native/Echo.Mobile.Native.csproj) as a native library that Swift can call on iPhone and iPad.

### SIMD and CPU parallelism

* **SIMD vectors** apply one instruction to several values at once. `Vector<float>` adapts to the hardware’s vector width when [blurring pixels](source/engine/Echo.Features/GaussianBlur.cs). Fixed-width `Vector128<double>` lets Echo [project two 3D points](source/engine/Echo.Geometry/Cameras/CameraProjector.cs) at a time.
* **Vector widening** lets us calculate in single precision and accumulate in double precision. The [feature matcher](source/engine/Echo.Matching/DescriptorBlocks.cs) packs corresponding values from different candidates side by side, one candidate per SIMD lane. It squares differences in `float`, then uses `Vector.WidenLower` and `Vector.WidenUpper` to sum them in `double`, preserving the order of additions for each candidate.
* **`BitOperations`** lets us skip directly to set bits in a mask. The [depth search](source/engine/Echo.Depth/StereoDepthSearch.cs) packs 32 flags into one integer and uses `TrailingZeroCount` to find the next depth that needs checking.
* **`Parallel.For`** distributes work across CPU cores and lets us cap concurrency. When [selecting image pairs](source/engine/Echo.Matching/ImagePairSelector.cs), Echo limits workers based on available memory and reuses each worker’s candidate list across photos.

### Memory layout and allocation

* **`Span<T>` and `ReadOnlySpan<T>`** give us views into contiguous memory without copying it. The [CPU matcher](source/engine/Echo.Matching/DescriptorMatcher.cs) slices one buffer into separate working areas for the best and second-best scores.
* **`stackalloc` and `ArrayPool<T>`** keep temporary work from generating a stream of short-lived heap allocations. The matcher puts a few SIMD results on the stack and borrows larger arrays for scores and indices.
* **Inline arrays** embed fixed-size storage directly in a struct. Echo uses `[InlineArray(10)]` to store ten error coefficients inside each [mesh vertex](source/engine/Echo.Simplification/Vertex.cs), saving one array allocation per vertex.
* **`MemoryMarshal.Cast`** lets us reinterpret the same memory without converting or copying the data. Echo views those ten doubles as five `Vector128<double>` values and updates the coefficients in pairs.
* **`GC.AllocateUninitializedArray<T>`** lets .NET skip zeroing memory when we’ll overwrite every element before reading it. Echo uses it for [resized image buffers](source/engine/Echo.Imaging/RasterImageService.cs).
* **`ref` returns** let us update a value where it lives. With `CollectionsMarshal.GetValueRefOrAddDefault`, Echo can find and increment a [sparse matrix coefficient](source/engine/Echo.Texturing/Charts/TextureLinearSystem.cs) in a dictionary with one lookup.

### From C# to Swift and Metal

* **Platform invoke (P/Invoke)** lets C# call Swift through a C-compatible interface. Echo pairs [`DllImport` in C#](source/engine/Echo.Compute.Metal/MetalComputeNative.cs) with [`@_cdecl` in Swift](source/engine/Echo.Compute.Metal/Native/ComputeBridge.swift). C# decides when to use the GPU and Swift dispatches the Metal kernels.
* **Memory pinning with `fixed`** keeps managed buffers at a stable address during a native call. Echo can pass pointers directly to the [Swift bridge](source/engine/Echo.Compute.Metal/MetalComputeSession.cs) for Metal and to [Accelerate](source/engine/Echo.Optimization.Accelerate/AccelerateBundleLinearSolver.cs) for linear solves.

In automatic mode, the [feature matcher](source/engine/Echo.Matching/AcceleratedDescriptorMatcher.cs) keeps small searches on the CPU to avoid GPU launch overhead. For larger searches, C# sizes batches to fit Metal’s buffer limits and memory budget. Metal compares candidates in tiles and reduces the results on the GPU, so C# reads back only the best scores and indices. If Metal is unavailable or a batch won’t fit, the [CPU matcher](source/engine/Echo.Matching/DescriptorMatcher.cs) can take over.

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

Projects are normal folders containing a named `.echo` file, imported photos, and saved results. Open the `.echo` file in Echo; copy the whole folder when moving or sharing a project.

Use `./scripts/echo doctor` to check dependencies and `./scripts/echo --help` to explore commands. The installed app also includes the CLI at `/Applications/Echo.app/Contents/MacOS/echo`. See the [complete CLI reference](source/engine/Echo.Cli/README.md#command-index) for command syntax, options and scripting examples.

## iPhone and iPad

Echo mobile captures photos, runs smaller reconstructions on-device, and transfers originals and results over the local network. Install XcodeGen, run `bash scripts/build-ios.sh`, then open `source/ios/EchoMobile.xcodeproj` and select your signing team.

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

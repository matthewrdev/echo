# Reconstruction benchmarks

From the repository root, run `python3 benchmarks/render.py --open`. Python 3.9+ is sufficient. Omit `--open` to print the path to a portable offline HTML file in the system temporary directory.

## Track a run

Add a new JSON file in [reports](reports/) for each run. Use the [Point Perp report](reports/echo-point-perp-2026-12.json) as a template. Keep older runs intact. The viewer discovers every report automatically. [products.json](products.json) lists planned products for the coverage matrix.

- Record the product, exact version or source revision, build changes, start time with offset, dataset, profile and effective settings. Use an explicit “undisclosed” version for opaque cloud services.
- Record host CPU, logical processor count, RAM, GPU, OS and architecture. Set `machine.kind` to Native, VM, Container or Cloud. Record guest limits separately in `machine.limits` including vCPUs, memory, disk and GPU access. Use `null` for unknown measurements. Never substitute client hardware for cloud resources.
- Compute `inputDigest` as SHA-256 of the sorted lowercase original image SHA-256 strings joined by a newline with no trailing newline. Keep duplicates. Record the exported file SHA-256 separately.
- Measure elapsed processing through export in seconds. Keep import, upload, queue and download times separate. Use bytes for final file size and GiB for peak resident memory. For comparisons, match the inputs, region, settings, cache state and resource limits. Repeat runs and retain each observation.
- Record square colour atlas widths in pixels in `atlases`. Count each covered texel centre once per atlas. Count UV islands by joining triangles across edges shared by exactly two faces with identical positions and UVs at both ends.
- Store world-space axis-aligned extents in X, Y, Z order in metres after applying scene transforms and unit conversion. Leave spans unknown if units are unspecified. Record axis convention and datums separately. Echo’s frame check compares the rotation to the east, up and south basis at the declared origin.

## Independent controls

Leave `reference` null until independent controls are available. Supply a `source` describing the held-out survey or measured landmarks and any available fields below. Evaluate the delivered model before fitting any corrective scale or rotation.

| Field | Measurement |
| --- | --- |
| `scaleErrorPercent` | 100 × (model baseline length / measured length − 1) |
| `headingErrorDegrees` | Absolute shortest bearing difference for the same directed horizontal baseline |
| `tiltErrorDegrees` | Angle between model up and independently measured vertical |
| `rmseMetres` | Root mean square 3D distance across held-out checkpoints in the same coordinate system and vertical datum |

The historical records use local run snapshots, export metadata and reconstructed host details. Echo registration counts use solved cameras. Apple counts use returned poses matched to input filenames. The Apple version comes from the USD creator metadata. Processing times include different output budgets and are individual observations.

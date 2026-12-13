# Optional Echo metadata in GLB

Echo can export a self-contained GLB with optional metadata in the root JSON object's `extras.echo`. Geometry, materials, textures and model-local coordinates are unchanged. This is application metadata, not a required glTF extension. Other viewers may ignore it.

Enable **Include Echo metadata in GLB** in the desktop Mesh export menu, or **Include Echo metadata** in the mobile Export GLB screen. CLI:

```sh
echo --project /path/to/project export mesh --format glb --output /path/to/new-folder --include-metadata
```

`--format glb-draco` also supports the option. It is off by default. Opting out removes an existing `extras.echo` block from the exported copy; unrelated extras are retained. Existing geographic sidecars remain available in desktop export packages. The source artifact is never changed.

## Version 1 contract

`extras.echo` contains:

| Field | Meaning |
| --- | --- |
| `format` | Always `echo-model-metadata`. |
| `schemaVersion` | `1`; importers must check the version. |
| `coordinateSpace` | `model-local`: coordinates are the exported mesh's coordinates before any importer-applied scene transform. |
| `frame` | Echo's reconstruction frame description. |
| `axisConvention` | `X east, Y up, Z south; right-handed` for referenced models; `Y up; right-handed` otherwise. |
| `units` | `metres` when physical scale is established by the geographic frame, otherwise `unknown`. |
| `scaleKnown` | Whether this export establishes physical scale. False does not mean the geometry is unusable. |
| `georeferenced` | Whether a geographic origin applies to these model coordinates. |
| `origin` | Optional `{ latitude, longitude, altitude?, altitudeDatum, uncertaintyMetres }`. Latitude/longitude use WGS84 degrees. Source altitude is in metres with the explicitly supplied datum; it is not necessarily absolute ellipsoidal elevation. Origin uncertainty is an input estimate, not measured model accuracy. |
| `verticalDatum` | The origin's elevation datum, or `unreferenced`. |
| `absoluteElevationKnown` | True only with an explicit WGS84 ellipsoidal origin height. This identifies the datum, not survey-grade accuracy. |
| `localToEcefRowMajor` | Optional 16-number row-major 4×4 matrix mapping `[x,y,z,1]` column vectors to WGS84 ECEF metres (EPSG:4978). Included only when `absoluteElevationKnown` is true. It maps original mesh coordinates; apply the inverse importer scene transform before using it on transformed scene points. |
| `provenance` | `{ projectId, runId, createdUtc? }`. `createdUtc` is the source run's ISO-8601 timestamp. No source photographs or camera poses are embedded. |
| `quality` | `{ selectedPhotographs, registeredPhotographs, triangleCount?, medianResidual?, residualUnit? }`. Triangle count describes the exported indexed triangle primitives. Residuals retain their stated units and do not measure absolute geographic accuracy. |
| `warnings` | Human-readable limitations; consumers should use the typed flags for logic. |

Optional fields may be omitted. Importers must validate finite numbers, matrix size, supported coordinate conventions and version; ignore unknown optional properties. A GLB without this block remains a valid importable model, with manual placement and unknown physical scale.

For a horizontally referenced model with unknown vertical datum, use `origin` and the East/Up/South convention for horizontal placement, respecting its labelled source altitude. Do not treat that altitude as EPSG:4979 or claim verified absolute elevation. Models with no verified scale or geographic origin omit the geographic transform and origin.

Store authored routes in stable model-local coordinates. Moving the model in a scene must move its routes consistently. If geometry is rescaled or reoriented, update the transform and scale metadata or invalidate geographic claims. Echo's edited copies discard embedded metadata and regenerate it on opt-in export; scale/rotation edits produce local, unreferenced copies. Quality for those transformed copies is not inherited as a fresh reconstruction measurement.

The GLB does not contain a hash of itself. Consumers may compute an external checksum or asset ID for provenance. The older `redpoint.georeference.json` sidecar is a separate contract tied to the exact GLB bytes: adding/removing metadata or compressing the GLB changes its checksum. Do not reuse that sidecar against a different file or bypass its identity check.

On mobile, enabling metadata shows selectable location/coordinate, project/run, quality, and notes groups with value previews. Unselected groups are omitted; `format` and `schemaVersion` remain. Consumers must treat absent placement or scale fields as unknown. Location and coordinate fields are selected together to keep their reference frame coherent.

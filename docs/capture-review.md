# Coverage strength and flight comparison

## Inspect reconstruction coverage

On macOS, open **More stage actions → Coverage strength**, or the **Coverage strength** tab in a saved run's quality report. Choose the dense cloud for recorded consistency values, or sparse observations for photo counts and viewing angles.

On iPhone or iPad, open **Coverage → Point-cloud density and confidence** from a saved result or processing stage. Open the Cloud stage to inspect saved dense-cloud confidence. Enable **On mesh** when a saved model is available, or **Highlight weak areas** to dim the strongest band.

The measures are deliberately separate:

- **Density** counts the saved preview samples in 3D cells, relative to the densest cell. It is affected by preview sampling and is not an accuracy estimate.
- **Photo count** and **Viewing angle** use recorded sparse-point observations. Two photos with nearly identical viewpoints provide less geometric separation than a wider pair.
- **Confidence** shows the saved dense-cloud consistency fraction: how many tested neighbouring views agreed. Older mobile previews may not contain this field. Unknown values remain gray.

The mesh overlay transfers nearby point evidence through bounded 3D cells. Gray means no nearby evidence; it does not prove a missing surface. The viewer cannot measure geometry that was never reconstructed. Rendered counts describe points or triangles, not percentages of physical surface area.

## Compare a planned flight with actual capture

Open **Flight plan vs actual** from the macOS File menu, a saved quality report, the mobile capture library, or a saved run's stages.

1. Import the plan as KML, KMZ, or DJI WPML. Indexed DJI waypoints are ordered within their own wayline; unrelated placemarks are not joined into invented flight paths.
2. Import an actual track as GPX, KML, or KMZ. Separate GPX segments stay separate. Native DJI flight-log binaries are not decoded; export a geographic track first.
3. Compare blue planned paths and boundaries with green actual paths. When a georeferenced reconstruction is supplied, its estimated camera centres can be shown as capture locations. These are not a continuous flight log.
4. Adjust the horizontal tolerance to inspect mean, 95th-percentile and maximum sampled offset, the fraction of actual samples near the plan, and the approximate length-weighted fraction of the plan near the actual track or capture locations.

Metrics describe horizontal proximity, not flight timing, height agreement, camera footprints or photographic completeness. Assessment is limited to local flights within 100 km, below 85° latitude, with up to 10,000 points per track. Up to 2,000 actual positions are sampled for offsets; at most 1,000 point markers per layer are drawn.

**Export → Comparison overlay (KMZ)** creates a ground-level map overlay. It does not create an executable drone mission. **Original plan / actual track (unchanged)** exports the imported bytes, retaining the original altitude reference, mission actions and other package contents. Imports are held in the open comparison view; keep or export the originals before closing it.

The geographic viewer supports points, lines, polygon outer boundaries and KML `gx:Track`. It does not render embedded 3D models, remote network links, image overlays or polygon holes; those remain in the unchanged original export. KMZ imports are bounded to 64 MB and XML contents to 24 MB total.

Format references: [KML reference](https://developers.google.com/kml/documentation/kmlreference), [DJI waylines](https://developer.dji.com/doc/cloud-api-tutorial/en/api-reference/dji-wpml/waylines-wpml.html).

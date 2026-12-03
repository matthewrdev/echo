# Echo.Projects

Owns project creation and editing, photo import and photo lifecycle operations. Project stores coordinate access to persistent manifests and run directories.

## Main classes

- [ProjectStoreFactory.Open](ProjectStoreFactory.cs) — bind project operations to a persistent project directory.
- [ProjectStore.Import](ProjectStore.cs) — deduplicate originals, read capture metadata and prepare processing/preview images.
- [ProjectStore.Load / Edit](ProjectStore.cs) — read and persist the project manifest; manage saved runs and photo membership.

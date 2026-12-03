# Echo.Export

Writes reconstruction products for other tools, including textured GLB, geographic data, 3D Tiles and LAS where the inputs permit them.

## Main classes

- [GlbWriter.Write](GlbWriter.cs) — serialize mesh geometry, UVs and photographic texture into GLB.
- [TilesetWriter](TilesetWriter.cs) — write the spatial hierarchy for 3D Tiles exports.
- [MeshExchangeWriter](MeshExchangeWriter.cs) — write supported mesh interchange formats.
- [MappingProductWriter / LasWriter](MappingProductWriter.cs) — produce geographic mapping products and [LAS point records](LasWriter.cs).

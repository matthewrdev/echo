# Echo.Texturing

Builds texture charts, packs them into an atlas, projects source photographs and corrects seams. Feature folders separate chart generation, layout, rasterization and seam processing.

## Main classes

- [TextureBaker.Bake](TextureBaker.cs) — coordinate layout, photographic correction, rasterization and atlas output.
- [TextureLayoutPlanner / TexturePatchBuilder](Layout/TextureLayoutPlanner.cs) — build [charts](Layout/TexturePatchBuilder.cs), assign resolution and validate UV layout.
- [TextureConformalMap.Solve](Charts/TextureConformalMap.cs) — parameterize non-planar charts using least-squares conformal maps.
- [TexturePatchPacker](Layout/TexturePatchPacker.cs) — pack chart bounds, refine silhouettes and fill atlas gaps.
- [TextureSeamLeveler](Seams/TextureSeamLeveler.cs) — estimate exposure and local seam corrections between source photographs.
- [TextureRasterizer.Paint](Rasterization/TextureRasterizer.cs) — project photographs into atlas texels and fill padding.

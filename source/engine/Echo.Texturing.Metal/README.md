# Echo.Texturing.Metal

Accelerates texture placement scoring on Metal. `TexturePlacement.metal` evaluates candidate masked placements. The C# packer owns chart order and atlas updates.

## Main classes

- [MetalTexturePlacementAccelerator](MetalTexturePlacementAccelerator.cs) — open the optional chart-placement backend.
- [MetalTexturePlacementSession](MetalTexturePlacementSession.cs) — score masked placements while the CPU packer owns atlas updates.

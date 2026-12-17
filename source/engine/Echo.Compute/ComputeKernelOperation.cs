namespace Echo.Compute;

internal static class ComputeKernelOperation
{
    public static ComputeOperation For(ComputeKernel kernel)
    {
        return kernel switch
        {
            ComputeKernel.GaussianHorizontal or ComputeKernel.GaussianVertical or ComputeKernel.ScaleExtrema => ComputeOperation.Features,
            ComputeKernel.DescriptorPairs or ComputeKernel.DescriptorLeft or ComputeKernel.DescriptorRight
                or ComputeKernel.DescriptorTiles or ComputeKernel.GuidedDescriptorTiles or ComputeKernel.PointDescriptorTiles
                or ComputeKernel.DescriptorTileLeft or ComputeKernel.DescriptorTileRight => ComputeOperation.Matching,
            ComputeKernel.EpipolarCandidates or ComputeKernel.EpipolarCounts or ComputeKernel.TriangulatePairs
                or ComputeKernel.EpipolarPartialCounts or ComputeKernel.EpipolarReduceCounts => ComputeOperation.Alignment,
            ComputeKernel.DepthFilter => ComputeOperation.Depth,
            ComputeKernel.CloudSupport => ComputeOperation.Cloud,
            ComputeKernel.FusionIntegrate or ComputeKernel.FusionRetainedCounts or ComputeKernel.FusionRetainedOffsets or ComputeKernel.FusionCompactResults => ComputeOperation.Fusion,
            ComputeKernel.VolumeCompactGroups or ComputeKernel.VolumeActiveCells or ComputeKernel.VolumeCompactOffsets or ComputeKernel.VolumeCompactCells
                or ComputeKernel.SurfaceVisibility or ComputeKernel.SurfaceOcclusion or ComputeKernel.VolumeIndex or ComputeKernel.VolumeCorners or ComputeKernel.SemanticProject
                or ComputeKernel.LodBoundaryClear or ComputeKernel.LodBoundaryCount or ComputeKernel.LodBoundaryMark => ComputeOperation.Mesh,
            ComputeKernel.SeamDiffuse or ComputeKernel.TextureProject or ComputeKernel.TexturePadding or ComputeKernel.UvWarmStart => ComputeOperation.Texture,
            _ => throw new ArgumentOutOfRangeException(nameof(kernel))
        };
    }
}

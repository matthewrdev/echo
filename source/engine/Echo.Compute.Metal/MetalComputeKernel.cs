namespace Echo.Compute.Metal;

internal static class MetalComputeKernel
{
    public static string Name(ComputeKernel kernel)
    {
        return kernel switch
        {
            ComputeKernel.DescriptorPairs => "descriptor_pairs",
            ComputeKernel.DescriptorLeft => "descriptor_left",
            ComputeKernel.DescriptorRight => "descriptor_right",
            ComputeKernel.GuidedDescriptorTiles => "guided_descriptor_tiles",
            ComputeKernel.PointDescriptorTiles => "descriptor_points",
            ComputeKernel.DescriptorTiles => "descriptor_tiles",
            ComputeKernel.DescriptorTileLeft => "descriptor_tile_left",
            ComputeKernel.DescriptorTileRight => "descriptor_tile_right",
            ComputeKernel.ScaleExtrema => "scale_extrema",
            ComputeKernel.GaussianHorizontal => "gaussian_horizontal",
            ComputeKernel.GaussianVertical => "gaussian_vertical",
            ComputeKernel.DepthFilter => "depth_filter",
            ComputeKernel.CloudSupport => "cloud_support",
            ComputeKernel.FusionRetainedCounts => "fusion_retained_counts",
            ComputeKernel.FusionRetainedOffsets => "fusion_retained_offsets",
            ComputeKernel.FusionCompactResults => "fusion_compact_results",
            ComputeKernel.FusionIntegrate => "fusion_integrate",
            ComputeKernel.VolumeActiveCells => "volume_active_cells",
            ComputeKernel.VolumeCompactOffsets => "volume_compact_offsets",
            ComputeKernel.VolumeCompactGroups => "volume_compact_groups",
            ComputeKernel.VolumeCompactCells => "volume_compact_cells",
            ComputeKernel.SurfaceOcclusion => "surface_occlusion",
            ComputeKernel.SurfaceVisibility => "surface_visibility",
            ComputeKernel.VolumeIndex => "volume_index",
            ComputeKernel.VolumeCorners => "volume_corners",
            ComputeKernel.SemanticProject => "semantic_project",
            ComputeKernel.SeamDiffuse => "seam_diffuse",
            ComputeKernel.TextureProject => "texture_project",
            ComputeKernel.TexturePadding => "texture_padding",
            ComputeKernel.EpipolarCandidates => "epipolar_candidates",
            ComputeKernel.EpipolarCounts => "epipolar_counts",
            ComputeKernel.EpipolarPartialCounts => "epipolar_partial_counts",
            ComputeKernel.EpipolarReduceCounts => "epipolar_reduce_counts",
            ComputeKernel.TriangulatePairs => "triangulate_pairs",
            ComputeKernel.UvWarmStart => "uv_warm_start",
            ComputeKernel.LodBoundaryClear => "lod_boundary_clear",
            ComputeKernel.LodBoundaryCount => "lod_boundary_count",
            ComputeKernel.LodBoundaryMark => "lod_boundary_mark",
            _ => throw new ArgumentOutOfRangeException(nameof(kernel))
        };
    }
}

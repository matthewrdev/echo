enum MobileAtlasCodingKeys: String, CodingKey {
    case semanticLabels, size, chartCount, gutterPixels, texelsPerWorldUnit, reusedIslandCount, sharedSwatchCount,
        layout
    case coverageFraction, baselineTexelsPerWorldUnit, reusedPatternIslandCount, sharedPatternCount
    case vegetationChartCount, vegetationTextureScale, seamEdges, meanSeamDifferenceBefore, meanSeamDifferenceAfter
}

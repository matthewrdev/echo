import Foundation

public struct PhoneProcessingSettings: Codable, Equatable, Sendable {
    public var localReconstruction = false
    public var photoLimit = 40
    public var imageDimension = 960
    public var featureLimit = 1000
    public var pairWindow = 4
    public var matchAllPairs = false
    public var smartLinking = true
    public var linkingMode: PhotoLinkingMode {
        get { matchAllPairs ? .exhaustive : smartLinking ? .smart : .sequential }
        set {
            matchAllPairs = newValue == .exhaustive
            smartLinking = newValue != .sequential
        }
    }
    public var matchRatioThreshold = 0.72
    public var matchDistanceThreshold = 0.65
    public var bundleIterations = 12
    public var depthWidth = 320
    public var depthPlanes = 32
    public var depthRefinementSamples = 3
    public var depthNeighbours = 2
    public var depthRangeAutomatic = true
    public var depthNear = 2.0
    public var depthFar = 100.0
    public var cloudNeighbours = 16
    public var cloudMinimumSupport = 2
    public var cloudDepthTolerance = 0.01
    public var cloudReprojectionTolerancePixels = 1.5
    public var cloudMinimumParallaxDegrees = 0.5
    public var fusionSamples = 200000
    public var fusionMemoryBudgetMb = 128
    public var fusionDetailMultiplier = 1.0
    public var fusionVoxelSize = 0.0
    public var fusionAllowCoarserResolution = true
    public var meshCompleteSurface = true
    public var faceLimit = 25000
    public var textureSize = 1024
    public var textureJpegQuality = 92
    public var textureSeamBlendPixels = 4
    public var textureColourEnhancement = 0.0
    public var textureChartFaces = 512
    public var textureChartAngle = 60.0
    public var textureGutter = 4
    public var maximumSeconds = 300

    public init() {}

    private enum CodingKeys: String, CodingKey {
        case localReconstruction, photoLimit, imageDimension, featureLimit, pairWindow, matchAllPairs, smartLinking,
            matchRatioThreshold,
            matchDistanceThreshold, bundleIterations, depthWidth, depthPlanes, depthRefinementSamples, depthNeighbours,
            depthRangeAutomatic, depthNear, depthFar, cloudNeighbours, cloudMinimumSupport, cloudDepthTolerance,
            cloudReprojectionTolerancePixels, cloudMinimumParallaxDegrees, fusionSamples, fusionMemoryBudgetMb,
            fusionDetailMultiplier, fusionVoxelSize, fusionAllowCoarserResolution, meshCompleteSurface, faceLimit,
            textureSize,
            textureJpegQuality, textureSeamBlendPixels, textureColourEnhancement, textureChartFaces, textureChartAngle,
            textureGutter, maximumSeconds
    }

    public init(from decoder: Decoder) throws {
        self.init()
        let values = try decoder.container(keyedBy: CodingKeys.self)
        localReconstruction = try values.decodeIfPresent(Bool.self, forKey: .localReconstruction) ?? false
        photoLimit = try values.decodeIfPresent(Int.self, forKey: .photoLimit) ?? photoLimit
        imageDimension = try values.decodeIfPresent(Int.self, forKey: .imageDimension) ?? imageDimension
        featureLimit = try values.decodeIfPresent(Int.self, forKey: .featureLimit) ?? featureLimit
        pairWindow = try values.decodeIfPresent(Int.self, forKey: .pairWindow) ?? pairWindow
        smartLinking = try values.decodeIfPresent(Bool.self, forKey: .smartLinking) ?? true
        matchAllPairs = try values.decodeIfPresent(Bool.self, forKey: .matchAllPairs) ?? matchAllPairs
        matchRatioThreshold =
            try values.decodeIfPresent(Double.self, forKey: .matchRatioThreshold) ?? matchRatioThreshold
        matchDistanceThreshold =
            try values.decodeIfPresent(Double.self, forKey: .matchDistanceThreshold) ?? matchDistanceThreshold
        bundleIterations = try values.decodeIfPresent(Int.self, forKey: .bundleIterations) ?? bundleIterations
        depthWidth = try values.decodeIfPresent(Int.self, forKey: .depthWidth) ?? depthWidth
        depthPlanes = try values.decodeIfPresent(Int.self, forKey: .depthPlanes) ?? depthPlanes
        depthRefinementSamples =
            try values.decodeIfPresent(Int.self, forKey: .depthRefinementSamples) ?? depthRefinementSamples
        depthNeighbours = try values.decodeIfPresent(Int.self, forKey: .depthNeighbours) ?? depthNeighbours
        depthRangeAutomatic = try values.decodeIfPresent(Bool.self, forKey: .depthRangeAutomatic) ?? depthRangeAutomatic
        depthNear = try values.decodeIfPresent(Double.self, forKey: .depthNear) ?? depthNear
        depthFar = try values.decodeIfPresent(Double.self, forKey: .depthFar) ?? depthFar
        cloudNeighbours = try values.decodeIfPresent(Int.self, forKey: .cloudNeighbours) ?? cloudNeighbours
        cloudMinimumSupport = try values.decodeIfPresent(Int.self, forKey: .cloudMinimumSupport) ?? cloudMinimumSupport
        cloudDepthTolerance =
            try values.decodeIfPresent(Double.self, forKey: .cloudDepthTolerance) ?? cloudDepthTolerance
        cloudReprojectionTolerancePixels =
            try values.decodeIfPresent(Double.self, forKey: .cloudReprojectionTolerancePixels)
            ?? cloudReprojectionTolerancePixels
        cloudMinimumParallaxDegrees =
            try values.decodeIfPresent(Double.self, forKey: .cloudMinimumParallaxDegrees) ?? cloudMinimumParallaxDegrees
        fusionSamples = try values.decodeIfPresent(Int.self, forKey: .fusionSamples) ?? fusionSamples
        fusionMemoryBudgetMb =
            try values.decodeIfPresent(Int.self, forKey: .fusionMemoryBudgetMb) ?? fusionMemoryBudgetMb
        fusionDetailMultiplier =
            try values.decodeIfPresent(Double.self, forKey: .fusionDetailMultiplier) ?? fusionDetailMultiplier
        fusionVoxelSize = try values.decodeIfPresent(Double.self, forKey: .fusionVoxelSize) ?? fusionVoxelSize
        fusionAllowCoarserResolution =
            try values.decodeIfPresent(Bool.self, forKey: .fusionAllowCoarserResolution) ?? fusionAllowCoarserResolution
        meshCompleteSurface = try values.decodeIfPresent(Bool.self, forKey: .meshCompleteSurface) ?? true
        faceLimit = try values.decodeIfPresent(Int.self, forKey: .faceLimit) ?? faceLimit
        textureSize = try values.decodeIfPresent(Int.self, forKey: .textureSize) ?? textureSize
        textureJpegQuality = try values.decodeIfPresent(Int.self, forKey: .textureJpegQuality) ?? textureJpegQuality
        textureSeamBlendPixels =
            try values.decodeIfPresent(Int.self, forKey: .textureSeamBlendPixels) ?? textureSeamBlendPixels
        textureColourEnhancement =
            try values.decodeIfPresent(Double.self, forKey: .textureColourEnhancement) ?? textureColourEnhancement
        textureChartFaces = try values.decodeIfPresent(Int.self, forKey: .textureChartFaces) ?? textureChartFaces
        textureChartAngle = try values.decodeIfPresent(Double.self, forKey: .textureChartAngle) ?? textureChartAngle
        textureGutter = try values.decodeIfPresent(Int.self, forKey: .textureGutter) ?? textureGutter
        maximumSeconds = try values.decodeIfPresent(Int.self, forKey: .maximumSeconds) ?? maximumSeconds
    }

    public func boundedForMobileRun() -> Self {
        var value = self
        value.textureSize = min(value.textureSize, 2048)
        return value
    }

    public static func preset(_ name: String) -> Self {
        var value = Self()
        if name == "Medium" || name == "Balanced" {
            value.cloudNeighbours = 24
            value.photoLimit = 75
            value.imageDimension = 1440
            value.featureLimit = 2000
            value.pairWindow = 6
            value.bundleIterations = 20
            value.depthWidth = 480
            value.depthPlanes = 64
            value.depthRefinementSamples = 5
            value.depthNeighbours = 3
            value.faceLimit = 100000
            value.textureSize = 2048
            value.fusionSamples = 600000
            value.maximumSeconds = 900
        }
        if name == "High" {
            value.cloudNeighbours = 32
            value.photoLimit = 110
            value.imageDimension = 1920
            value.featureLimit = 3000
            value.pairWindow = 8
            value.bundleIterations = 30
            value.depthWidth = 640
            value.depthPlanes = 64
            value.depthRefinementSamples = 7
            value.depthNeighbours = 4
            value.faceLimit = 150000
            value.textureSize = 2048
            value.fusionSamples = 800000
            value.fusionMemoryBudgetMb = 256
            value.maximumSeconds = 1200
        }
        if name == "Ultra" || name == "Detailed" {
            value.cloudNeighbours = 48
            value.photoLimit = 150
            value.imageDimension = 1920
            value.featureLimit = 4000
            value.pairWindow = 12
            value.bundleIterations = 50
            value.depthWidth = 640
            value.depthPlanes = 96
            value.depthRefinementSamples = 9
            value.depthNeighbours = 5
            value.faceLimit = 250000
            value.textureSize = 2048
            value.fusionSamples = 1_000_000
            value.fusionMemoryBudgetMb = 256
            value.textureJpegQuality = 98
            value.textureSeamBlendPixels = 8
            value.maximumSeconds = 1800
        }
        return value
    }

    public mutating func applyPreset(_ name: String, stage: String? = nil) {
        let value = Self.preset(name)
        if let stage {
            switch stage {
            case "features":
                imageDimension = value.imageDimension
                featureLimit = value.featureLimit
            case "matching":
                pairWindow = value.pairWindow
                linkingMode = value.linkingMode
                matchRatioThreshold = value.matchRatioThreshold
                matchDistanceThreshold = value.matchDistanceThreshold
            case "alignment":
                bundleIterations = value.bundleIterations
            case "depth":
                depthWidth = value.depthWidth
                depthPlanes = value.depthPlanes
                depthRefinementSamples = value.depthRefinementSamples
                depthNeighbours = value.depthNeighbours
                depthRangeAutomatic = value.depthRangeAutomatic
                depthNear = value.depthNear
                depthFar = value.depthFar
            case "cloud":
                cloudNeighbours = value.cloudNeighbours
                cloudMinimumSupport = value.cloudMinimumSupport
                cloudDepthTolerance = value.cloudDepthTolerance
                cloudReprojectionTolerancePixels = value.cloudReprojectionTolerancePixels
                cloudMinimumParallaxDegrees = value.cloudMinimumParallaxDegrees
            case "fusion":
                fusionSamples = value.fusionSamples
                fusionMemoryBudgetMb = value.fusionMemoryBudgetMb
                fusionDetailMultiplier = value.fusionDetailMultiplier
                fusionVoxelSize = value.fusionVoxelSize
                fusionAllowCoarserResolution = value.fusionAllowCoarserResolution
            case "mesh":
                faceLimit = value.faceLimit
            case "texture":
                textureSize = value.textureSize
                textureJpegQuality = value.textureJpegQuality
                textureSeamBlendPixels = value.textureSeamBlendPixels
                textureColourEnhancement = value.textureColourEnhancement
                textureChartFaces = value.textureChartFaces
                textureChartAngle = value.textureChartAngle
                textureGutter = value.textureGutter
            default: break
            }
        } else {
            let budget = maximumSeconds
            let local = localReconstruction
            self = value
            localReconstruction = local
            maximumSeconds = max(budget, value.maximumSeconds)
        }
    }

    public mutating func applyQuickModel() {
        let budget = photoLimit
        let local = localReconstruction
        let timeLimit = maximumSeconds
        self = Self()
        photoLimit = budget
        localReconstruction = local
        maximumSeconds = timeLimit
        imageDimension = 1920
        featureLimit = 4000
        pairWindow = 12
        bundleIterations = 30
        faceLimit = 50000
    }

    public func qualityName(stage: String? = nil) -> String {
        for name in ["Low", "Medium", "High", "Ultra"] {
            var candidate = self
            candidate.applyPreset(name, stage: stage)
            candidate.maximumSeconds = maximumSeconds
            if candidate == self { return name }
        }
        return "Custom"
    }
}

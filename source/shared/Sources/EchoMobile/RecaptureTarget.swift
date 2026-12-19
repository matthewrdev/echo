import Foundation
import simd

public struct RecaptureTarget: Identifiable, Sendable, Encodable {
    public let id: Int
    public let frame: String
    public let pointCount: Int
    public let minimum: SIMD3<Double>
    public let maximum: SIMD3<Double>
    public let centre: SIMD3<Double>
    public let medianAngleDegrees: Double
    public let referenceIDs: [String]
    public let references: [URL]
    public let referencePosition: SIMD3<Double>
    public let suggestedAngleDegrees: Double
    public let illustrativeCameraPosition: SIMD3<Double>
    public let cameraDirection: SIMD3<Double>
    public let note = "Illustrative camera geometry only. Visibility, access and terrain have not been evaluated."

    static func clusters(_ samples: [PhotoSupportSample], review: DesktopReview, urls: [String: URL]) -> [Self] {
        guard !samples.isEmpty else { return [] }
        var cameras: [String: SIMD3<Double>] = [:]
        for camera in review.cameras where camera.centre.count == 3 && camera.centre.allSatisfy(\.isFinite) {
            cameras[camera.id] = SIMD3(camera.centre)
        }
        let registered = Set(review.photos.filter(\.placed).map(\.id))
        let available = urls.filter { registered.contains($0.key) && cameras[$0.key] != nil }
        var ranges: [Double] = []
        var candidates: [PhotoSupportSample] = []
        for sample in samples {
            let valid = sample.photoIDs.filter { id in
                guard let camera = cameras[id] else { return false }
                let distance = simd_distance(camera, sample.position)
                return distance.isFinite && distance > 1e-8
            }
            guard valid.count >= 2, let reference = valid.first(where: { available[$0] != nil }),
                let camera = cameras[reference]
            else { continue }
            ranges.append(simd_distance(camera, sample.position))
            candidates.append(sample)
        }
        guard !ranges.isEmpty else { return [] }
        ranges.sort()
        // Five percent of the median camera range is independent of reconstruction scale.
        // Merge adjacent cells around the densest seed without chaining across a whole surface.
        let edge = ranges[ranges.count / 2] * 0.05
        var cells: [SIMD3<Int>: [PhotoSupportSample]] = [:]
        for sample in candidates {
            let key = sample.position / edge
            guard max(abs(key.x), abs(key.y), abs(key.z)) < Double(Int.max) else { continue }
            cells[SIMD3(Int(floor(key.x)), Int(floor(key.y)), Int(floor(key.z))), default: []].append(sample)
        }
        let seeds = cells.keys.sorted { lhs, rhs in
            let a = cells[lhs]!
            let b = cells[rhs]!
            return a.count == b.count ? a[0].id < b[0].id : a.count > b.count
        }
        var groups: [[PhotoSupportSample]] = []
        for seed in seeds where cells[seed] != nil {
            var group: [PhotoSupportSample] = []
            for x in -1...1 {
                for y in -1...1 {
                    for z in -1...1 {
                        let key = seed &+ SIMD3(x, y, z)
                        if let nearby = cells.removeValue(forKey: key) { group += nearby }
                    }
                }
            }
            groups.append(group)
        }
        let ranked = groups.sorted { a, b in
            a.count == b.count ? a[0].id < b[0].id : a.count > b.count
        }
        var targets: [Self] = []
        for group in ranked {
            if let target = Self(group: group, frame: review.frame, cameras: cameras, urls: available) {
                targets.append(target)
                if targets.count == 6 { break }
            }
        }
        return targets
    }

    private init?(group: [PhotoSupportSample], frame: String, cameras: [String: SIMD3<Double>], urls: [String: URL]) {
        var frequencies: [String: Int] = [:]
        var lower = group[0].position
        var upper = lower
        var sum = SIMD3<Double>.zero
        for sample in group {
            lower = simd_min(lower, sample.position)
            upper = simd_max(upper, sample.position)
            sum += sample.position
            for id in sample.photoIDs { frequencies[id, default: 0] += 1 }
        }
        let target = sum / Double(group.count)
        let ranked = frequencies.keys.filter { id in
            guard let camera = cameras[id], urls[id] != nil else { return false }
            let range = simd_distance(camera, target)
            return range > 1e-8 && range.isFinite
        }.sorted { a, b in
            frequencies[a] == frequencies[b] ? a < b : frequencies[a]! > frequencies[b]!
        }
        guard let reference = ranked.first, let camera = cameras[reference] else { return nil }
        let ray = camera - target
        let direction = simd_normalize(ray)
        let axis = abs(direction.y) < 0.95 ? SIMD3<Double>(0, 1, 0) : SIMD3<Double>(1, 0, 0)
        let side = simd_normalize(simd_cross(axis, direction))
        // Prefer the side opposite existing observations, keeping the reference distance.
        let bias = frequencies.keys.sorted().reduce(0.0) { value, key in
            guard let camera = cameras[key], simd_distance(camera, target) > 1e-8 else { return value }
            return value + simd_dot(side, simd_normalize(camera - target))
        }
        let angle = 25.0
        let radians = angle * .pi / 180
        let outward = direction * cos(radians) + side * (bias > 0 ? -sin(radians) : sin(radians))
        let angles = group.map(\.angleDegrees).sorted()
        self.id = group[0].id
        self.frame = frame
        self.pointCount = group.count
        self.minimum = lower
        self.maximum = upper
        self.centre = target
        self.medianAngleDegrees = (angles[(angles.count - 1) / 2] + angles[angles.count / 2]) / 2
        self.referenceIDs = Array(ranked.prefix(3))
        self.references = referenceIDs.compactMap { urls[$0] }
        self.referencePosition = camera
        self.suggestedAngleDegrees = angle
        self.illustrativeCameraPosition = target + outward * simd_length(ray)
        self.cameraDirection = -outward
    }
}

import simd

final class SurveyTree {
    let low: SIMD3<Double>
    let high: SIMD3<Double>
    let range: Range<Int>
    let left: SurveyTree?
    let right: SurveyTree?

    init(_ faces: inout [SurveyTriangle], range: Range<Int>, depth: Int = 0) throws {
        try Task.checkCancellation()
        self.range = range
        var lo = SIMD3<Double>(repeating: .infinity)
        var hi = -lo
        for i in range {
            let face = faces[i]
            lo = simd_min(lo, simd_min(face.a, simd_min(face.b, face.c)))
            hi = simd_max(hi, simd_max(face.a, simd_max(face.b, face.c)))
        }
        low = lo
        high = hi
        guard range.count > 8, depth < 40 else {
            left = nil
            right = nil
            return
        }
        let span = hi - lo
        let axis = span.x >= max(span.y, span.z) ? 0 : (span.y >= span.z ? 1 : 2)
        let middle = (lo[axis] + hi[axis]) / 2
        var split = faces[range].partition { $0.centre[axis] >= middle }
        if split == range.upperBound || split == range.lowerBound { split = range.lowerBound + range.count / 2 }
        left = try SurveyTree(&faces, range: range.lowerBound..<split, depth: depth + 1)
        right = try SurveyTree(&faces, range: split..<range.upperBound, depth: depth + 1)
    }

    func within(_ radiusSquared: Double, of point: SIMD3<Double>, faces: [SurveyTriangle]) -> Bool {
        let nearest = simd_max(low, simd_min(high, point))
        guard simd_length_squared(nearest - point) <= radiusSquared else { return false }
        if let left, let right {
            return left.within(radiusSquared, of: point, faces: faces)
                || right.within(radiusSquared, of: point, faces: faces)
        }
        return range.contains { faces[$0].distanceSquared(to: point) <= radiusSquared }
    }

    func blocked(_ point: SIMD3<Double>, sun: SIMD3<Double>, faces: [SurveyTriangle]) -> Bool {
        var start = 0.0
        var end = Double.infinity
        for axis in 0..<3 {
            if sun[axis] == 0 {
                if point[axis] < low[axis] || point[axis] > high[axis] { return false }
                continue
            }
            let u = (low[axis] - point[axis]) / sun[axis]
            let v = (high[axis] - point[axis]) / sun[axis]
            start = max(start, min(u, v))
            end = min(end, max(u, v))
            if end < start { return false }
        }
        if let left, let right {
            return left.blocked(point, sun: sun, faces: faces) || right.blocked(point, sun: sun, faces: faces)
        }
        return range.contains { faces[$0].blocks(from: point, toward: sun) }
    }
}

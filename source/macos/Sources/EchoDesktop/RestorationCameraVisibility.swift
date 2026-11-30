import SceneKit
import simd

struct RestorationCameraVisibility {
    func cameras(at point: SCNVector3, data: CameraInspectionData, artifact: SCNNode) -> [String] {
        data.cameraOrder.filter { canRestore(point, from: $0, data: data, artifact: artifact) }
    }

    func canRestore(_ point: SCNVector3, from id: String, data: CameraInspectionData, artifact: SCNNode) -> Bool {
        guard let photo = data.photos[id], photo.enabled, !photo.isDiscarded,
            let frustum = data.frustums[id]
        else { return false }
        let target = SIMD3<Double>(point.x, point.y, point.z)
        let delta = target - frustum.centre
        let depth = simd_dot(frustum.forward, delta)
        guard depth > 1e-8 else { return false }
        let x = (simd_dot(frustum.right, delta) / (depth * frustum.halfWidth) + 1) * Double(photo.width) / 2
        let y = (simd_dot(frustum.down, delta) / (depth * frustum.halfHeight) + 1) * Double(photo.height) / 2
        // Match the restoration baker's bilinear sampling border.
        let insideX = x >= 1 && x < Double(photo.width) - 2
        let insideY = y >= 1 && y < Double(photo.height) - 2
        guard insideX, insideY else { return false }
        // A point cloud cannot establish surface occlusion or a usable face angle.
        if artifact.geometry?.elements.first?.primitiveType == .point { return false }

        let distance = simd_length(delta)
        let tolerance = max(0.000001, distance * 0.0000001)
        let end = target + delta / distance * tolerance
        let startPoint = SCNVector3(frustum.centre.x, frustum.centre.y, frustum.centre.z)
        let endPoint = SCNVector3(end.x, end.y, end.z)
        guard
            let hit = artifact.hitTestWithSegment(
                from: artifact.convertPosition(startPoint, from: nil),
                to: artifact.convertPosition(endPoint, from: nil),
                options: [
                    SCNHitTestOption.backFaceCulling.rawValue: false,
                    SCNHitTestOption.searchMode.rawValue: SCNHitTestSearchMode.closest.rawValue,
                ]
            ).first
        else { return false }
        let position = hit.worldCoordinates
        let normal = hit.worldNormal
        let hitPoint = SIMD3<Double>(position.x, position.y, position.z)
        let facing = abs(simd_dot(SIMD3<Double>(normal.x, normal.y, normal.z), delta / distance))
        return simd_length(hitPoint - target) <= tolerance * 2 && facing >= 0.2
    }
}

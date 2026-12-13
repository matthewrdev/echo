import Foundation

public struct MeshEditHistory {
    private var past: [MeshEditState] = []
    private var future: [MeshEditState] = []
    private let maximumBytes: Int
    public private(set) var restoredCoordinatesChanged = false
    public var canUndo: Bool { !past.isEmpty }
    public var canRedo: Bool { !future.isEmpty }

    public init(maximumBytes: Int = 128 * 1024 * 1024) {
        self.maximumBytes = max(0, maximumBytes)
    }

    public mutating func record(_ mesh: MobileMesh, coordinatesChanged: Bool = false) {
        future = []
        past.append(MeshEditState(mesh: mesh, coordinatesChanged: coordinatesChanged))
        trim()
    }

    public mutating func undo(current: MobileMesh, coordinatesChanged: Bool = false) -> MobileMesh? {
        guard let mesh = past.popLast() else { return nil }
        future.append(MeshEditState(mesh: current, coordinatesChanged: coordinatesChanged))
        trim()
        restoredCoordinatesChanged = mesh.coordinatesChanged
        return mesh.mesh
    }

    public mutating func redo(current: MobileMesh, coordinatesChanged: Bool = false) -> MobileMesh? {
        guard let mesh = future.popLast() else { return nil }
        past.append(MeshEditState(mesh: current, coordinatesChanged: coordinatesChanged))
        trim()
        restoredCoordinatesChanged = mesh.coordinatesChanged
        return mesh.mesh
    }

    private mutating func trim() {
        func bytes(_ meshes: [MeshEditState]) -> Int {
            meshes.reduce(0) {
                $0 + $1.mesh.positions.count + $1.mesh.indices.count + $1.mesh.textureCoordinates.count
                    + $1.mesh.texture.count
            }
        }
        while bytes(past) + bytes(future) > maximumBytes {
            if !past.isEmpty { past.removeFirst() } else if !future.isEmpty { future.removeFirst() } else { break }
        }
    }
}

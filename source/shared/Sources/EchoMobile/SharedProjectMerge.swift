import Foundation

public struct SharedProjectMerge {
    public let changes: SharedProjectChanges
    public let pending: [String: [String]]
    public let copies: [String: String]

    public init(
        local: CaptureOutputs, remote: SharedProjectSnapshot, track: PlannedTrack?, resolutions: [String: Bool] = [:]
    )
        throws
    {
        let base = local.baseline
        if let base, base.projectId != remote.projectId {
            throw MobileError("This capture is linked to another Mac project.")
        }
        var changes = SharedProjectChanges(projectId: remote.projectId, revision: remote.revision)
        var copies: [String: String] = [:]
        if track != remote.track {
            let phoneChanged = track != base?.track
            let macChanged = remote.track != base?.track
            let removing = base?.track != nil && (track == nil || remote.track == nil)
            let needsChoice = removing || (phoneChanged && macChanged)
            let key = "planned track (Mac: \(remote.track?.name ?? "removed"), iPhone: \(track?.name ?? "removed"))"
            if needsChoice && resolutions[key] == nil {
                throw SharedSettingsConflict(key: key)
            }
            if needsChoice ? resolutions[key] == true : phoneChanged {
                changes.expectedTrackVersion = remote.trackVersion
                changes.track = track
            }
        }
        if let base {
            var settings = remote.settings
            for key in Set(base.settings.keys).union(local.settings.keys)
            where local.settings[key] != base.settings[key] {
                if remote.settings[key] != base.settings[key], remote.settings[key] != local.settings[key] {
                    guard let preferPhone = resolutions[key] else { throw SharedSettingsConflict(key: key) }
                    if !preferPhone { continue }
                }
                settings[key] = local.settings[key]
            }
            if settings != remote.settings { changes.settings = settings }
        }
        let remoteIDs = Set(remote.polygons.map(\.id))
        let previousIDs = Set(base?.polygons.map(\.id) ?? [])
        let referenced = Set(
            local.outputs.flatMap { output in
                (output.geoPolygonIds ?? []) + output.filters.flatMap(\.polygonIds)
            })
        changes.newPolygons = local.polygons.filter {
            referenced.contains($0.id) && !previousIDs.contains($0.id) && !remoteIDs.contains($0.id)
        }
        let available = Set(remote.imageIds)
        var pending: [String: [String]] = [:]
        for var output in local.outputs {
            let previous = base?.outputs.first { $0.id == output.id }
            let desktop = remote.outputs.first { $0.id == output.id }
            if base == nil, let overrides = output.settings {
                output.settings = remote.settings.merging(overrides) { _, phone in phone }
            }
            if output == previous || output == desktop { continue }
            var missing: [String] = []
            if let ids = output.imageIds {
                missing = ids.filter { !available.contains($0) }
                output.imageIds = ids.filter { available.contains($0) }
            }
            if output == previous || output == desktop {
                if !missing.isEmpty, desktop?.imageIds != nil { pending[output.id] = missing }
                continue
            }
            if desktop != previous {
                let original = output.id
                output.name += " (iPhone)"
                // A previous PUT may have succeeded before the connection dropped.
                if let existing = remote.outputs.first(where: { candidate in
                    var copy = output
                    copy.id = candidate.id
                    return candidate != desktop && copy == candidate
                }) {
                    copies[original] = existing.id
                    if !missing.isEmpty { pending[existing.id] = missing }
                    continue
                }
                output.id = UUID().uuidString
                copies[original] = output.id
            }
            if !missing.isEmpty { pending[output.id] = missing }
            changes.outputs.append(output)
        }
        self.pending = pending
        self.changes = changes
        self.copies = copies
    }
}

import SwiftUI

public struct PhotoLinkingTraceView: View {
    let trace: PhotoLinkingTrace
    @State private var query = ""
    @State private var spatialOnly = false

    public init(trace: PhotoLinkingTrace) {
        self.trace = trace
    }

    private func name(_ id: String) -> String {
        guard let name = trace.photos[id], !name.isEmpty else { return id }
        return name
    }

    private var results: [PhotoLink] {
        trace.pairs.filter { pair in
            if spatialOnly {
                let spatial = pair.reasons.contains("gps") || pair.reasons.contains("frustum")
                let inside = pair.sequenceGap.map { $0 <= trace.sequenceWindow } ?? pair.reasons.contains("sequence")
                if !spatial || inside { return false }
            }
            return query.isEmpty || name(pair.a).localizedCaseInsensitiveContains(query)
                || name(pair.b).localizedCaseInsensitiveContains(query)
                || pair.selection.localizedCaseInsensitiveContains(query)
        }
    }

    public var body: some View {
        let links = results
        VStack(alignment: .leading, spacing: 10) {
            Text(
                "\(trace.mode.capitalized) · \(trace.photos.count) photos · \(links.count) of \(trace.pairs.count) pairs"
            )
            .font(.headline)
            if trace.mode == "smart" {
                Text(
                    "Up to \(trace.overlappingViews) overlapping views, \(trace.gpsNeighbours) GPS neighbours and a sequence window of \(trace.sequenceWindow)."
                )
                .font(.caption).foregroundStyle(.secondary)
                Toggle("Spatial pairs outside the sequence window", isOn: $spatialOnly)
            }
            TextField("Filter by photo or reason", text: $query).textFieldStyle(.roundedBorder)
            List(links) { pair in
                VStack(alignment: .leading, spacing: 4) {
                    Text("\(name(pair.a)) ↔ \(name(pair.b))").font(.headline)
                    Text(pair.selection).foregroundStyle(.secondary)
                    if let distance = pair.distanceMetres {
                        HStack {
                            Text("\(distance, specifier: "%.1f") m")
                            if let score = pair.overlapScore {
                                Text("Overlap score \(score, specifier: "%.2f")")
                            }
                            if let gap = pair.sequenceGap {
                                Text("Gap \(gap)")
                            }
                        }.font(.caption).foregroundStyle(.secondary)
                    }
                    Text(
                        "\(pair.matches) matches · "
                            + (pair.inliers.map { "\($0) geometric inliers" } ?? "Geometry unchecked")
                    )
                    .monospacedDigit()
                }.font(.callout).padding(.vertical, 3)
            }
        }.padding()
    }
}

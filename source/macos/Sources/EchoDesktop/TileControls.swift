import SwiftUI

struct TileControls: View {
    @ObservedObject var lod: TileScene

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Picker("Scene graph level", selection: $lod.level) {
                Text("Automatic").tag(-1)
                Text("0 · Overview").tag(0)
                if lod.manifest.root.maximumLevel > 0 {
                    ForEach(1...lod.manifest.root.maximumLevel, id: \.self) { level in
                        Text("\(level)").tag(level)
                    }
                }
            }.accessibilityIdentifier("viewer.lod.level")
            HStack {
                Button("Previous level", systemImage: "chevron.left") { lod.level -= 1 }
                    .labelStyle(.iconOnly).help("Previous Scene graph level")
                    .disabled(lod.level <= 0)
                Button("Next level", systemImage: "chevron.right") { lod.level += 1 }
                    .labelStyle(.iconOnly).help("Next Scene graph level")
                    .disabled(lod.level >= lod.manifest.root.maximumLevel)
                Toggle("Tile bounds", isOn: $lod.showBounds)
                    .accessibilityIdentifier("viewer.lod.bounds")
            }
            if lod.showBounds {
                Toggle("Show entire hierarchy", isOn: $lod.showAllBounds)
                HStack {
                    ForEach(0...lod.manifest.root.maximumLevel, id: \.self) { level in
                        Label("\(level)", systemImage: "square")
                            .foregroundStyle(Color(nsColor: TileBounds().colour(level: level)))
                    }
                }.accessibilityLabel("Bounding box colours by LOD level")
            }
            if lod.level == -1 {
                HStack {
                    Text("Detail threshold")
                    Slider(value: $lod.targetPixels, in: 2...24, step: 1)
                    Text("\(Int(lod.targetPixels)) px").monospacedDigit()
                }.help("Lower thresholds switch to finer tiles sooner")
            }
            Text(
                "\(lod.activeTiles.count) active tiles · \(lod.triangles.formatted()) triangles\(lod.loading ? " · Loading…" : "")"
            )
            .monospacedDigit()
            Text(lod.activeTiles.joined(separator: ", "))
                .lineLimit(2).help(lod.activeTiles.joined(separator: ", ")).textSelection(.enabled)
            if let error = lod.error {
                Text(error).foregroundStyle(.orange)
                Button("Retry loading tiles") { lod.retry() }
            }
        }
        .font(.caption).padding(10).frame(width: 320)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
    }
}

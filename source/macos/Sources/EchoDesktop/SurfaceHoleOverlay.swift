import EchoRendering
import SwiftUI

struct SurfaceHoleOverlay: View {
    let holes: [SurfaceHole]
    let metric: Bool
    let controller: SceneViewportController
    @State private var selected: Int?

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(spacing: 6) {
                Circle().strokeBorder(.orange, lineWidth: 2.5).frame(width: 11, height: 11)
                Text(
                    holes.isEmpty
                        ? "No interior holes"
                        : "\(holes.count.formatted()) interior \(holes.count == 1 ? "hole" : "holes")"
                )
                .fontWeight(.semibold)
            }
            Text("Main surface · outer edges excluded").foregroundStyle(.secondary)
            if let selected, holes.indices.contains(selected) {
                let hole = holes[selected]
                Text("Hole \(selected + 1) · \(hole.edges.count) edges")
                Text(
                    "Projected area ≈ \(hole.projectedArea.formatted(.number.precision(.significantDigits(3)))) \(metric ? "m²" : "units²")"
                )
                HStack {
                    Button("Previous hole", systemImage: "chevron.left") { focus(selected - 1) }
                        .disabled(selected == 0)
                    Button("Next hole", systemImage: "chevron.right") { focus(selected + 1) }
                        .disabled(selected + 1 >= holes.count)
                    Button("Overview", systemImage: "arrow.up.left.and.arrow.down.right") {
                        self.selected = nil
                        controller.reset()
                    }
                }
                .labelStyle(.iconOnly)
            } else if !holes.isEmpty {
                Button(holes.count == 1 ? "Focus hole" : "Focus largest hole") { focus(0) }
                    .accessibilityIdentifier("holes.focusLargest")
            }
        }
        .controlSize(.small)
        .font(.caption.monospacedDigit())
        .padding(10)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
        .padding(10)
        .help(
            "Orange outlines mark openings in the main mesh. Step through them in descending order of projected area.")
    }

    private func focus(_ index: Int) {
        guard holes.indices.contains(index) else { return }
        selected = index
        controller.focus(on: holes[index])
    }
}

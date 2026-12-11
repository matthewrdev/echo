import SwiftUI

struct CaptureEmptyStateView: View {
    let addCapture: () -> Void

    var body: some View {
        VStack(spacing: 16) {
            Image(systemName: "camera")
                .font(.system(size: 36)).foregroundStyle(.secondary)
                .accessibilityHidden(true)
            Text("Your first capture").font(.headline)
            Text("Photograph your subject from overlapping angles.")
                .foregroundStyle(.secondary).multilineTextAlignment(.center)
            Button(action: addCapture) {
                Label("Add a capture", systemImage: "plus")
                    .labelStyle(.titleAndIcon)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.regular)
            .fixedSize(horizontal: true, vertical: true)
            .accessibilityIdentifier("add-first-capture")
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 24)
    }
}

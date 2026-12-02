import SwiftUI

struct ModelLodExportView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var triangleBudgets = "10000,50000,200000"

    private var validBudgets: Bool {
        let parts = triangleBudgets.split(separator: ",", omittingEmptySubsequences: false)
        guard (1...8).contains(parts.count) else { return false }
        var previous = 0
        for part in parts {
            guard let budget = Int(part.trimmingCharacters(in: .whitespaces)), budget >= 4, budget > previous,
                budget <= Int(Int32.max)
            else { return false }
            previous = budget
        }
        return true
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            TextField("Triangle budgets", text: $triangleBudgets)
                .textFieldStyle(.roundedBorder)
                .accessibilityIdentifier("export.lods.triangleBudgets")
            Text("Enter up to eight increasing budgets, from coarsest to finest, separated by commas.")
                .font(.caption).foregroundStyle(.secondary)
            Text(
                "Each output is a textured GLB from the saved model. UV seams and boundaries are preserved, so actual triangle counts can exceed a target. The export manifest records every output and its actual count."
            )
            .font(.callout).foregroundStyle(.secondary)
            Spacer(minLength: 0)
            HStack {
                Spacer()
                Button("Choose Export Folder…") {
                    let options = ["--triangle-budgets", triangleBudgets]
                    workspace.sheet = nil
                    Task { @MainActor in
                        await Task.yield()
                        workspace.exportArtifact(group: "model-lods", stage: .texture, options: options)
                    }
                }
                .keyboardShortcut(.defaultAction)
                .disabled(!validBudgets)
            }
        }
        .padding(20)
    }
}

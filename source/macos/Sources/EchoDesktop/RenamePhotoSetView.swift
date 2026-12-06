import SwiftUI

struct RenamePhotoSetView: View {
    let originalName: String
    @ObservedObject var workspace: WorkspaceViewModel
    let renamed: (String) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var saving = false
    @State private var error: String?
    @FocusState private var focused: Bool

    init(name: String, workspace: WorkspaceViewModel, renamed: @escaping (String) -> Void) {
        originalName = name
        self.workspace = workspace
        self.renamed = renamed
        _name = State(initialValue: name)
    }

    private var trimmedName: String { name.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var canSave: Bool { !saving && !trimmedName.isEmpty && trimmedName != originalName }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Rename image set").font(.title2.bold())
            TextField("Set name", text: $name).textFieldStyle(.roundedBorder).focused($focused)
                .disabled(saving).onSubmit { save() }
                .accessibilityIdentifier("images.renameSet.name")
            if let error { Text(error).font(.callout).foregroundStyle(.red) }
            HStack {
                if saving { ProgressView().controlSize(.small) }
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction).disabled(saving)
                Button("Rename") { save() }.keyboardShortcut(.defaultAction).disabled(!canSave)
                    .accessibilityIdentifier("images.renameSet.save")
            }
        }.padding(24).frame(width: 380).interactiveDismissDisabled(saving)
            .onAppear { focused = true }
    }

    private func save() {
        guard canSave else { return }
        saving = true
        error = nil
        let newName = trimmedName
        Task {
            do {
                try await workspace.renamePhotoSet(originalName, to: newName)
                renamed(newName)
                dismiss()
            } catch {
                self.error = error.localizedDescription
                saving = false
            }
        }
    }
}

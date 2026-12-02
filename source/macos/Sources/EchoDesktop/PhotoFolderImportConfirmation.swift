import SwiftUI

struct PhotoFolderImportConfirmation: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @Environment(\.dismiss) private var dismiss
    @State var request: PhotoFolderImportRequest
    var completion: ([String]) -> Void = { _ in }

    private var canImport: Bool {
        workspace.canEdit && workspace.root == request.projectRoot
            && request.entries.allSatisfy { !$0.setName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Import photo sets?").font(.title2.bold())
            Text("Add photos from these folders to \(request.projectName).")
            Text(request.projectRoot).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    ForEach($request.entries) { $entry in
                        VStack(alignment: .leading, spacing: 6) {
                            Label(entry.directory.path, systemImage: "folder").font(.caption).textSelection(.enabled)
                            TextField("Photo set name", text: $entry.setName)
                        }
                    }
                }.padding(4)
            }
            Text(
                "Photos are added to the shared project library. They remain in the project if you cancel artefact editing."
            )
            .font(.callout).foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Import") {
                    workspace.importPhotoFolders(request, completion: completion)
                    dismiss()
                }
                .buttonStyle(.borderedProminent).disabled(!canImport)
            }
        }.padding(24).frame(width: 560, height: 380)
    }
}

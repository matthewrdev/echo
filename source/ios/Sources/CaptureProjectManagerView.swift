import EchoMobile
import SwiftUI

struct CaptureProjectManagerView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var confirmDelete = false
    @State private var error: String?

    var body: some View {
        NavigationStack {
            Form {
                Section("Project name") {
                    TextField("Capture name", text: $name).accessibilityIdentifier("rename-project-field")
                    Button("Save name") {
                        if model.rename(project, to: name) { dismiss() } else { error = model.error }
                    }.disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || !model.canManageProjects)
                }
                Section {
                    NavigationLink {
                        CaptureStorageView(model: model, project: project)
                    } label: {
                        Label("Manage storage", systemImage: "internaldrive")
                    }
                }
                Section {
                    Button("Delete project", role: .destructive) { confirmDelete = true }
                        .disabled(!model.canManageProjects)
                } footer: {
                    Text(
                        "Deletes this device’s original photographs, settings and every saved run for this capture. Copies already sent to a Mac are unaffected."
                    )
                }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .navigationTitle("Manage project").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() } }
            .onAppear { name = model.projects.first(where: { $0.id == project.id })?.name ?? project.name }
            .confirmationDialog("Delete \(name)?", isPresented: $confirmDelete, titleVisibility: .visible) {
                Button("Delete project and all local files", role: .destructive) {
                    if model.remove(project) { dismiss() } else { error = model.error }
                }
            } message: {
                Text(
                    "This permanently deletes its original photos and saved processing runs from this iPhone. This cannot be undone."
                )
            }
        }
    }
}

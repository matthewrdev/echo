import EchoMobile
import SwiftUI

struct CapturePhotosView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    @State private var photos: [URL] = []
    @State private var deleting: URL?
    @State private var confirmingDeletion = false
    @State private var error: String?

    var body: some View {
        ScrollView {
            if photos.isEmpty {
                ContentUnavailableView(
                    "No photographs", systemImage: "photo",
                    description: Text("Use the camera or import icons to add photos."))
            }
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 100))], spacing: 8) {
                ForEach(photos, id: \.self) { photo in
                    NavigationLink {
                        PhotoDetailView(url: photo, onDelete: { model.removePhoto(photo, from: project) })
                    } label: {
                        CaptureThumbnail(url: photo)
                    }
                    .accessibilityLabel("View photograph")
                    .accessibilityIdentifier("capture-photo-detail")
                    .contextMenu {
                        Button("Delete photo", systemImage: "trash", role: .destructive) {
                            deleting = photo
                            confirmingDeletion = true
                        }
                        .disabled(!model.canManageProjects)
                    }
                }
            }.padding()
        }
        .onAppear { photos = model.photos(project) }
        .onChange(of: model.revision) { _, _ in photos = model.photos(project) }
        .onReceive(model.droneImport.$imported) { _ in photos = model.photos(project) }
        .alert("Delete photo?", isPresented: $confirmingDeletion, presenting: deleting) { photo in
            Button("Delete photo", role: .destructive) {
                error = model.removePhoto(photo, from: project)
                deleting = nil
            }.accessibilityIdentifier("confirm-delete-photo")
            Button("Cancel", role: .cancel) { deleting = nil }
        } message: { _ in
            Text("This removes the original from this capture. Saved processing runs remain available.")
        }
        .alert("Could not delete photo", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {
            Button("OK") { error = nil }
        } message: {
            Text(error ?? "")
        }
    }
}

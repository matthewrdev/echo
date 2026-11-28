import ImageIO
import SwiftUI

struct PhotoDetailView: View {
    let url: URL
    var onDelete: (() -> String?)? = nil
    @Environment(\.dismiss) private var dismiss
    @State private var deleting = false
    @State private var deletionError: String?
    @State private var image: UIImage?
    @State private var scale: CGFloat = 1
    @State private var failed = false

    var body: some View {
        GeometryReader { geometry in
            ScrollView {
                VStack(spacing: 0) {
                    if let image {
                        let aspect = image.size.width / image.size.height
                        let height = min(geometry.size.height * 0.6, geometry.size.width / aspect)
                        ScrollView([.horizontal, .vertical]) {
                            Image(uiImage: image).resizable().scaledToFit()
                                .frame(width: height * aspect * scale, height: height * scale)
                                .frame(minWidth: geometry.size.width)
                                .onTapGesture(count: 2) { scale = scale == 1 ? 2.5 : 1 }
                                .accessibilityLabel("Photograph. Double tap to zoom.")
                                .contextMenu {
                                    if onDelete != nil {
                                        Button("Delete photo", systemImage: "trash", role: .destructive) {
                                            deleting = true
                                        }
                                    }
                                }
                        }.frame(height: height).background(.black)
                            .scrollDisabled(scale == 1).scrollIndicators(.hidden)
                    } else if failed {
                        Text("Photo unavailable").padding()
                    } else {
                        ProgressView().frame(height: 180)
                    }
                    PhotoMetadataView(url: url)
                }
            }
        }
        .toolbar {
            if onDelete != nil {
                Button("Delete photo", systemImage: "trash", role: .destructive) { deleting = true }
                    .accessibilityIdentifier("delete-photo")
            }
        }
        .alert("Delete photo?", isPresented: $deleting) {
            Button("Delete photo", role: .destructive) {
                deletionError = onDelete?()
                if deletionError == nil { dismiss() }
            }.accessibilityIdentifier("confirm-delete-photo")
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("This removes the original from this capture. Saved processing runs remain available.")
        }
        .alert(
            "Could not delete photo",
            isPresented: Binding(get: { deletionError != nil }, set: { if !$0 { deletionError = nil } })
        ) {
            Button("OK") { deletionError = nil }
        } message: {
            Text(deletionError ?? "")
        }
        .navigationTitle("Photograph")
        .navigationBarTitleDisplayMode(.inline)
        .task(id: url) {
            let url = url
            image = await Task.detached {
                guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
                    let cg = CGImageSourceCreateThumbnailAtIndex(
                        source, 0,
                        [
                            kCGImageSourceCreateThumbnailFromImageAlways: true,
                            kCGImageSourceCreateThumbnailWithTransform: true,
                            kCGImageSourceThumbnailMaxPixelSize: 2400,
                        ] as CFDictionary)
                else { return nil as UIImage? }
                return UIImage(cgImage: cg)
            }.value
            failed = image == nil
        }
    }
}

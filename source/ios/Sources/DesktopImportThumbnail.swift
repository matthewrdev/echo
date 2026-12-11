import EchoMobile
import SwiftUI

struct DesktopImportThumbnail: View {
    let photo: String
    let pairing: DesktopPairing
    let client: DesktopReviewClient
    @State private var image: UIImage?

    var body: some View {
        Group {
            if let image {
                Image(uiImage: image).resizable().scaledToFill()
            } else {
                Image(systemName: "photo").foregroundStyle(.secondary)
            }
        }.frame(width: 64, height: 48).clipped()
            .task(id: photo) {
                if let data = try? await client.photoThumbnail(photo: photo, pairing: pairing), !Task.isCancelled {
                    image = UIImage(data: data)
                }
            }
    }
}

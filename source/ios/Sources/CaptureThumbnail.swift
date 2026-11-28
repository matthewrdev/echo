import ImageIO
import SwiftUI

struct CaptureThumbnail: View {
    let url: URL
    @State private var image: UIImage?

    var body: some View {
        Group {
            if let image {
                Image(uiImage: image).resizable().scaledToFill()
            } else {
                Rectangle().fill(.quaternary).overlay(Image(systemName: "photo"))
            }
        }
        .frame(height: 110).frame(maxWidth: .infinity).clipped().clipShape(RoundedRectangle(cornerRadius: 10))
        .task(id: url) {
            let url = url
            image = await Task.detached(priority: .utility) {
                guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
                    let thumbnail = CGImageSourceCreateThumbnailAtIndex(
                        source, 0,
                        [
                            kCGImageSourceCreateThumbnailFromImageAlways: true,
                            kCGImageSourceCreateThumbnailWithTransform: true,
                            kCGImageSourceThumbnailMaxPixelSize: 240,
                        ] as CFDictionary)
                else { return Optional<UIImage>.none }
                return UIImage(cgImage: thumbnail)
            }.value
        }
    }
}

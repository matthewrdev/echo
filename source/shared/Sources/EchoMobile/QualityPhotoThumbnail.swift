import ImageIO
import SwiftUI

public struct QualityPhotoThumbnail: View {
    let url: URL?
    var maximumPixels = 400
    @State private var image: CGImage?

    public init(url: URL?, maximumPixels: Int = 400) {
        self.url = url
        self.maximumPixels = maximumPixels
    }

    public var body: some View {
        Group {
            if let image {
                Image(decorative: image, scale: 1).resizable().scaledToFit()
            } else {
                Rectangle().fill(.quaternary).overlay {
                    Label("Not saved locally", systemImage: "photo").font(.caption).foregroundStyle(.secondary)
                }
            }
        }.task(id: url) {
            image = nil
            guard let url else { return }
            let pixels = maximumPixels
            image = await Task.detached(priority: .utility) {
                guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil as CGImage? }
                return CGImageSourceCreateThumbnailAtIndex(
                    source, 0,
                    [
                        kCGImageSourceCreateThumbnailFromImageAlways: true,
                        kCGImageSourceCreateThumbnailWithTransform: true,
                        kCGImageSourceThumbnailMaxPixelSize: pixels,
                    ] as CFDictionary)
            }.value
        }
    }
}

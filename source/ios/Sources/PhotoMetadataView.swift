import EchoMobile
import SwiftUI

struct PhotoMetadataView: View {
    let url: URL
    @State private var entries: [ImageMetadataEntry] = []
    @State private var query = ""
    @State private var error: String?
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Image metadata").font(.headline).accessibilityAddTraits(.isHeader)
            TextField("Search metadata", text: $query)
                .textFieldStyle(.roundedBorder).accessibilityIdentifier("photo-metadata-search")
                .autocorrectionDisabled().textInputAutocapitalization(.never)
            Text("EXIF, GPS, TIFF and XMP recorded in this image.").font(.caption).foregroundStyle(.secondary)
            LazyVStack(alignment: .leading, spacing: 12) {
                ForEach(
                    entries.filter {
                        query.isEmpty || $0.key.localizedCaseInsensitiveContains(query)
                            || $0.value.localizedCaseInsensitiveContains(query)
                    }
                ) { entry in
                    VStack(alignment: .leading, spacing: 5) {
                        Text(entry.key).font(.caption).foregroundStyle(.secondary)
                        Text(entry.value).font(.callout).textSelection(.enabled)
                    }
                    Divider()
                }
            }
            if let error { Text(error).foregroundStyle(.red) }
        }.frame(maxWidth: .infinity, alignment: .leading).padding()
            .task(id: url) {
                do {
                    let source = url
                    entries = try await Task.detached { try ImageMetadataReader().read(source) }.value
                } catch { self.error = error.localizedDescription }
            }
    }
}

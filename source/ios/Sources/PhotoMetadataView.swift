import EchoMobile
import SwiftUI

struct PhotoMetadataView: View {
    let url: URL
    @State private var entries: [ImageMetadataEntry] = []
    @State private var query = ""
    @State private var error: String?

    private var groups: [PhotoMetadataGroup] {
        PhotoMetadataGroup.groups(
            entries.filter {
                query.isEmpty || $0.key.localizedCaseInsensitiveContains(query)
                    || $0.value.localizedCaseInsensitiveContains(query)
            })
    }

    var body: some View {
        VStack(spacing: 0) {
            TextField("Search metadata", text: $query)
                .textFieldStyle(.roundedBorder).accessibilityIdentifier("photo-metadata-search")
                .autocorrectionDisabled().textInputAutocapitalization(.never).padding(12)
            ScrollViewReader { proxy in
                List {
                    ForEach(groups) { group in
                        Section(group.name) {
                            ForEach(group.entries) { entry in
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(group.label(for: entry))
                                        .font(.caption).foregroundStyle(.secondary)
                                    Text(entry.value).font(.callout).textSelection(.enabled)
                                }.padding(.trailing, 30)
                            }
                        }.id(group.id)
                    }
                    if let error { Text(error).foregroundStyle(.red) }
                }
                .listStyle(.plain).scrollIndicators(.visible)
                .overlay(alignment: .trailing) {
                    if !groups.isEmpty {
                        VStack(spacing: 0) {
                            ForEach(groups) { group in
                                Button {
                                    proxy.scrollTo(group.id, anchor: .top)
                                } label: {
                                    Text(group.name.prefix(4)).font(.system(size: 9, weight: .semibold))
                                        .frame(width: 36, height: 28)
                                }.accessibilityLabel("Jump to \(group.name) metadata")
                            }
                        }
                        .background(.regularMaterial, in: Capsule())
                        .gesture(
                            DragGesture(minimumDistance: 0).onChanged { value in
                                let index = max(0, min(groups.count - 1, Int(value.location.y / 28)))
                                proxy.scrollTo(groups[index].id, anchor: .top)
                            }
                        )
                        .padding(.trailing, 3)
                        .accessibilityIdentifier("metadata-fast-scroll")
                    }
                }
            }
        }
        .task(id: url) {
            do {
                let source = url
                entries = try await Task.detached { try ImageMetadataReader().read(source) }.value
                error = nil
            } catch { self.error = error.localizedDescription }
        }
    }
}

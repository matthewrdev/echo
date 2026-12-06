import SwiftUI

struct TerrainProviderPicker: View {
    let sources: [TerrainSource]
    @Binding var selected: String
    @State private var showingProviders = false
    @State private var query = ""
    @FocusState private var searchFocused: Bool

    private var selectedSource: TerrainSource? { sources.first { $0.id == selected } }
    private var matches: [TerrainSource] { sources.filter { $0.matchesSearch(query) } }
    private var showsCustom: Bool {
        query.split(whereSeparator: \.isWhitespace).allSatisfy {
            "Custom local raster".localizedStandardContains(String($0))
        }
    }

    var body: some View {
        HStack {
            Text("Provider")
            Button {
                query = ""
                showingProviders = true
            } label: {
                HStack {
                    Text(selectedSource?.name ?? "Custom / local raster")
                        .lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Image(systemName: "chevron.up.chevron.down").font(.caption)
                }.frame(maxWidth: .infinity)
            }
            .accessibilityIdentifier("dem.providerPicker")
            .popover(isPresented: $showingProviders, arrowEdge: .bottom) {
                VStack(alignment: .leading, spacing: 10) {
                    TextField("Search providers, regions or source types", text: $query)
                        .textFieldStyle(.roundedBorder).focused($searchFocused)
                        .accessibilityIdentifier("dem.providerSearch")
                    ScrollView {
                        VStack(alignment: .leading, spacing: 2) {
                            if showsCustom {
                                providerRow(
                                    id: "", name: "Custom / local raster", detail: "Use your own elevation raster")
                            }
                            ForEach(matches) { source in
                                providerRow(
                                    id: source.id, name: source.name,
                                    detail: "\(source.region) · \(source.isOnline ? "online" : "download")")
                            }
                            if matches.isEmpty && !showsCustom {
                                Text("No matching providers").foregroundStyle(.secondary)
                                    .frame(maxWidth: .infinity, minHeight: 80)
                            }
                        }
                    }.frame(height: 300)
                }.padding(12).frame(width: 480)
                    .onAppear { searchFocused = true }
            }
        }
    }

    private func providerRow(id: String, name: String, detail: String) -> some View {
        Button {
            selected = id
            showingProviders = false
        } label: {
            HStack(spacing: 10) {
                Image(systemName: "checkmark").opacity(selected == id ? 1 : 0)
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text(name).foregroundStyle(.primary)
                    Text(detail).font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
            }
            .padding(8).frame(maxWidth: .infinity, alignment: .leading)
            .background(selected == id ? Color.accentColor.opacity(0.12) : Color.clear)
            .clipShape(RoundedRectangle(cornerRadius: 6)).contentShape(Rectangle())
        }
        .buttonStyle(.plain).accessibilityIdentifier("dem.provider.\(id.isEmpty ? "custom" : id)")
    }
}

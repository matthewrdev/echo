import EchoMobile
import EchoQuickTransfer
import SwiftUI

struct DroneImportView: View {
    @ObservedObject var model: DroneImportModel
    let project: CaptureProject
    @Environment(\.dismiss) private var dismiss
    @State private var showingFilters = false

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Label(
                        model.error ?? model.status,
                        systemImage: model.connected ? "photo.stack" : "antenna.radiowaves.left.and.right"
                    )
                    .foregroundStyle(model.error == nil ? Color.primary : Color.red)
                    if model.busy {
                        ProgressView()
                        Button("Cancel", role: .cancel) { model.cancel() }
                    }
                }
                if model.connected {
                    selectionControls
                    Section("Photos · \(model.visiblePhotos.count) shown") {
                        ForEach(model.visiblePhotos) { photo in
                            DronePhotoRow(
                                photo: photo, thumbnail: model.thumbnails[photo.id],
                                selected: model.selected.contains(photo.id), location: model.locations[photo.id],
                                busy: model.busy, toggle: { model.toggle(photo) }
                            )
                            .task(id: photo.id) { await model.loadThumbnail(photo) }
                        }
                        if model.visiblePhotos.isEmpty {
                            Text(model.filter.isActive ? "No photos match these filters." : "No photos found.")
                                .foregroundStyle(.secondary)
                        }
                        if model.hasMore {
                            Button("Load older photos") { model.more() }.disabled(model.busy)
                        }
                    }
                } else {
                    Section("Nearby drones") {
                        Button("Scan again", systemImage: "arrow.clockwise") { model.scan() }.disabled(model.busy)
                        ForEach(model.devices) { device in
                            Button(device.name) { model.connect(device) }.disabled(model.busy)
                        }
                    }
                }
            }
            .safeAreaInset(edge: .bottom, spacing: 0) {
                if model.connected { importBar }
            }
            .navigationTitle("Import from DJI")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .topBarLeading) {
                    if model.connected {
                        Button(
                            "Filters",
                            systemImage: model.filter.isActive
                                ? "line.3.horizontal.decrease.circle.fill" : "line.3.horizontal.decrease.circle"
                        ) {
                            showingFilters = true
                        }.disabled(model.busy).accessibilityIdentifier("drone-filters")
                    }
                }
                ToolbarItem(placement: .topBarTrailing) { Button("Done") { dismiss() } }
            }
            .sheet(isPresented: $showingFilters) { DronePhotoFilterView(model: model) }
            .task { model.scan() }
        }
        .onDisappear { model.dismiss() }
    }

    private var selectionControls: some View {
        Section {
            HStack {
                Button(model.filter.isActive ? "Select all matching" : "Select all") { model.selectAll() }
                    .accessibilityIdentifier("drone-select-all")
                Spacer()
                Button("Clear selection") { model.selected = [] }
                    .disabled(model.selected.isEmpty).accessibilityIdentifier("drone-clear-selection")
            }.buttonStyle(.borderless).disabled(model.busy)
            if model.hasMore {
                Text("Select all includes older photos that have not loaded yet.").font(.caption).foregroundStyle(
                    .secondary)
            }
            if model.filter.isActive {
                Text("Filters are active. Changing filters clears the selection.").font(.caption).foregroundStyle(
                    .secondary)
            }
            if model.filter.center != nil {
                Text("\(model.locations.count) photos have a location. Photos without a known location are excluded.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private var importBar: some View {
        VStack(spacing: 8) {
            if model.busy {
                ProgressView(model.status).font(.caption).frame(maxWidth: .infinity, alignment: .leading)
            }
            HStack {
                Text("\(model.selected.count) selected").font(.headline).accessibilityIdentifier(
                    "drone-selection-count")
                Spacer()
                Text(ByteCountFormatter.string(fromByteCount: model.selectedBytes, countStyle: .file))
                    .foregroundStyle(.secondary)
            }
            Button {
                model.importSelected(to: project)
            } label: {
                Label("Import \(model.selected.count) photos", systemImage: "square.and.arrow.down")
                    .frame(maxWidth: .infinity).padding(.vertical, 5)
            }
            .buttonStyle(.borderedProminent).controlSize(.large)
            .disabled(model.busy || model.selected.isEmpty)
            .accessibilityIdentifier("drone-import-selected")
        }
        .padding().background(.bar)
    }
}

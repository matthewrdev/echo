import EchoMobile
import EchoQuickTransfer
import SwiftUI

struct DroneImportView: View {
    @ObservedObject var model: DroneImportModel
    let project: CaptureProject
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            List {
                Section {
                    VStack(spacing: 16) {
                        Image(systemName: model.connected ? "photo.stack" : "antenna.radiowaves.left.and.right")
                            .font(.system(size: 42, weight: .light))
                            .foregroundStyle(.tint)
                            .accessibilityHidden(true)
                        Text(model.error ?? model.status)
                            .foregroundStyle(model.error == nil ? Color.primary : Color.red)
                            .multilineTextAlignment(.center)
                    }
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 20)
                    if model.busy {
                        ProgressView()
                        Button("Cancel", role: .cancel) { model.cancel() }
                    }
                }
                if !model.connected {
                    Section("Nearby drones") {
                        Button("Scan again", systemImage: "arrow.clockwise") { model.scan() }
                            .disabled(model.busy)
                        ForEach(model.devices) { device in
                            Button(device.name) { model.connect(device) }.disabled(model.busy)
                        }
                    }
                } else {
                    Section("Photos") {
                        ForEach(model.photos) { photo in
                            Button {
                                if !model.selected.insert(photo.id).inserted { model.selected.remove(photo.id) }
                            } label: {
                                HStack {
                                    if let data = model.thumbnails[photo.id], let image = UIImage(data: data) {
                                        Image(uiImage: image).resizable().scaledToFill()
                                            .frame(width: 64, height: 48).clipped()
                                    } else {
                                        Image(systemName: "photo").frame(width: 64, height: 48)
                                    }
                                    VStack(alignment: .leading) {
                                        Text(photo.name)
                                        Text(
                                            "\(photo.storage) · \(ByteCountFormatter.string(fromByteCount: Int64(photo.byteCount), countStyle: .file))"
                                        )
                                        .font(.caption).foregroundStyle(.secondary)
                                        if let date = photo.capturedAt {
                                            Text(date, format: .dateTime.day().month().hour().minute()).font(.caption)
                                        }
                                    }
                                    Spacer()
                                    Image(
                                        systemName: model.selected.contains(photo.id)
                                            ? "checkmark.circle.fill" : "circle")
                                }
                            }.buttonStyle(.plain).disabled(model.busy || photo.byteCount > 40 * 1024 * 1024)
                                .task(id: photo.id) { await model.loadThumbnail(photo) }
                        }
                        if model.hasMore {
                            Button("Load older photos") { model.more() }.disabled(model.busy)
                        }
                    }
                    Section {
                        Button("Import \(model.selected.count) photos") { model.importSelected(to: project) }
                            .disabled(model.busy || model.selected.isEmpty)
                        Text(
                            "For a phone preview, select 3–\(LocalProcessingLimits.maximumPhotos) overlapping photos. Larger captures can be sent to your Mac."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                    }
                }
            }
            .navigationTitle("Import from DJI")
            .toolbar { Button("Done") { dismiss() } }
            .task { model.scan() }
            .onDisappear { model.dismiss() }
        }
    }
}

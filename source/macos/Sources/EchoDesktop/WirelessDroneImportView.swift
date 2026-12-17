import EchoQuickTransfer
import SwiftUI

struct WirelessDroneImportView: View {
    @ObservedObject var model: WirelessDroneImportModel
    @ObservedObject var imports: DroneImportViewModel
    let workspace: WorkspaceViewModel
    let target: DroneImportTarget?
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 0) {
            if let source = model.source {
                DroneImportView(
                    model: imports, source: source, workspace: workspace, target: target)
            } else if model.downloading {
                DroneImportProgressView(monitor: model.monitor)
                Button("Cancel", action: model.cancel).padding()
            } else {
                connection
            }
        }
        .frame(minWidth: 940, minHeight: 620)
        .interactiveDismissDisabled(model.busy || imports.busy)
    }

    private var connection: some View {
        VStack(alignment: .leading, spacing: 16) {
            Label("Import from DJI over Wi-Fi", systemImage: "wifi").font(.title2.bold())
            Text("Experimental Mini 3 Pro support · JPEG photos")
                .font(.callout).foregroundStyle(.secondary)
            Text(
                "Your Mac will temporarily switch to the drone's Wi-Fi. Photos remain on the drone. After downloading, review the photos before importing."
            )
            .fixedSize(horizontal: false, vertical: true)
            HStack {
                if model.busy { ProgressView().controlSize(.small) }
                Text(model.status).textSelection(.enabled)
                Spacer()
                if model.busy { Button("Cancel", action: model.cancel) }
            }
            if let error = model.error {
                Label(error, systemImage: "exclamationmark.triangle")
                    .foregroundStyle(.red).textSelection(.enabled)
            }
            Divider()
            HStack(alignment: .top, spacing: 20) {
                VStack(alignment: .leading, spacing: 12) {
                    Text("Nearby drones").font(.headline)
                    Button("Scan for drone", systemImage: "antenna.radiowaves.left.and.right", action: model.scan)
                        .disabled(model.busy)
                    ForEach(model.devices) { device in
                        Button(device.name) { model.connect(device) }.disabled(model.busy)
                    }
                }.frame(width: 220, alignment: .leading)
                Table(model.photos, selection: $model.selection) {
                    TableColumn("Photo", value: \.name)
                    TableColumn("Captured") { photo in
                        Text(photo.capturedAt?.formatted(date: .abbreviated, time: .shortened) ?? "Unknown")
                    }
                    TableColumn("Storage", value: \.storage)
                    TableColumn("Size") { photo in
                        Text(ByteCountFormatter.string(fromByteCount: Int64(photo.byteCount), countStyle: .file))
                    }
                }
                .disabled(model.busy)
            }
            HStack {
                Button("Select Loaded Photos") { model.selection = Set(model.photos.map(\.id)) }
                    .disabled(model.busy || model.photos.isEmpty)
                if model.hasMore {
                    Button("Load More", action: model.more).disabled(model.busy)
                }
                Spacer()
                if model.canReviewDownloads {
                    Button("Review Downloaded Photos", action: model.reviewDownloads)
                }
                Button("Close") { dismiss() }.keyboardShortcut(.cancelAction).disabled(model.busy)
                Button("Download and Review", action: model.downloadSelected)
                    .buttonStyle(.borderedProminent)
                    .disabled(model.busy || !model.connected || model.selection.isEmpty)
            }
        }
        .padding(20)
        .frame(minWidth: 940, idealWidth: 1100, minHeight: 620, idealHeight: 700)
    }
}

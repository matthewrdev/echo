import EchoQuickTransfer
import SwiftUI

struct DronePhotoRow: View {
    let photo: QuickTransferPhoto
    let thumbnail: Data?
    let selected: Bool
    let location: QuickTransferPhotoLocation?
    let busy: Bool
    let toggle: () -> Void

    private var supported: Bool { photo.byteCount > 0 && photo.byteCount <= 40 * 1024 * 1024 }

    var body: some View {
        Button(action: toggle) {
            HStack(spacing: 12) {
                ZStack {
                    RoundedRectangle(cornerRadius: 8).fill(.quaternary)
                    if let thumbnail, let image = UIImage(data: thumbnail) {
                        Image(uiImage: image).resizable().scaledToFill()
                    } else {
                        Image(systemName: "photo").foregroundStyle(.secondary)
                    }
                }.frame(width: 80, height: 64).clipShape(RoundedRectangle(cornerRadius: 8))
                VStack(alignment: .leading, spacing: 4) {
                    Text(photo.name).font(.headline).foregroundStyle(.primary)
                    Text(
                        "\(photo.storage) · \(ByteCountFormatter.string(fromByteCount: Int64(photo.byteCount), countStyle: .file))"
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    if let date = photo.capturedAt {
                        Text(date, format: .dateTime.day().month().hour().minute()).font(.caption).foregroundStyle(
                            .secondary)
                    }
                    if location != nil {
                        Label("GPS available", systemImage: "mappin").font(.caption).foregroundStyle(.secondary)
                    }
                    if !supported { Text("Exceeds the 40 MB import limit").font(.caption).foregroundStyle(.secondary) }
                }
                Spacer(minLength: 0)
                Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                    .font(.title2).foregroundStyle(selected ? Color.accentColor : .secondary)
                    .accessibilityHidden(true)
            }.padding(.vertical, 4).contentShape(Rectangle())
        }
        .buttonStyle(.plain).disabled(busy || !supported)
        .listRowBackground(
            selected ? Color.accentColor.opacity(0.14) : Color(uiColor: .secondarySystemGroupedBackground)
        )
        .accessibilityIdentifier("drone-photo-\(photo.id)")
        .accessibilityLabel(
            "\(photo.name), \(ByteCountFormatter.string(fromByteCount: Int64(photo.byteCount), countStyle: .file))"
        )
        .accessibilityValue(selected ? "Selected" : "Not selected")
        .accessibilityAddTraits(selected ? [.isSelected] : [])
    }
}

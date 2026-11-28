import EchoMobile
import SwiftUI

struct ProcessingPhotoSelectionView: View {
    let photos: [URL]
    @Binding var selected: Set<URL>
    var limit = LocalProcessingLimits.maximumPhotos
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    Text("\(selected.count) selected of \(photos.count) captured").font(.headline)
                        .accessibilityIdentifier("processing-selection-count")
                    Text(
                        "Choose overlapping views of the same subject. The limit applies only to this reconstruction; every original stays in your capture."
                    )
                    .font(.subheadline).foregroundStyle(.secondary)
                    Button("Automatic · up to \(limit) photos") {
                        selected = Set(PhotoBudgetSelector.select(photos, budget: limit))
                    }
                    .buttonStyle(.borderedProminent)
                    HStack {
                        Button("First \(min(limit, photos.count))") { selected = Set(photos.prefix(limit)) }
                        Spacer()
                        Button("Last \(min(limit, photos.count))") { selected = Set(photos.suffix(limit)) }
                        Spacer()
                        Button("Clear") { selected.removeAll() }
                    }.buttonStyle(.bordered)
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 95))], spacing: 10) {
                        ForEach(Array(photos.enumerated()), id: \.element) { index, photo in
                            Button {
                                if selected.contains(photo) {
                                    selected.remove(photo)
                                } else if selected.count < limit {
                                    selected.insert(photo)
                                }
                            } label: {
                                CaptureThumbnail(url: photo)
                                    .overlay(alignment: .topTrailing) {
                                        Image(systemName: selected.contains(photo) ? "checkmark.circle.fill" : "circle")
                                            .foregroundStyle(
                                                .white,
                                                selected.contains(photo) ? Color.accentColor : .black.opacity(0.6)
                                            )
                                            .font(.title2).padding(5)
                                    }
                                    .overlay(alignment: .bottomLeading) {
                                        Text("\(index + 1)").font(.caption.bold()).padding(5)
                                            .background(.black.opacity(0.6)).foregroundStyle(.white)
                                    }
                            }
                            .accessibilityLabel("Photo \(index + 1)")
                            .accessibilityValue(selected.contains(photo) ? "Selected" : "Not selected")
                            .disabled(!selected.contains(photo) && selected.count >= limit)
                        }
                    }
                }.padding()
            }
            .navigationTitle("Reconstruction photos")
            .toolbar { Button("Done") { dismiss() } }
        }
    }
}

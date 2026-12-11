import EchoMobile
import SwiftUI

struct ProcessingPhotoSelectionView: View {
    let photos: [URL]
    @Binding var selected: Set<URL>
    let limit: Int
    @Binding var settings: PhotoSubsetSettings
    @StateObject private var sampling: PhotoSubsetPreviewModel

    init(
        photos: [URL], selected: Binding<Set<URL>>, settings: Binding<PhotoSubsetSettings>, limit: Int,
        sampler: any PhotoSubsetSampling
    ) {
        self.photos = photos
        _selected = selected
        _settings = settings
        self.limit = limit
        _sampling = StateObject(wrappedValue: PhotoSubsetPreviewModel(sampler: sampler))
    }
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
                    PhotoSubsetControls(settings: $settings, limit: limit).disabled(sampling.busy)
                    Button("Preview subset") {
                        sampling.generate(photos: photos, settings: settings, limit: limit)
                    }.buttonStyle(.borderedProminent).disabled(sampling.busy || photos.isEmpty)
                        .accessibilityIdentifier("photo-subset-preview")
                    if sampling.busy {
                        ProgressView("Comparing photos…")
                        Text("Likeness analysis can take up to a minute. Your current selection stays unchanged.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    if let error = sampling.error { Text(error).foregroundStyle(.red) }
                    if let preview = sampling.preview {
                        VStack(alignment: .leading, spacing: 8) {
                            Text("Suggested: \(preview.selected.count) of \(preview.total) photos").font(.headline)
                            if preview.similarRemoved > 0 {
                                Text("\(preview.similarRemoved) similar photos omitted before applying the budget.")
                            }
                            Text(preview.explanation).font(.caption).foregroundStyle(.secondary)
                            Text(
                                "Highlighted suggestions are a preview. Apply to replace the reconstruction selection."
                            )
                            .font(.caption).foregroundStyle(.secondary)
                            Button("Apply subset") {
                                selected = Set(preview.selected)
                                sampling.invalidate()
                            }
                            .buttonStyle(.borderedProminent).accessibilityIdentifier("photo-subset-apply")
                        }.padding().background(.quaternary, in: RoundedRectangle(cornerRadius: 12))
                    }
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
                                    .overlay {
                                        if sampling.preview?.selected.contains(photo) == true {
                                            RoundedRectangle(cornerRadius: 8).stroke(.orange, lineWidth: 4)
                                        }
                                    }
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
            .onAppear { settings.targetCount = min(limit, max(3, settings.targetCount)) }
            .onChange(of: settings) { _, _ in sampling.invalidate() }
            .onDisappear { sampling.invalidate() }
        }
    }
}

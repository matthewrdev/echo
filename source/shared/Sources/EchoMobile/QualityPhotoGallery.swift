import SwiftUI

struct QualityPhotoGallery: View {
    let photos: [DesktopPhoto]
    let photoURL: ((String) -> URL?)?
    var title = "Unregistered photos"
    var statistics: [QualityPhotoStatistics] = []
    @State private var query = ""
    @State private var highResidual = false
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            ScrollView {
                if !statistics.isEmpty {
                    Toggle("High residual only", isOn: $highResidual).padding(.horizontal)
                }
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 130))], spacing: 12) {
                    ForEach(filteredPhotos) { photo in
                        NavigationLink {
                            ScrollView {
                                QualityPhotoThumbnail(url: photoURL?(photo.id), maximumPixels: 2000)
                                    .frame(minHeight: 240)
                                if let stats = statistics.first(where: { $0.id == photo.id }) {
                                    VStack(alignment: .leading, spacing: 10) {
                                        LabeledContent("Camera", value: stats.camera)
                                        LabeledContent("Resolution", value: "\(stats.width) × \(stats.height)")
                                        LabeledContent("Observations", value: String(stats.observations))
                                        LabeledContent(
                                            "Median error", value: QualityReportContent.number(stats.medianError))
                                        LabeledContent("P95 error", value: QualityReportContent.number(stats.p95Error))
                                        LabeledContent(
                                            "Detected features",
                                            value: stats.detectedFeatures.map(String.init) ?? "Not recorded")
                                        LabeledContent(
                                            "Focal length (px)",
                                            value: QualityReportContent.number(stats.refinedFocalPixels))
                                    }.font(.callout).padding()
                                }
                            }.navigationTitle(photo.name)
                        } label: {
                            VStack(alignment: .leading, spacing: 4) {
                                QualityPhotoThumbnail(url: photoURL?(photo.id)).frame(height: 120)
                                    .clipShape(RoundedRectangle(cornerRadius: 8))
                                Text(photo.name).font(.caption).lineLimit(1)
                            }
                        }.buttonStyle(.plain)
                    }
                }.padding()
            }.navigationTitle(title)
                .searchable(text: $query, prompt: "Find a photograph")
                .toolbar { Button("Done") { dismiss() } }
                #if os(iOS)
                    .navigationBarTitleDisplayMode(.inline)
                #endif
        }
        #if os(macOS)
            .frame(minWidth: 480, minHeight: 480)
        #endif
    }
    private var filteredPhotos: [DesktopPhoto] {
        let residualIDs = Set(statistics.filter { ($0.p95Error ?? 0) > 4 }.map(\.id))
        return photos.filter {
            (query.isEmpty || $0.name.localizedCaseInsensitiveContains(query))
                && (!highResidual || residualIDs.contains($0.id))
        }
    }

}

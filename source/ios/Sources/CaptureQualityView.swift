import EchoMobile
import SwiftUI

struct CaptureQualityView: View {
    let photos: [URL]
    let review: DesktopReview?
    @State private var results: [CaptureQualityResult] = []
    @State private var filter = "Flagged"
    @State private var loading = true
    @State private var error: String?

    private func unregistered(_ result: CaptureQualityResult) -> Bool {
        guard let review else { return false }
        let hash = result.url.deletingPathExtension().lastPathComponent.components(separatedBy: "-").last
        return review.photos.contains { $0.hash == hash && !$0.placed }
    }
    private var visible: [CaptureQualityResult] {
        results.filter { result in
            switch filter {
            case "Flagged": return !result.flags.isEmpty || unregistered(result)
            case "Blur": return result.sharpness < 60 && result.failure == nil
            case "Exposure": return result.darkFraction > 0.35 || result.brightFraction > 0.35
            case "Similar": return result.duplicateOf != nil
            case "Unregistered": return unregistered(result)
            default: return true
            }
        }
    }
    var body: some View {
        List {
            Text(
                "Checks are suggestions for review. Low texture can resemble blur; similar views can still help reconstruction. No photographs are removed."
            )
            .font(.caption).foregroundStyle(.secondary)
            Picker("Review", selection: $filter) {
                ForEach(["Flagged", "Blur", "Exposure", "Similar", "Unregistered", "All"], id: \.self) { Text($0) }
            }
            if loading { ProgressView("Checking photographs…") }
            if let error { Text(error) }
            if !loading && visible.isEmpty { Text("No photographs in this category.") }
            ForEach(visible) { result in
                NavigationLink {
                    VStack {
                        PhotoDetailView(url: result.url)
                        if let duplicate = result.duplicateOf {
                            NavigationLink("Compare similar photograph") { PhotoDetailView(url: duplicate) }.padding()
                        }
                    }
                } label: {
                    HStack {
                        CaptureThumbnail(url: result.url).frame(width: 72, height: 60).clipped()
                        VStack(alignment: .leading) {
                            Text(result.url.lastPathComponent).lineLimit(1)
                            Text(
                                (result.flags + (unregistered(result) ? ["Unregistered in selected result"] : []))
                                    .joined(separator: " · ")
                            )
                            .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                }
            }
        }.navigationTitle("Capture quality").navigationBarTitleDisplayMode(.inline)
            .task {
                let task = Task.detached { try CaptureQualityAnalyzer.analyze(photos) }
                do {
                    results = try await withTaskCancellationHandler {
                        try await task.value
                    } onCancel: {
                        task.cancel()
                    }
                } catch is CancellationError {} catch { self.error = error.localizedDescription }
                loading = false
            }
    }
}

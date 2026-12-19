import EchoMobile
import SwiftUI

struct FieldCheckView: View {
    let photos: [URL]
    let saved: SavedDesktopReview?
    let preview: () -> Void
    let resume: (Data) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var check: FieldCheck?
    @State private var error: String?
    @State private var opening = false

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Button("Set up sparse alignment", systemImage: "camera.metering.matrix", action: preview)
                        .disabled(photos.count < 3)
                    Text(
                        "Check the selected photos before running. Return here after alignment to review the new result."
                    )
                    .font(.footnote)
                    if let error { Text(error).foregroundStyle(.red) }
                }
                if let check {
                    summary(check)
                    if !check.recaptureTargets.isEmpty {
                        Section("Recapture targets") {
                            Text(
                                "Up to six groups of samples seen from less than 15° apart. Camera positions are illustrative. Echo cannot check visibility, terrain or access."
                            )
                            .font(.footnote)
                            ForEach(Array(check.recaptureTargets.enumerated()), id: \.element.id) { index, target in
                                DisclosureGroup("Area \(index + 1) · \(target.pointCount) samples") {
                                    targetDetails(target)
                                }
                            }
                        }
                    }
                    if !check.references.isEmpty {
                        Section("Guided recapture") {
                            Text(
                                "Compare a flagged view with the live camera. Use Guided mode to check overlap."
                            )
                            references(check.references)
                        }
                    }
                } else if error == nil {
                    ProgressView("Checking \(photos.count) photos…")
                }
                Section("Resume from any photo") { references(Array(photos.reversed())) }
            }
            .navigationTitle("Before you leave")
            .toolbar { Button("Done") { dismiss() } }
            .disabled(opening)
            .task {
                let review = saved?.review
                let task = Task.detached(priority: .userInitiated) { [photos] in
                    try FieldCheck(results: CaptureQualityAnalyzer.analyze(photos), review: review)
                }
                do {
                    check = try await withTaskCancellationHandler {
                        try await task.value
                    } onCancel: {
                        task.cancel()
                    }
                } catch is CancellationError {} catch { self.error = error.localizedDescription }
            }
        }
    }

    @ViewBuilder private func summary(_ check: FieldCheck) -> some View {
        Section("Local capture") {
            LabeledContent("Similar views", value: String(check.similarCount))
            NavigationLink("Inspect individual photos") { CaptureQualityView(photos: photos, review: saved?.review) }
            if let saved, check.matchedCount > 0 {
                LabeledContent("Run", value: saved.savedDate.formatted())
                LabeledContent(
                    "Registered locally held photos", value: "\(check.registeredCount) of \(check.matchedCount)")
                if check.supportCount > 0 {
                    LabeledContent("Points below 15°", value: "\(check.weakPointCount) of \(check.supportCount)")
                    NavigationLink("Inspect viewing angles") { PhotoSupportView(saved: saved) }
                } else {
                    Text("Viewing angles unavailable for this selection.")
                }
            }
            if check.uncheckedCount > 0 {
                Text(
                    "\(check.uncheckedCount) photos have no usable match in the selected run. Check the preview selection and run alignment."
                ).foregroundStyle(.orange)
            }
            ForEach(check.recommendations) { item in
                VStack(alignment: .leading) {
                    Text(item.title).font(.headline)
                    Text(item.action).font(.subheadline)
                }
            }
            Text("These checks cannot detect surfaces absent from every photo. Inspect the scene before leaving.").font(
                .footnote)
        }
    }

    @ViewBuilder private func targetDetails(_ target: RecaptureTarget) -> some View {
        LabeledContent("Median separation", value: String(format: "%.1f°", target.medianAngleDegrees))
        Text(
            "An additional view at \(Int(target.suggestedAngleDegrees))° from the first reference would widen the viewing angle."
        )
        Text("Reference IDs · " + target.referenceIDs.joined(separator: ", "))
            .font(.caption).textSelection(.enabled)
        references(target.references)
        DisclosureGroup("Model coordinates") {
            Text(target.frame).font(.caption).foregroundStyle(.secondary)
            coordinate("Target", target.centre)
            coordinate("Minimum", target.minimum)
            coordinate("Maximum", target.maximum)
            coordinate("Reference camera", target.referencePosition)
            coordinate("Example camera", target.illustrativeCameraPosition)
            coordinate("Viewing direction", target.cameraDirection)
        }
    }

    private func coordinate(_ label: String, _ point: SIMD3<Double>) -> some View {
        LabeledContent(label, value: String(format: "%.3f, %.3f, %.3f", point.x, point.y, point.z))
            .font(.caption.monospacedDigit()).textSelection(.enabled)
    }

    private func references(_ urls: [URL]) -> some View {
        ScrollView(.horizontal) {
            LazyHStack {
                ForEach(urls, id: \.self) { url in
                    Button {
                        opening = true
                        Task {
                            defer { opening = false }
                            do {
                                let data = try await Task.detached { try Data(contentsOf: url) }.value
                                guard UIImage(data: data) != nil else { throw MobileError("Cannot read this photo.") }
                                resume(data)
                            } catch { self.error = error.localizedDescription }
                        }
                    } label: {
                        VStack {
                            CaptureThumbnail(url: url).frame(width: 142)
                            Label("Use reference", systemImage: "camera").font(.caption)
                        }
                    }.buttonStyle(.borderless)
                }
            }
        }
    }
}

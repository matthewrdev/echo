import SwiftUI

public struct RunComparisonView: View {
    private let before: DesktopReview
    private let after: DesktopReview

    public init(before: DesktopReview, after: DesktopReview) {
        self.before = before
        self.after = after
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            ScrollView(.horizontal) {
                Grid(alignment: .leading, horizontalSpacing: 20, verticalSpacing: 12) {
                    GridRow {
                        Text("Metric").bold()
                        Text("Before · \(before.runId.prefix(8))").bold()
                        Text("After · \(after.runId.prefix(8))").bold()
                    }
                    row("Registered photographs", registered(before), registered(after))
                    row(
                        "Sparse points", before.quality.map { String($0.sparsePoints) },
                        after.quality.map { String($0.sparsePoints) })
                    row("Median residual", residual(before, percentile: false), residual(after, percentile: false))
                    row(
                        "95th-percentile residual", residual(before, percentile: true),
                        residual(after, percentile: true))
                    row(
                        "Camera groups", before.quality.map { String($0.connectedComponents) },
                        after.quality.map { String($0.connectedComponents) })
                    row("Triangles", before.triangleCount.map(String.init), after.triangleCount.map(String.init))
                    row(
                        "Model size",
                        ByteCountFormatter.string(fromByteCount: Int64(before.modelBytes), countStyle: .file),
                        ByteCountFormatter.string(fromByteCount: Int64(after.modelBytes), countStyle: .file))
                    row(
                        "Processing seconds", number(before.quality?.processingSeconds),
                        number(after.quality?.processingSeconds))
                    row(
                        "Checkpoint horizontal RMSE (m)", number(before.quality?.survey?.checkHorizontalRmseMetres),
                        number(after.quality?.survey?.checkHorizontalRmseMetres))
                    row(
                        "Checkpoint vertical RMSE (m)", number(before.quality?.survey?.checkVerticalRmseMetres),
                        number(after.quality?.survey?.checkVerticalRmseMetres))
                }.font(.callout).textSelection(.enabled)
            }
            Text(
                "Counts do not measure completeness. Compare the same input selection and inspect geometry and textures; residuals are not absolute accuracy. Missing measurements remain unavailable."
            )
            .font(.caption).foregroundStyle(.secondary)
            if before.projectId != after.projectId {
                Text("These runs belong to different projects.").foregroundStyle(.orange)
            }
            if Set(before.photos.map(\.hash)) != Set(after.photos.map(\.hash)) {
                Text("The input photograph sets differ.").foregroundStyle(.orange)
            }
        }
    }

    private func row(_ label: String, _ a: String?, _ b: String?) -> some View {
        GridRow {
            Text(label)
            Text(a ?? "Not recorded")
            Text(b ?? "Not recorded")
        }
    }

    private func registered(_ review: DesktopReview) -> String {
        if let quality = review.quality {
            return "\(quality.photos.filter(\.registered).count) / \(quality.photos.count)"
        }
        return "\(review.photos.filter(\.placed).count) / \(review.photos.count)"
    }

    private func number(_ value: Double?) -> String? {
        value.map { QualityReportContent.number($0) }
    }

    private func residual(_ review: DesktopReview, percentile: Bool) -> String? {
        guard let quality = review.quality,
            let value = percentile ? quality.p95ReprojectionError : quality.medianReprojectionError
        else { return nil }
        return QualityReportContent.number(value) + " " + quality.errorUnit
    }
}

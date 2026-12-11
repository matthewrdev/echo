import Foundation

public enum QualityReportContent {
    public static let errorLabels = ["<0.25", "0.25–0.5", "0.5–1", "1–2", "2–4", "4–8", "8–16", "16–32", "≥32"]
    public static func number(_ value: Double?) -> String {
        guard let value, value.isFinite else { return "Not available" }
        return String(format: "%.3f", locale: Locale(identifier: "en_US_POSIX"), value)
    }

    public static func sections(_ review: DesktopReview) -> [QualityReportSection] {
        let q = review.quality
        let total = q?.photos.count ?? review.photos.count
        let placed = q?.photos.filter(\.registered).count ?? review.photos.filter(\.placed).count
        var sections = [
            QualityReportSection(
                title: "Dataset Summary",
                rows: [
                    QualityReportRow("Project", review.projectName), QualityReportRow("Run", review.runId),
                    QualityReportRow("Created", review.createdUtc ?? "Not recorded"),
                    QualityReportRow("Status", review.status ?? "Saved result"),
                    QualityReportRow("Capture start", q?.captureStart ?? "Not recorded"),
                    QualityReportRow("Capture end", q?.captureEnd ?? "Not recorded"),
                    QualityReportRow("Coordinate frame", review.frame),
                ], note: "Statistics belong to this saved run and its input selection."),
            QualityReportSection(
                title: "Processing Summary",
                rows: [
                    QualityReportRow(
                        "Reconstructed images",
                        "\(placed) / \(total)"
                            + (total > 0 ? String(format: " (%.1f%%)", 100 * Double(placed) / Double(total)) : "")),
                    QualityReportRow("Unregistered images", "\(max(0, total - placed))"),
                    QualityReportRow(
                        "Sparse points",
                        q.map { String($0.sparsePoints) } ?? "Not available (\(review.points.count) preview points)"),
                    QualityReportRow("Triangles", review.triangleCount.map(String.init) ?? "Not recorded"),
                    QualityReportRow("Saved stages", review.completedStages?.joined(separator: ", ") ?? "Not recorded"),
                    QualityReportRow(
                        "Elapsed processing", q?.processingSeconds.map { number($0) + " s" } ?? "Not recorded"),
                    QualityReportRow(
                        "GPU execution", review.gpuMilliseconds.map { number($0 / 1000) + " s" } ?? "Not recorded"),
                ], note: "GPU time is not total elapsed processing time. Geometry counts do not measure completeness."),
            QualityReportSection(
                title: "Reconstruction Details",
                rows: [
                    QualityReportRow(
                        "Evaluated observations", q.map { String($0.evaluatedObservations) } ?? "Not available"),
                    QualityReportRow("Median reprojection error", number(q?.medianReprojectionError)),
                    QualityReportRow("95th-percentile reprojection error", number(q?.p95ReprojectionError)),
                    QualityReportRow(
                        "Connected camera groups", q.map { String($0.connectedComponents) } ?? "Not available"),
                    QualityReportRow(
                        "Reconstructed photo-pair connections", q.map { String($0.connectionCount) } ?? "Not available"),
                ],
                note:
                    "Residuals: \(q?.errorUnit ?? "not recorded"). Recomputed from final camera poses and retained sparse-point observations; not an absolute accuracy measurement."
            ),
            QualityReportSection(
                title: "Tracks and Features",
                rows: [
                    QualityReportRow("Bundle tracks", q?.bundle.map { String($0.tracks) } ?? "Not recorded"),
                    QualityReportRow(
                        "Bundle observations", q?.bundle.map { String($0.observations) } ?? "Not recorded"),
                    QualityReportRow(
                        "Mean bundle track length",
                        q?.bundle.flatMap { $0.tracks > 0 ? number(Double($0.observations) / Double($0.tracks)) : nil }
                            ?? "Not available"),
                    QualityReportRow(
                        "Accepted refinement iterations",
                        q?.bundle.map { String($0.acceptedIterations) } ?? "Not recorded"),
                    QualityReportRow("Initial bundle median error", number(q?.bundle?.initialMedianError)),
                    QualityReportRow("Final bundle median error", number(q?.bundle?.finalMedianError)),
                    QualityReportRow(
                        "Detected features (available photos)",
                        q.map { quality in
                            let counts = quality.photos.compactMap(\.detectedFeatures)
                            return counts.isEmpty
                                ? "Not retained"
                                : "\(counts.reduce(0, +)) across \(counts.count) photos; min \(counts.min()!) / max \(counts.max()!)"
                        } ?? "Not retained"),
                ],
                note:
                    "Bundle error units: \(q?.bundle?.errorUnit ?? "not recorded"). Bundle tracks and retained point pairs are different populations."
            ),
            QualityReportSection(
                title: "Georeferencing and Checkpoints",
                rows: [
                    QualityReportRow("Georeferenced", review.georeferenced ? "Yes" : "No - local coordinates"),
                    QualityReportRow("Origin latitude", number(review.origin?.latitude)),
                    QualityReportRow("Origin longitude", number(review.origin?.longitude)),
                    QualityReportRow("Survey reference", q?.survey?.reference ?? "Not recorded"),
                    QualityReportRow(
                        "Independent horizontal RMSE",
                        q?.survey?.checkHorizontalRmseMetres.map { number($0) + " m" } ?? "Not available"),
                    QualityReportRow(
                        "Independent vertical RMSE",
                        q?.survey?.checkVerticalRmseMetres.map { number($0) + " m" } ?? "Not available"),
                    QualityReportRow("Ground sampling distance", "Not evaluated"),
                ],
                note:
                    "GPS positioning, control-point fit and independent checkpoint accuracy are distinct. No centimetre-accuracy claim is inferred from pixel residuals."
            ),
        ]
        if let times = q?.stageSeconds, !times.isEmpty {
            sections.append(
                QualityReportSection(
                    title: "Processing Time Details",
                    rows: times.keys.sorted().map {
                        QualityReportRow($0.capitalized, number(times[$0]) + " s")
                    }, note: "Measured stage spans from the latest saved attempt. Reused stages may perform less work.")
            )
        }
        var actions = review.warnings ?? []
        if placed < total {
            actions.append(
                "Review the unregistered photographs and add overlapping views connecting them to the registered capture."
            )
        }
        if let q, q.connectedComponents > 1 {
            actions.append(
                "The retained observation graph has disconnected groups. Review connections and capture linking viewpoints."
            )
        }
        if let error = q?.p95ReprojectionError, error > 4 {
            actions.append(
                "Review photographs with high reprojection residuals for blur, movement, repeated texture or calibration problems."
            )
        }
        if q == nil {
            actions.append(
                "This older result has no detailed quality statistics. Reprocess on the phone or request a fresh report from the desktop."
            )
        }
        if actions.isEmpty {
            actions.append(
                "No rule-based warnings were triggered by the available statistics. Inspect coverage and validate against independent measurements where needed."
            )
        }
        sections.append(
            QualityReportSection(
                title: "Findings and Recommended Actions",
                rows: actions.enumerated().map { QualityReportRow("\($0.offset + 1)", $0.element) },
                note: "Recommendations are diagnostic prompts, not a quality certification."))
        return sections
    }
}

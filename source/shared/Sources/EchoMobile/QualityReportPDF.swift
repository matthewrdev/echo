import CoreGraphics
import Foundation

public struct QualityReportPDF {
    public init() {}

    public func render(_ review: DesktopReview) throws -> Data {
        try review.validate()
        let output = NSMutableData()
        guard let consumer = CGDataConsumer(data: output as CFMutableData) else {
            throw MobileError("Could not create PDF output.")
        }
        var bounds = CGRect(x: 0, y: 0, width: 595, height: 842)
        guard
            let context = CGContext(
                consumer: consumer, mediaBox: &bounds,
                [
                    kCGPDFContextTitle: "Echo Quality Report - " + review.projectName,
                    kCGPDFContextCreator: "Echo",
                    kCGPDFContextSubject: "Saved reconstruction " + review.runId,
                ] as CFDictionary)
        else { throw MobileError("Could not create PDF renderer.") }
        let canvas = QualityPDFCanvas(context: context, project: review.projectName)
        canvas.newPage()
        for (index, section) in QualityReportContent.sections(review).enumerated() {
            if index == 2 { canvas.newPage() }
            canvas.prepare(section)
            canvas.heading(section.title)
            for row in section.rows { canvas.row(row.label, row.value) }
            canvas.note(section.note)
            if index == 1 {
                canvas.newPage()
                canvas.heading("Survey Data - Camera Connections")
                canvas.diagram(review)
                canvas.note(
                    "Top-down X/Z view. Blue dots are camera positions; grey dots are sampled sparse geometry. Lines represent photo pairs sharing retained reconstructed points. This is not a dense surface-overlap map."
                )
                if let q = review.quality {
                    canvas.row("Connections drawn", "\(q.connections.count) / \(q.connectionCount)")
                }
            }
            if index == 2, let q = review.quality {
                canvas.heading("Reprojection Error Distribution")
                canvas.histogram(q.errorHistogram)
                canvas.note("Horizontal axis: \(q.errorUnit). Bar labels: evaluated observation counts.")
            }
        }
        canvas.newPage()
        canvas.heading("Camera Models and Photo Details")
        canvas.note(
            "Focal lengths are in pixels at each photograph's recorded dimensions. Residuals are normalized to a 1000-pixel image width. A calibration change is not by itself proof of an error."
        )
        if let q = review.quality {
            for photo in q.photos.sorted(by: { $0.name < $1.name }) {
                canvas.row(
                    photo.name,
                    "\(photo.registered ? "Registered" : "Unregistered") · \(photo.camera) · \(photo.width) x \(photo.height)"
                )
                canvas.row("Detected features", photo.detectedFeatures.map(String.init) ?? "Not recorded")
                canvas.row(
                    "Observations / error",
                    "\(photo.observations) · median \(QualityReportContent.number(photo.medianError)) · P95 \(QualityReportContent.number(photo.p95Error))"
                )
                canvas.row(
                    "Initial / final focal",
                    "\(QualityReportContent.number(photo.initialFocalPixels)) / \(QualityReportContent.number(photo.refinedFocalPixels)) px · \(photo.calibrationSource)"
                )
            }
            if let survey = q.survey {
                canvas.newPage()
                canvas.heading("Ground Control and Checkpoint Details")
                for point in survey.points {
                    canvas.row(point.id, "\(point.usedAsControl ? "Control" : "Checkpoint") · \(point.status)")
                    canvas.row(
                        "East / North / Up",
                        "\(QualityReportContent.number(point.eastMetres)) / \(QualityReportContent.number(point.northMetres)) / \(QualityReportContent.number(point.upMetres)) m"
                    )
                    canvas.row("Reprojection", QualityReportContent.number(point.reprojectionPixels) + " px")
                }
            }
            if let settings = q.settingsJson, let data = settings.data(using: .utf8),
                let values = try JSONSerialization.jsonObject(with: data) as? [String: Any]
            {
                canvas.newPage()
                canvas.heading("Saved Processing Settings")
                canvas.note(
                    "Selected reconstruction settings. The complete saved settings are available in the interactive report."
                )
                let labels = [
                    "imageDimension": "Prepared image size", "featureWidth": "Feature image width",
                    "featureLimit": "Feature limit", "photoLimit": "Photo limit", "pairWindow": "Neighbour pair window",
                    "bundleIterations": "Bundle iterations", "depthWidth": "Depth image width",
                    "depthPlanes": "Depth planes", "depthBackend": "Depth backend",
                    "cloudMinimumSupport": "Minimum cloud support",
                    "cloudReprojectionTolerancePixels": "Cloud reprojection tolerance",
                    "fusionVoxelSize": "Fusion voxel size", "faceLimit": "Face limit", "textureSize": "Texture size",
                    "target": "Target stage", "localReconstruction": "Local reconstruction",
                ]
                for key in labels.keys.sorted() where values[key] != nil {
                    let value = values[key]!
                    let text: String
                    if JSONSerialization.isValidJSONObject(value),
                        let bytes = try? JSONSerialization.data(withJSONObject: value, options: [.sortedKeys]),
                        let string = String(data: bytes, encoding: .utf8)
                    {
                        text = string
                    } else {
                        text = String(describing: value)
                    }
                    canvas.row(labels[key]!, text)
                }
            }
        } else {
            canvas.note(
                "Detailed statistics were not retained in this older result. Reprocess or generate a fresh desktop report."
            )
        }
        canvas.finish()
        return output as Data
    }
}

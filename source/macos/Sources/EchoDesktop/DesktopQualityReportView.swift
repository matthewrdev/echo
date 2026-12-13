import EchoMobile
import SwiftUI

struct DesktopQualityReportView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var report: DesktopReview?
    @State private var error: String?

    var body: some View {
        Group {
            if let report {
                TabView {
                    QualityReportView(
                        review: report,
                        photoURL: { id in
                            workspace.inspection?.project.images.first { $0.id == id }.map {
                                URL(fileURLWithPath: workspace.root).appendingPathComponent($0.source)
                            }
                        }
                    ) { id in
                        workspace.selectedPhotoID = id
                        workspace.sheet = .photo
                    }.tabItem { Label("Quality report", systemImage: "doc.text") }
                    FlightComparisonView(review: report).tabItem { Label("Flight comparison", systemImage: "map") }
                    DesktopCoverageView(workspace: workspace)
                        .tabItem { Label("Coverage strength", systemImage: "circle.hexagongrid") }
                }
            } else if let error {
                ContentUnavailableView("Report unavailable", systemImage: "doc.text", description: Text(error))
            } else {
                ProgressView("Analysing the saved reconstruction…")
            }
        }.task {
            do { report = try await workspace.loadQualityReport() } catch { self.error = error.localizedDescription }
        }
    }
}

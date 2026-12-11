import EchoMobile
import SwiftUI

struct DesktopQualityReportView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var report: DesktopReview?
    @State private var error: String?

    var body: some View {
        Group {
            if let report {
                QualityReportView(review: report) { id in
                    workspace.selectedPhotoID = id
                    workspace.sheet = .photo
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

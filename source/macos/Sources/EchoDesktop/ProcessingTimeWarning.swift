import SwiftUI

struct ProcessingTimeWarning: View {
    let message: String

    var body: some View {
        Image(systemName: "exclamationmark.triangle.fill")
            .font(.caption)
            .foregroundStyle(.orange)
            .help("May significantly increase processing time. " + message)
            .accessibilityLabel("Processing time warning")
            .accessibilityValue(message)
    }
}

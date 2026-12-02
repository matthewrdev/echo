import SwiftUI

struct ProcessingSettingLabel: View {
    let title: String
    var warning: String? = nil

    var body: some View {
        HStack(spacing: 5) {
            Text(title)
            if let warning {
                ProcessingTimeWarning(message: warning)
            }
        }
    }
}

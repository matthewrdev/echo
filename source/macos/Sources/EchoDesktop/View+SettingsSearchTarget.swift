import SwiftUI

extension View {
    func settingsSearchTarget(_ key: ProcessingSettingsKey) -> some View {
        modifier(SettingsSearchTarget(key: key))
    }
}

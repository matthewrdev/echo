import SwiftUI

struct SettingsSearchTarget: ViewModifier {
    let targetID: String
    @Environment(\.settingsSearch) private var search

    private var matched: Bool { search.matchedKeys.contains(targetID) }
    private var focused: Bool { matched && search.focusedKey == targetID }

    func body(content: Content) -> some View {
        content
            .background {
                if matched {
                    RoundedRectangle(cornerRadius: 6)
                        .fill(focused ? Color.accentColor.opacity(0.16) : Color.yellow.opacity(0.18))
                        .padding(-4)
                }
            }
            .overlay {
                if matched {
                    RoundedRectangle(cornerRadius: 6)
                        .strokeBorder(
                            focused ? Color.accentColor : Color.orange.opacity(0.6), lineWidth: focused ? 2 : 1
                        )
                        .padding(-4)
                        .allowsHitTesting(false)
                }
            }
            .id(targetID)
    }
}

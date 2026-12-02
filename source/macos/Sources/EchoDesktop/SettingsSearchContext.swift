struct SettingsSearchContext {
    var matchedKeys: Set<String> = []
    var focusedKey: String?

    func matches(_ key: ProcessingSettingsKey) -> Bool {
        matchedKeys.contains(key.rawValue)
    }
}

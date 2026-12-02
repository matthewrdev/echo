struct SettingsSearchResult: Identifiable {
    let item: SettingsSearchItem
    let score: Int

    var id: String { item.id }
}

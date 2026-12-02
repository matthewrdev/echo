import Foundation

struct SettingsSearchIndex {
    let items: [SettingsSearchItem]

    init(items: [SettingsSearchItem] = SettingsSearchCatalog().items) {
        self.items = items
    }

    func search(_ query: String) -> [SettingsSearchResult] {
        let ignored: Set<String> = [
            "a", "an", "and", "are", "can", "do", "does", "for", "how", "i", "in", "is", "it", "me", "my",
            "of", "on", "or", "the", "to", "with", "want", "please", "setting", "settings", "make",
            "use", "using", "find", "change", "adjust", "more", "less", "increase", "decrease", "reduce", "improve",
            "enable", "disable", "turn", "off",
        ]
        let terms = tokens(query).filter { !ignored.contains($0) }
        guard !terms.isEmpty else { return [] }
        return items.compactMap { item in
            let title = tokens(item.title)
            let concepts = tokens(item.concepts + " " + item.key.rawValue)
            let section = tokens(item.sectionTitle + " " + (item.stage?.shortTitle ?? ""))
            var total = 0
            for term in terms {
                let score = max(
                    match(term, in: title) * 3,
                    match(term, in: concepts) * 2,
                    match(term, in: section))
                guard score > 0 else { return nil }
                total += score
            }
            if title.joined(separator: " ") == terms.joined(separator: " ") { total += 100 }
            return SettingsSearchResult(item: item, score: total)
        }.sorted {
            if $0.score != $1.score { return $0.score > $1.score }
            return $0.id < $1.id
        }
    }

    private func tokens(_ text: String) -> [String] {
        let spaced = text.replacingOccurrences(of: "([a-z])([A-Z])", with: "$1 $2", options: .regularExpression)
        return spaced.folding(
            options: [.diacriticInsensitive, .caseInsensitive], locale: Locale(identifier: "en_US_POSIX")
        )
        .split(whereSeparator: { !$0.isLetter && !$0.isNumber }).map(String.init)
    }

    private func match(_ term: String, in words: [String]) -> Int {
        if words.contains(term) { return 4 }
        if term.count >= 3 && words.contains(where: { $0.hasPrefix(term) }) { return 3 }
        if term.count >= 5 && words.contains(where: { $0.count >= 5 && term.hasPrefix($0) }) { return 2 }
        if term.count >= 5 && words.contains(where: { closeSpelling(term, $0) }) { return 1 }
        return 0
    }

    private func closeSpelling(_ left: String, _ right: String) -> Bool {
        let a = Array(left)
        let b = Array(right)
        let limit = a.count >= 8 ? 2 : 1
        guard b.count >= 5, abs(a.count - b.count) <= limit else { return false }
        var previous = Array(0...b.count)
        for (row, letter) in a.enumerated() {
            var current = [row + 1]
            for (column, other) in b.enumerated() {
                current.append(
                    min(current[column] + 1, previous[column + 1] + 1, previous[column] + (letter == other ? 0 : 1)))
            }
            if current.min()! > limit { return false }
            previous = current
        }
        return previous[b.count] <= limit
    }
}

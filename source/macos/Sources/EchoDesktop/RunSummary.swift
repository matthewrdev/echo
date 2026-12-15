import Foundation

struct RunSummary: Decodable, Equatable, Identifiable {
    let id: String
    let status: String
    let target: String
    let created: String

    var displayDate: String {
        let date =
            (try? Date.ISO8601FormatStyle(includingFractionalSeconds: true).parse(created))
            ?? (try? Date.ISO8601FormatStyle().parse(created))
        return date?.formatted(date: .long, time: .shortened) ?? created
    }
}

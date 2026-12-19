import Foundation

/// Echo Host replaces jobs.json atomically. Keep each decoded snapshot until the file changes.
public actor HostJobRegistry {
    private let file: URL
    private var version: [FileAttributeKey: NSObject]?
    private var jobs: [EchoHostJob] = []

    public init(environment: [String: String], home: URL) {
        let root =
            environment["ECHO_HOST_HOME"].map { URL(fileURLWithPath: $0) }
            ?? home.appendingPathComponent(".echo/host")
        file = root.appendingPathComponent("jobs.json")
    }

    public func read() throws -> [EchoHostJob] {
        do {
            let attributes = try FileManager.default.attributesOfItem(atPath: file.path)
            let current = attributes.filter { [.systemFileNumber, .modificationDate, .size].contains($0.key) }
                .compactMapValues { $0 as? NSObject }
            if current != version {
                let data = try Data(contentsOf: file)
                jobs = try JSONDecoder().decode(HostJobSnapshot.self, from: data).jobs
                version = current
            }
            return jobs
        } catch let error as CocoaError where error.code == .fileNoSuchFile || error.code == .fileReadNoSuchFile {
            version = nil
            jobs = []
            return []
        }
    }
}

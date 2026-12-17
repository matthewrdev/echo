import EchoMobile
import Foundation
import SQLite3

actor PhotoLocationIndex {
    private let directory: URL
    private let read: @Sendable (URL) -> PhotoLocation?

    init(directory: URL, read: @escaping @Sendable (URL) -> PhotoLocation?) {
        self.directory = directory
        self.read = read
    }

    func remove(project: UUID) {
        try? FileManager.default.removeItem(at: databaseURL(project))
    }

    private func databaseURL(_ project: UUID) -> URL {
        directory.appendingPathComponent("locations-v1-\(project).sqlite")
    }

    func refresh(project: UUID, photos: [URL]) -> [LocatedPhoto] {
        locations(project: project, photos: photos, prune: true)
    }

    func insert(project: UUID, photo: URL) -> LocatedPhoto? {
        locations(project: project, photos: [photo], prune: false).first
    }

    private func locations(project: UUID, photos: [URL], prune: Bool) -> [LocatedPhoto] {
        do {
            return try update(at: databaseURL(project), photos: photos, prune: prune)
        } catch is CancellationError {
            return []
        } catch {
            // Originals remain authoritative when the disposable cache is unavailable.
            return photos.compactMap { url in read(url).map { LocatedPhoto(url: url, location: $0) } }
        }
    }

    func synchronize(project: UUID, photos: [URL], rebuild: Bool) throws -> [LocatedPhoto] {
        let url = databaseURL(project)
        guard rebuild else { return try update(at: url, photos: photos, prune: true) }

        // Keep the previous database usable until every original has been scanned.
        let temporary = directory.appendingPathComponent("\(UUID()).sqlite")
        defer { try? FileManager.default.removeItem(at: temporary) }
        let result = try update(at: temporary, photos: photos, prune: true)
        try Task.checkCancellation()
        if FileManager.default.fileExists(atPath: url.path) {
            _ = try FileManager.default.replaceItemAt(url, withItemAt: temporary)
        } else {
            try FileManager.default.moveItem(at: temporary, to: url)
        }
        return result
    }

    func summary(project: UUID) throws -> PhotoLocationSummary? {
        let url = databaseURL(project)
        guard FileManager.default.fileExists(atPath: url.path) else { return nil }
        let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
        var db: OpaquePointer?
        defer { sqlite3_close(db) }
        try check(sqlite3_open_v2(url.path, &db, SQLITE_OPEN_READONLY, nil))
        let sql = """
            SELECT count(*), count(latitude), min(latitude), max(latitude), min(longitude), max(longitude),
                   (SELECT refreshed FROM metadata WHERE id=1)
            FROM photos
            """
        let query = try prepare(sql, in: db)
        defer { sqlite3_finalize(query) }
        try check(sqlite3_step(query), expected: SQLITE_ROW)
        let refreshed =
            sqlite3_column_type(query, 6) == SQLITE_NULL
            ? nil : Date(timeIntervalSince1970: sqlite3_column_double(query, 6))
        return PhotoLocationSummary(
            bytes: Int64(size), refreshed: refreshed, count: Int(sqlite3_column_int64(query, 0)),
            located: Int(sqlite3_column_int64(query, 1)),
            latitude: sqlite3_column_double(query, 2)...sqlite3_column_double(query, 3),
            longitude: sqlite3_column_double(query, 4)...sqlite3_column_double(query, 5))
    }

    private func update(at url: URL, photos: [URL], prune: Bool) throws -> [LocatedPhoto] {
        var db: OpaquePointer?
        defer { sqlite3_close(db) }
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try check(sqlite3_open(url.path, &db))
        let schema = """
            CREATE TABLE IF NOT EXISTS photos (
                name TEXT PRIMARY KEY, size INTEGER, modified REAL, inode INTEGER,
                latitude REAL, longitude REAL, accuracy REAL, heading REAL, horizontalFov REAL,
                pitch REAL, roll REAL, verticalFov REAL, altitude REAL
            );
            CREATE TABLE IF NOT EXISTS metadata (id INTEGER PRIMARY KEY, refreshed REAL);
            BEGIN;
            """
        try check(sqlite3_exec(db, schema, nil, nil, nil))
        let result = try lookup(photos, in: db)
        if prune {
            try removeMissing(Set(photos.map(\.lastPathComponent)), in: db)
            let stamp = try prepare("INSERT OR REPLACE INTO metadata VALUES (1, ?)", in: db)
            defer { sqlite3_finalize(stamp) }
            try check(sqlite3_bind_double(stamp, 1, Date().timeIntervalSince1970))
            try check(sqlite3_step(stamp), expected: SQLITE_DONE)
        }
        try Task.checkCancellation()
        try check(sqlite3_exec(db, "COMMIT", nil, nil, nil))
        return result
    }

    private func lookup(_ photos: [URL], in db: OpaquePointer?) throws -> [LocatedPhoto] {
        let query = try prepare("SELECT * FROM photos WHERE name=? AND size=? AND modified=? AND inode=?", in: db)
        defer { sqlite3_finalize(query) }
        let save = try prepare("INSERT OR REPLACE INTO photos VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)", in: db)
        defer { sqlite3_finalize(save) }
        var result: [LocatedPhoto] = []
        for url in photos {
            try Task.checkCancellation()
            let attributes = try FileManager.default.attributesOfItem(atPath: url.path)
            guard let size = attributes[.size] as? NSNumber, let modified = attributes[.modificationDate] as? Date,
                let inode = attributes[.systemFileNumber] as? NSNumber
            else { throw MobileError("Could not inspect \(url.lastPathComponent).") }
            for statement in [query, save] {
                sqlite3_reset(statement)
                try bind(url.lastPathComponent, to: statement)
                try check(sqlite3_bind_int64(statement, 2, size.int64Value))
                try check(sqlite3_bind_double(statement, 3, modified.timeIntervalSince1970))
                try check(sqlite3_bind_int64(statement, 4, inode.int64Value))
            }
            let location: PhotoLocation?
            let status = sqlite3_step(query)
            if status == SQLITE_ROW {
                location = decode(query)
            } else {
                try check(status, expected: SQLITE_DONE)
                location = read(url)
                let values = [
                    location?.latitude, location?.longitude, location?.accuracy, location?.heading,
                    location?.horizontalFieldOfView, location?.pitch, location?.roll,
                    location?.verticalFieldOfView, location?.altitude,
                ]
                for (offset, value) in values.enumerated() {
                    let column = Int32(offset + 5)
                    if let value {
                        try check(sqlite3_bind_double(save, column, value))
                    } else {
                        try check(sqlite3_bind_null(save, column))
                    }
                }
                try check(sqlite3_step(save), expected: SQLITE_DONE)
            }
            if let location { result.append(LocatedPhoto(url: url, location: location)) }
        }
        return result
    }

    private func decode(_ statement: OpaquePointer) -> PhotoLocation? {
        func value(_ column: Int32) -> Double? {
            sqlite3_column_type(statement, column) == SQLITE_NULL ? nil : sqlite3_column_double(statement, column)
        }
        guard let latitude = value(4), let longitude = value(5) else { return nil }
        return PhotoLocation(
            latitude: latitude, longitude: longitude, accuracy: value(6), heading: value(7),
            horizontalFieldOfView: value(8), pitch: value(9), roll: value(10), verticalFieldOfView: value(11),
            altitude: value(12))
    }

    private func removeMissing(_ names: Set<String>, in db: OpaquePointer?) throws {
        let query = try prepare("SELECT name FROM photos", in: db)
        defer { sqlite3_finalize(query) }
        var missing: [String] = []
        var status = sqlite3_step(query)
        while status == SQLITE_ROW {
            let name = String(cString: sqlite3_column_text(query, 0))
            if !names.contains(name) { missing.append(name) }
            status = sqlite3_step(query)
        }
        try check(status, expected: SQLITE_DONE)
        let delete = try prepare("DELETE FROM photos WHERE name=?", in: db)
        defer { sqlite3_finalize(delete) }
        for name in missing {
            sqlite3_reset(delete)
            try bind(name, to: delete)
            try check(sqlite3_step(delete), expected: SQLITE_DONE)
        }
    }

    private func prepare(_ sql: String, in db: OpaquePointer?) throws -> OpaquePointer {
        var statement: OpaquePointer?
        try check(sqlite3_prepare_v2(db, sql, -1, &statement, nil))
        guard let statement else { throw MobileError("Missing location query.") }
        return statement
    }

    private func bind(_ name: String, to statement: OpaquePointer) throws {
        try check(sqlite3_bind_text(statement, 1, name, -1, unsafeBitCast(-1, to: sqlite3_destructor_type.self)))
    }

    private func check(_ code: Int32, expected: Int32 = SQLITE_OK) throws {
        guard code == expected else { throw MobileError(String(cString: sqlite3_errstr(code))) }
    }
}

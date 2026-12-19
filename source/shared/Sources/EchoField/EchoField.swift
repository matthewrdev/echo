import CryptoKit
import EchoMobile
import Foundation

@main
struct EchoField {
    private let files: FileManager
    private let extractor: VideoFrameExtractor
    private let encoder: JSONEncoder

    private let usage = """
        echo field check <photo-directory> [review.json]
        echo field video <movie> <output-directory>
        echo field notes <capture-directory>
        echo field note <capture-directory> <text> [photo]
        echo field path <capture-directory>
        echo field scan <file.echoscan> <new-output-directory>

        Check scans supported images in one directory. Pass a saved Echo review for alignment and angle checks.
        Video writes up to 180 distinct JPEG frames without GPS. Existing files are preserved.
        Notes and path use field-notes.json and capture-path.json in the specified capture directory.
        """

    static func main() async {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        encoder.dateEncodingStrategy = .iso8601
        let app = EchoField(files: .default, extractor: VideoFrameExtractor(), encoder: encoder)
        do {
            try await app.run(Array(CommandLine.arguments.dropFirst()))
        } catch {
            FileHandle.standardError.write(Data((error.localizedDescription + "\n").utf8))
            exit(1)
        }
    }

    private func run(_ args: [String]) async throws {
        switch (args.first, args.count) {
        case (nil, _), ("--help", 1), ("help", 1), ("-h", 1): print(usage)
        case ("check", 2...3): try check(URL(fileURLWithPath: args[1]), reviewFile: args.count == 3 ? args[2] : nil)
        case ("video", 3):
            let output = URL(fileURLWithPath: args[2], isDirectory: true)
            try files.createDirectory(at: output, withIntermediateDirectories: true)
            let writer = FrameWriter(directory: output)
            try await extractor.extract(from: URL(fileURLWithPath: args[1])) { data in
                try await writer.save(data)
            } progress: { _ in
            }
            try emit(await writer.paths)
        case ("notes", 2):
            try emit(FieldNoteStore(directory: try directory(args[1]), files: files).read())
        case ("note", 3...4):
            let store = FieldNoteStore(directory: try directory(args[1]), files: files)
            let photo = args.count == 4 ? URL(fileURLWithPath: args[3]) : nil
            if let photo, !files.isReadableFile(atPath: photo.path) { throw MobileError("Unreadable photo.") }
            let note = try FieldNote(
                text: args[2], photo: photo, location: photo.flatMap(PhotoLocation.read), audio: nil)
            try store.save([note] + store.read())
            try emit(note)
        case ("scan", 3):
            let archive = ScanArchive(files: files)
            let scan = try archive.load(URL(fileURLWithPath: args[1]))
            try archive.export(scan, into: URL(fileURLWithPath: args[2], isDirectory: true))
            try emit(["triangles": scan.triangleCount, "vertices": scan.vertexCount, "photos": scan.photos.count])
        case ("path", 2):
            let url = try directory(args[1]).appendingPathComponent("capture-path.json")
            try emit(JSONDecoder().decode(CapturePath.self, from: Data(contentsOf: url)))
        default: throw MobileError(usage)
        }
    }

    private func directory(_ path: String) throws -> URL {
        let url = URL(fileURLWithPath: path)
        guard try url.resourceValues(forKeys: [.isDirectoryKey]).isDirectory == true else {
            throw MobileError("Choose an existing directory.")
        }
        return url
    }

    private func check(_ folder: URL, reviewFile: String?) throws {
        let photos = try files.contentsOfDirectory(
            at: folder, includingPropertiesForKeys: [.isRegularFileKey], options: .skipsHiddenFiles
        )
        .filter { url in
            let image = ["jpg", "jpeg", "png", "heic", "heif", "tiff", "tif"].contains(url.pathExtension.lowercased())
            return image && (try? url.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile) == true
        }.sorted { $0.path < $1.path }
        guard !photos.isEmpty else { throw MobileError("No supported photos found.") }
        var hashes: [URL: String] = [:]
        var review: DesktopReview?
        if let reviewFile {
            let decoded = try JSONDecoder().decode(
                DesktopReview.self, from: Data(contentsOf: URL(fileURLWithPath: reviewFile)))
            try decoded.validate()
            review = decoded
            for photo in photos {
                let data = try Data(contentsOf: photo, options: .mappedIfSafe)
                hashes[photo] = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
            }
        }
        try emit(FieldCheck(results: CaptureQualityAnalyzer.analyze(photos), review: review, hashes: hashes))
    }

    private func emit<T: Encodable>(_ value: T) throws {
        FileHandle.standardOutput.write(try encoder.encode(value) + Data([10]))
    }
}

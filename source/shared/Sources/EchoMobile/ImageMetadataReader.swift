import Foundation
import ImageIO

public struct ImageMetadataReader: Sendable {
    public init() {}
    public func read(_ url: URL) throws -> [ImageMetadataEntry] {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else {
            throw MobileError("Cannot read this image.")
        }
        var values: [String: String] = ["File / Name": url.lastPathComponent]
        let info = try url.resourceValues(forKeys: [.fileSizeKey, .creationDateKey, .contentModificationDateKey])
        values["File / Bytes"] = info.fileSize.map(String.init)
        values["File / Created"] = info.creationDate?.ISO8601Format()
        values["File / Modified"] = info.contentModificationDate?.ISO8601Format()
        values["File / Image type"] = CGImageSourceGetType(source) as String?
        values["File / Image count"] = String(CGImageSourceGetCount(source))
        if let container = CGImageSourceCopyProperties(source, nil) {
            flatten(container, path: "Container", into: &values)
        }
        for index in 0..<CGImageSourceGetCount(source) {
            let prefix = index == 0 ? "Image" : "Image \(index + 1)"
            if let properties = CGImageSourceCopyPropertiesAtIndex(source, index, nil) {
                flatten(properties, path: prefix, into: &values)
            }
            if let metadata = CGImageSourceCopyMetadataAtIndex(source, index, nil) {
                CGImageMetadataEnumerateTagsUsingBlock(
                    metadata, nil, [kCGImageMetadataEnumerateRecursively: true] as CFDictionary
                ) { path, tag in
                    if let value = CGImageMetadataTagCopyValue(tag) {
                        flatten(value, path: prefix + " / XMP / " + (path as String), into: &values)
                    }
                    return true
                }
            }
        }
        return values.keys.sorted().map { ImageMetadataEntry(key: $0, value: values[$0]!) }
    }

    private func flatten(_ value: Any, path: String, into values: inout [String: String]) {
        if let dictionary = value as? [String: Any] {
            for key in dictionary.keys.sorted() { flatten(dictionary[key]!, path: path + " / " + key, into: &values) }
        } else if let array = value as? [Any] {
            for (index, item) in array.enumerated() { flatten(item, path: path + " [\(index)]", into: &values) }
        } else if let data = value as? Data {
            values[path] = "\(data.count) bytes · " + data.map { String(format: "%02x", $0) }.joined()
        } else {
            values[path] = String(describing: value)
        }
    }
}

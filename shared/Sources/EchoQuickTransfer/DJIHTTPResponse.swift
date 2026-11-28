import Foundation

struct DJIHTTPResponse {
    private var buffer = Data()
    private var contentLength: Int?
    private var headerLength = 0
    let limit: Int
    let range: Bool

    init(limit: Int, range: Bool) {
        self.limit = limit
        self.range = range
    }

    var complete: Bool {
        guard let contentLength else { return false }
        return buffer.count - headerLength == contentLength
    }

    var body: Data { Data(buffer.dropFirst(headerLength)) }

    mutating func append(_ data: Data) throws {
        guard buffer.count + data.count <= limit + 16_384 else { throw invalid() }
        buffer.append(data)
        if contentLength == nil {
            guard let end = buffer.range(of: Data([13, 10, 13, 10])) else {
                guard buffer.count <= 16_384 else { throw invalid() }
                return
            }
            headerLength = end.upperBound
            guard headerLength <= 16_384,
                let text = String(data: buffer.prefix(end.lowerBound), encoding: .ascii)
            else { throw invalid() }
            let lines = text.components(separatedBy: "\r\n")
            let status = lines[0].split(separator: " ")
            let expected = range ? "206" : "200"
            guard status.count >= 2, status[0] == "HTTP/1.1" || status[0] == "HTTP/1.0",
                status[1] == Substring(expected)
            else {
                throw QuickTransferError("The drone did not return the requested photo data.")
            }
            var headers: [String: String] = [:]
            for line in lines.dropFirst() {
                guard let separator = line.firstIndex(of: ":") else { throw invalid() }
                let name = line[..<separator].lowercased()
                guard headers[name] == nil else { throw invalid() }
                headers[name] = line[line.index(after: separator)...].trimmingCharacters(in: .whitespaces)
            }
            guard headers["transfer-encoding"] == nil,
                let length = headers["content-length"].flatMap(Int.init), length > 0, length <= limit
            else {
                throw invalid()
            }
            if range {
                guard let value = headers["content-range"], value.hasPrefix("bytes 0-"),
                    let slash = value.firstIndex(of: "/"),
                    let last = Int(value[value.index(value.startIndex, offsetBy: 8)..<slash]),
                    last == length - 1
                else { throw invalid() }
            }
            contentLength = length
        }
        if let contentLength, buffer.count - headerLength > contentLength { throw invalid() }
    }

    private func invalid() -> QuickTransferError {
        QuickTransferError("The drone returned an incomplete, oversized, or unsupported photo response.")
    }
}

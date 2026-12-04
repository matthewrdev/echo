import Foundation

@testable import EchoDesktop

final class TestPhotoTrimmingCLIClient: CLIClient {
    var arguments: [String] = []
    var options: PhotoTrimmingOptions?

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        self.arguments = arguments
        if let index = arguments.firstIndex(of: "--settings") {
            options = try JSONDecoder().decode(
                PhotoTrimmingOptions.self, from: Data(contentsOf: URL(fileURLWithPath: arguments[index + 1])))
        }
        return Data(
            #"{"applied":false,"plan":{"projectId":"project","revision":12,"enabledBefore":4,"enabledAfter":4,"duplicateCount":0,"groups":[]}}"#
                .utf8)
    }
}

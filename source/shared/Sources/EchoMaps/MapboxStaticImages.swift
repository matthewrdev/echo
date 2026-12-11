import Combine
import Foundation

public final class MapboxStaticImages: ObservableObject {
    private let session: URLSession

    public init(session: URLSession) { self.session = session }

    public func load(center: MapCoordinate, zoom: Double, token: String) async throws -> Data {
        guard token.hasPrefix("pk.") else { throw URLError(.userAuthenticationRequired) }
        let position = "\(center.longitude),\(center.latitude),\(zoom)"
        var url = URLComponents(
            string: "https://api.mapbox.com/styles/v1/mapbox/satellite-v9/static/\(position)/1024x1024")!
        url.queryItems = [URLQueryItem(name: "access_token", value: token)]
        var request = URLRequest(url: url.url!)
        request.timeoutInterval = 30
        let (data, response) = try await session.data(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        return data
    }
}

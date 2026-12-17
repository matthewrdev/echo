import CoreLocation
import EchoMobile
import Foundation

struct LocatedPhoto: Identifiable, Equatable, Sendable {
    let url: URL
    let location: PhotoLocation
    var id: URL { url }
    var coordinate: CLLocationCoordinate2D {
        CLLocationCoordinate2D(latitude: location.latitude, longitude: location.longitude)
    }
}

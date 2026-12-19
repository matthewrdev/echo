public protocol GeographicCoordinate {
    var latitude: Double { get }
    var longitude: Double { get }
    var altitude: Double? { get }
    func moved(latitude: Double, longitude: Double, altitude: Double?) -> Self
}

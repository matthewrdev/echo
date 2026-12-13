import Foundation

final class FlightXMLNode {
    let name: String
    let attributes: [String: String]
    var text = ""
    var children: [FlightXMLNode] = []
    init(name: String, attributes: [String: String] = [:]) {
        self.name = name
        self.attributes = attributes
    }
    func child(_ name: String) -> FlightXMLNode? { children.first { $0.name == name } }
    func descendants(_ name: String) -> [FlightXMLNode] {
        children.flatMap { ($0.name == name ? [$0] : []) + $0.descendants(name) }
    }
}

import Foundation

final class FlightXMLParser: NSObject, XMLParserDelegate {
    private var stack: [FlightXMLNode] = []
    private var count = 0
    private var root: FlightXMLNode?

    func read(_ data: Data) throws -> FlightXMLNode {
        guard data.count <= 16 * 1024 * 1024,
            let text = String(data: data, encoding: .utf8),
            !text.localizedCaseInsensitiveContains("<!DOCTYPE"), !text.localizedCaseInsensitiveContains("<!ENTITY")
        else { throw MobileError("Flight XML must be UTF-8, without external entities, and under 16 MB.") }
        let parser = XMLParser(data: data)
        parser.shouldResolveExternalEntities = false
        parser.delegate = self
        guard parser.parse(), let root else { throw MobileError("Invalid or oversized flight XML.") }
        return root
    }
    func parser(
        _ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?, qualifiedName qName: String?,
        attributes attributeDict: [String: String]
    ) {
        count += 1
        guard count <= 200000, stack.count < 64 else {
            parser.abortParsing()
            return
        }
        let node = FlightXMLNode(
            name: elementName.split(separator: ":").last.map(String.init) ?? elementName, attributes: attributeDict)
        if let parent = stack.last { parent.children.append(node) } else { root = node }
        stack.append(node)
    }
    func parser(_ parser: XMLParser, foundCharacters string: String) { stack.last?.text += string }
    func parser(
        _ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?, qualifiedName qName: String?
    ) { _ = stack.popLast() }
}

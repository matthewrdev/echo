import Foundation

public struct MapScene: Codable {
    public var controlBottomInset: Double
    public var identity: String
    public var style: String
    public var fitMaxZoom: Double
    public var markers: [MapMarker]
    public var shapes: [MapShape]
    public var focus: [MapCoordinate]
    public var image: MapImageOverlay?
    public var picking: Bool
    public var interactive: Bool
    public var boxSelection: Bool

    public init(
        identity: String, style: String = "satellite-streets-v12", markers: [MapMarker] = [], shapes: [MapShape] = [],
        focus: [MapCoordinate] = [], image: MapImageOverlay? = nil, picking: Bool = false, boxSelection: Bool = false,
        interactive: Bool = true, fitMaxZoom: Double = 18, controlBottomInset: Double = 100
    ) {
        self.controlBottomInset = controlBottomInset
        self.identity = identity
        self.style = style
        self.fitMaxZoom = min(22, max(1, fitMaxZoom))
        self.markers = markers
        self.shapes = shapes
        self.focus = focus
        self.image = image
        self.picking = picking
        self.boxSelection = boxSelection
        self.interactive = interactive
    }
}

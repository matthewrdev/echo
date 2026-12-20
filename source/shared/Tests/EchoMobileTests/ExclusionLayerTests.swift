import XCTest

@testable import EchoMobile

final class ExclusionLayerTests: XCTestCase {
    private let response = """
        {"numberMatched":1,"timeStamp":"2026-11-30T00:00:00Z","features":[
          {"properties":{"prims_id":3342,"name":"Mount Arapiles-Tooan State Park"},
           "geometry":{"type":"MultiPolygon","coordinates":[
              [[[141.8,-36.7],[141.81,-36.7],[141.81,-36.71],[141.8,-36.7]]],
              [[[141.6,-36.8],[141.61,-36.8],[141.61,-36.81],[141.6,-36.8]]]
           ]}}]}
        """

    func testSharedClipFiltersDoNotTurnCameraTargetsIntoOutputBoundaries() throws {
        var output = SharedOutput(name: "Cliff")
        output.usesClipFilters = true
        output.geoPolygonIds = nil
        var camera = SharedFilter(kind: "geographic")
        camera.polygonIds = ["camera"]
        var clip = SharedFilter(kind: "clip")
        clip.polygonMode = "include"
        clip.polygonIds = ["output"]
        output.filters = [camera, clip]
        let polygons = ["camera", "output"].map { SharedPolygon(id: $0, name: $0, vertices: []) }
        var saved = try JSONDecoder().decode(SharedOutput.self, from: JSONEncoder().encode(output))
        XCTAssertEqual(saved.crops(in: polygons).map(\.id), ["output"])
        saved.filters[1].enabled = false
        XCTAssertTrue(saved.crops(in: polygons).isEmpty)
        saved.filters.removeLast()
        XCTAssertTrue(saved.crops(in: polygons).isEmpty)
    }

    func testParkSyncAndOfflineOverlay() throws {
        var filter = SharedFilter(kind: "excludeArea")
        filter.polygonMode = "cameraLocation"
        filter.imageSets = ["DJI", "Flight 2"]
        filter.bufferMetres = 4
        filter.boundary = try ArapilesBoundary().decode(Data(response.utf8))
        var output = SharedOutput(name: "Survey")
        output.filters = [filter]
        let snapshot = SharedProjectSnapshot(
            projectId: "test", revision: 1, settings: [:], outputs: [output],
            polygons: [], demNames: [:], imageSets: filter.imageSets, imageIds: [], trackVersion: "absent")
        var local = CaptureOutputs()
        local.accept(snapshot, name: "Mac")
        local.activeID = output.id
        let saved = try JSONDecoder().decode(CaptureOutputs.self, from: JSONEncoder().encode(local))
        let synced = try XCTUnwrap(saved.active?.filters.first)
        XCTAssertEqual(synced, filter)
        let layer = try XCTUnwrap(ExclusionLayer(filter: synced, polygons: saved.polygons))
        XCTAssertEqual(layer.shapes.count, 2)
        XCTAssertEqual(layer.shapes.first?.coordinates.count, 3)
        XCTAssertEqual(layer.shapes.first?.coordinates.first?.latitude, -36.7)
        XCTAssertTrue(layer.scope.contains("Flight 2"))
        XCTAssertTrue(try SharedProjectMerge(local: saved, remote: snapshot, track: nil).changes.isEmpty)
        local.outputs[0].filters[0].enabled = false
        let changes = try SharedProjectMerge(local: local, remote: snapshot, track: nil).changes
        let disabled = try XCTUnwrap(changes.outputs.first?.filters.first)
        XCTAssertEqual(disabled.boundary, filter.boundary)
        XCTAssertNil(ExclusionLayer(filter: disabled, polygons: []))
    }

    func testMapWithoutActiveOutputShowsAllSyncedGeometryOnce() throws {
        var park = SharedFilter(kind: "excludeArea")
        park.boundary = try ArapilesBoundary().decode(Data(response.utf8))
        var focal = SharedFilter(kind: "geographic")
        focal.polygonIds = ["a"]
        var first = SharedOutput(name: "Atridae")
        first.filters = [focal, park]
        first.geoPolygonIds = ["a"]
        var second = SharedOutput(name: "Bard")
        park.id = "copy"
        second.filters = [park]
        second.geoPolygonIds = ["b"]
        var local = CaptureOutputs()
        local.outputs = [first, second]
        local.polygons = [
            SharedPolygon(id: "a", name: first.name, vertices: []),
            SharedPolygon(id: "b", name: second.name, vertices: []),
        ]
        let all = CaptureMapLayers(outputs: local, allRegions: false)
        XCTAssertEqual(all.boundaries.map(\.id), ["a", "b"])
        XCTAssertEqual(all.focal.map(\.id), ["a"])
        XCTAssertEqual(all.exclusions.count, 1)
        local.activeID = second.id
        let selected = CaptureMapLayers(outputs: local, allRegions: false)
        XCTAssertEqual(selected.boundaries.map(\.id), ["b"])
        XCTAssertTrue(selected.focal.isEmpty)
        XCTAssertEqual(CaptureMapLayers(outputs: local, allRegions: true).boundaries.count, 2)
        XCTAssertEqual(local.activeID, second.id)
    }

    func testRejectIncompleteAndUnrelatedFeatures() {
        for invalid in [
            response.replacingOccurrences(of: "Matched\":1", with: "Matched\":2"),
            response.replacingOccurrences(of: "3342", with: "3343"),
            response.replacingOccurrences(of: "141.81", with: "151.81"),
        ] {
            XCTAssertThrowsError(try ArapilesBoundary().decode(Data(invalid.utf8)))
        }
    }
}

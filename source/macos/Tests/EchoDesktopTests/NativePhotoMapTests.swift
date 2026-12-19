import MapKit
import SwiftUI
import XCTest

@testable import EchoDesktop

final class NativePhotoMapTests: XCTestCase {
    @MainActor
    func testSavedGpsPolygonsSurviveCameraFiltering() throws {
        let settings = try JSONDecoder().decode(
            ProcessingSettings.self,
            from: Data(
                """
                {"gpsPolygons":[{"id":"crop","mode":"include","vertices":[
                    {"latitude":-33,"longitude":150},{"latitude":-33,"longitude":150.001},
                    {"latitude":-33.001,"longitude":150}]}]}
                """.utf8))
        let saved = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: saved, to: settings), .fusion)
        var map = NativePhotoMap(
            cameras: try cameras(), identity: "project", satellite: true,
            selected: .constant(nil), gpsPolygons: settings.gpsPolygons)
        let polygon = try XCTUnwrap(map.scene.shapes.last)
        map = NativePhotoMap(
            cameras: [], identity: "project", satellite: true,
            selected: .constant(nil), gpsPolygons: settings.gpsPolygons)
        XCTAssertEqual(map.scene.shapes.count, 1)
        XCTAssertEqual(map.scene.shapes[0].coordinates.map(\.latitude), polygon.coordinates.map(\.latitude))
        XCTAssertEqual(polygon.color, "#30b050")
        XCTAssertEqual(polygon.coordinates.count, 3)
    }

    @MainActor
    func testBoxHighlightsMultipleCamerasAndEnablesBoxSelection() throws {
        let cameras = try cameras()
        let map = NativePhotoMap(
            cameras: cameras, identity: "project", satellite: true,
            selected: .constant(nil), boxed: Set(cameras.map(\.id)), boxSelection: { _ in })
        XCTAssertTrue(map.scene.markers.allSatisfy(\.selected))
        XCTAssertTrue(map.scene.boxSelection)
        let renderer = PhotoMapRenderer(identity: "project", cameras: cameras, selected: nil, selection: { _ in })
        XCTAssertEqual(renderer.cameraIDs(in: CGRect(origin: .zero, size: renderer.size)), Set(cameras.map(\.id)))
        XCTAssertEqual(renderer.cameraIDs(in: CGRect(x: 0, y: 0, width: 600, height: 800)), [cameras[0].id])
    }

    @MainActor
    func testSelectionKeepsPositionsAndClearingRestoresFrustumSize() throws {
        let cameras = try cameras()
        let plain = NativePhotoMap(cameras: cameras, identity: "project", satellite: true, selected: .constant(nil))
            .scene
        let selected = NativePhotoMap(
            cameras: cameras, identity: "project", satellite: true,
            selected: .constant(cameras[0].id)
        ).scene
        XCTAssertEqual(selected.markers.map(\.coordinate.latitude), plain.markers.map(\.coordinate.latitude))
        XCTAssertEqual(selected.markers.map(\.selected), [true, false])
        let normal = try XCTUnwrap(plain.shapes.first?.coordinates.first)
        let enlarged = try XCTUnwrap(selected.shapes.first?.coordinates.first)
        XCTAssertEqual(
            enlarged.latitude - cameras[0].position.latitude,
            8 * (normal.latitude - cameras[0].position.latitude), accuracy: 1e-10)
        for selection in [nil, "filtered-out-photo"] as [String?] {
            let scene = NativePhotoMap(
                cameras: cameras, identity: "project", satellite: true,
                selected: .constant(selection)
            ).scene
            XCTAssertFalse(scene.markers.contains(where: \.selected))
            XCTAssertEqual(
                scene.shapes.first?.coordinates.map(\.latitude), plain.shapes.first?.coordinates.map(\.latitude))
        }
    }

    @MainActor
    func testDragMarqueeClipsToMapAndIgnoresClicks() {
        let view = NSView(frame: CGRect(x: 0, y: 0, width: 400, height: 300))
        let marquee = MapSelectionMarquee()
        marquee.begin(at: CGPoint(x: 250, y: 220), in: view)
        XCTAssertEqual(marquee.finish(at: CGPoint(x: -50, y: 100)), CGRect(x: 0, y: 100, width: 250, height: 120))
        XCTAssertNil(marquee.superview)
        marquee.begin(at: CGPoint(x: 10, y: 10), in: view)
        XCTAssertNil(marquee.finish(at: CGPoint(x: 11, y: 11)))
    }

    func testMapDisplayScalePreservesTheApexAndOriginalCameraCorners() throws {
        let camera = try XCTUnwrap(cameras().first)
        let enlarged = camera.displayCorners(selected: true)
        for (original, displayed) in zip(camera.corners, enlarged) {
            XCTAssertEqual(
                displayed.latitude - camera.position.latitude,
                (original.latitude - camera.position.latitude) * 8, accuracy: 1e-10)
            XCTAssertEqual(
                displayed.longitude - camera.position.longitude,
                (original.longitude - camera.position.longitude) * 8, accuracy: 1e-10)
        }
        XCTAssertEqual(camera.displayCorners(selected: false).map(\.latitude), camera.corners.map(\.latitude))
    }

    @MainActor
    func testRegionScopesAndMapUseEngineMembershipWithoutChangingAssets() throws {
        let cameras = try cameras()
        let photos = cameras.map(\.photo)
        let preview = RegionPreview(revision: 1, initial: 2, steps: [], included: [photos[0].id])
        XCTAssertEqual(preview.photos(in: photos, scope: .included, query: "").map(\.id), [photos[0].id])
        XCTAssertEqual(preview.photos(in: photos, scope: .excluded, query: "").map(\.id), [photos[1].id])
        XCTAssertEqual(preview.photos(in: photos, scope: .all, query: "PHOTO-1").count, 1)
        XCTAssertTrue(photos.allSatisfy(\.enabled))
        let map = NativePhotoMap(
            cameras: cameras, identity: "region", satellite: true, selected: .constant(nil),
            includedIDs: preview.included, showFrustums: false)
        XCTAssertEqual(map.scene.markers.map(\.color), ["#26d6aa", "#ff625a"])
        XCTAssertTrue(map.scene.shapes.isEmpty)
    }

    @MainActor
    func testHidingCameraPinsPreservesFrustumsAndBoundariesAndDisablesGridSelection() throws {
        let cameras = try cameras()
        let crop = GpsPolygon(
            mode: .include,
            vertices: [
                GpsPolygonVertex(latitude: -33, longitude: 150),
                GpsPolygonVertex(latitude: -33.001, longitude: 150),
                GpsPolygonVertex(latitude: -33, longitude: 150.002),
            ])
        var map = NativePhotoMap(
            cameras: cameras, identity: "layers", satellite: true, selected: .constant(cameras[0].id),
            gpsPolygons: [crop], showCameras: false)
        XCTAssertTrue(map.scene.markers.isEmpty)
        XCTAssertGreaterThan(map.scene.shapes.count, 1)
        map.showFrustums = false
        XCTAssertEqual(map.scene.shapes.map(\.color), ["#30b050"])
        let renderer = PhotoMapRenderer(
            identity: "layers", cameras: cameras, selected: nil, showCameras: false, areas: [crop],
            selection: { _ in XCTFail("Hidden cameras cannot be selected") })
        XCTAssertTrue(renderer.cameraIDs(in: CGRect(origin: .zero, size: renderer.size)).isEmpty)
        renderer.select(at: .zero, tolerance: 2000)
    }

    @MainActor
    func testCameraOpacityLeavesDraftAndPickingIntact() throws {
        let cameras = try cameras()
        let draft = GpsPolygon(mode: .include, vertices: [GpsPolygonVertex(latitude: -33, longitude: 150)])
        var map = NativePhotoMap(
            cameras: cameras, identity: "drawing", satellite: true, selected: .constant(nil),
            pickLocation: { _ in }, gpsDraft: draft)
        let initial = map.scene
        map.cameraOpacity = 0.5
        let faded = map.scene
        XCTAssertTrue(faded.picking)
        XCTAssertEqual(faded.identity, initial.identity)
        XCTAssertEqual(faded.markers.map(\.opacity), [0.5, 0.5, 1])
        XCTAssertGreaterThan(faded.shapes.count, 1)
        XCTAssertTrue(faded.shapes.dropLast().allSatisfy { $0.lineOpacity == 0.5 })
        XCTAssertEqual(faded.shapes.first?.opacity, 0.035)
        XCTAssertNil(faded.shapes.last?.lineOpacity)
        XCTAssertEqual(faded.shapes.last?.opacity, initial.shapes.last?.opacity)
    }

    private func cameras() throws -> [EchoDesktop.MapCamera] {
        try [0, 1].map { index in
            let json = """
                {"id":"camera-\(index)","name":"photo-\(index).jpg","source":"photo.jpg","preview":"preview.jpg",
                 "width":1000,"height":800,"camera":"test","focalPixels":500,"enabled":true,"sets":[],"metadata":{},
                 "gps":{"latitude":-33,"longitude":\(150 + Double(index) * 0.001),"altitude":50},
                 "attitude":{"yaw":0,"pitch":0,"roll":0}}
                """
            let photo = try JSONDecoder().decode(Photo.self, from: Data(json.utf8))
            return try XCTUnwrap(
                MapCameraProjector().cameras(
                    photos: [photo], hints: [], reconstruction: nil, aligned: false, distance: 20
                ).first)
        }
    }
}

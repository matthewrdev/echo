import SceneKit
import XCTest

@testable import EchoMobileApp

@MainActor
final class ReviewSceneControllerTests: XCTestCase {
    func testPanSurvivesFingerTransitionsWithoutJumpingAndWorksAlongsidePinch() {
        let view = SCNView(frame: CGRect(x: 0, y: 0, width: 400, height: 800))
        let scene = ReviewScene()
        let camera = SCNNode()
        camera.name = "review-camera"
        camera.camera = SCNCamera()
        camera.position = SCNVector3(0, 0, 10)
        scene.rootNode.addChildNode(camera)
        let controller = ReviewSceneController(onSelect: { _ in })
        controller.attach(view)
        controller.display(scene, angle: .perspective, zoom: 0, reset: 0)
        let gesture = TestReviewPanGestureRecognizer()
        controller.perform(NSSelectorFromString("drag:"), with: gesture)
        let before = camera.simdPosition
        gesture.phase = .changed
        gesture.touches = 2
        gesture.delta = CGPoint(x: 150, y: 100)
        controller.perform(NSSelectorFromString("drag:"), with: gesture)
        XCTAssertEqual(camera.simdPosition, before, "Adding a finger must discard the centroid jump")
        gesture.delta = CGPoint(x: 40, y: 20)
        controller.perform(NSSelectorFromString("drag:"), with: gesture)
        XCTAssertLessThan(camera.simdPosition.x, before.x)
        XCTAssertGreaterThan(camera.simdPosition.y, before.y)
        let panned = camera.simdPosition
        gesture.touches = 1
        gesture.delta = CGPoint(x: -100, y: -100)
        controller.perform(NSSelectorFromString("drag:"), with: gesture)
        XCTAssertEqual(camera.simdPosition, panned, "Lifting a finger must not orbit unexpectedly")
        let pinch = view.gestureRecognizers!.first { $0 is UIPinchGestureRecognizer }!
        let drag = view.gestureRecognizers!.first { $0 is UIPanGestureRecognizer }!
        XCTAssertTrue(controller.gestureRecognizer(drag, shouldRecognizeSimultaneouslyWith: pinch))
        XCTAssertTrue(controller.gestureRecognizer(pinch, shouldRecognizeSimultaneouslyWith: drag))
        XCTAssertFalse(controller.gestureRecognizer(drag, shouldRecognizeSimultaneouslyWith: UITapGestureRecognizer()))
    }
}

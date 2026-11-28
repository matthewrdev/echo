import EchoMobile
import XCTest

final class PhotoBudgetSelectorTests: XCTestCase {
    func testGPSCoverageKeepsSparseRegionAndNestedBudgets() {
        let candidates: [PhotoSamplingCandidate] = (0..<200).map { index in
            let offset = index < 190 ? index : 190 + (index - 190) * 100
            let latitude = -36.0 + Double(offset) * 0.000001
            let pose = PhotoLocation(latitude: latitude, longitude: 148, accuracy: 2, heading: 0)
            return PhotoSamplingCandidate(url: URL(fileURLWithPath: "/photo-\(index).jpg"), location: pose)
        }
        var previous = Set<URL>()
        for budget in [40, 75, 110, 150] {
            let selected = PhotoBudgetSelector.select(candidates, budget: budget)
            XCTAssertEqual(selected.count, budget)
            XCTAssertTrue(previous.isSubset(of: Set(selected)))
            XCTAssertTrue((190..<200).allSatisfy { selected.contains(candidates[$0].url) })
            previous = Set(selected)
        }
    }

    func testSameGPSRetainsDifferentDirectionsAndHeights() {
        let candidates = (0..<40).map { index in
            PhotoSamplingCandidate(
                url: URL(fileURLWithPath: "/photo-\(index).jpg"),
                location: PhotoLocation(
                    latitude: -36, longitude: 148, accuracy: 1, heading: index == 38 ? 180 : 0, pitch: 0,
                    altitude: index == 39 ? 30 : 0))
        }
        let selected = PhotoBudgetSelector.select(candidates, budget: 3)
        XCTAssertEqual(selected, [candidates[0].url, candidates[38].url, candidates[39].url])
    }

    func testMixedMissingGPSAndDateLineAreDeterministicAndNested() {
        let candidates: [PhotoSamplingCandidate] = (0..<200).map { index in
            let longitude = index % 2 == 0 ? 179.999 : -179.999
            let accuracy = index % 9 == 0 ? 500.0 : 2.0
            let pose = PhotoLocation(latitude: 0, longitude: longitude, accuracy: accuracy, heading: Double(index))
            return PhotoSamplingCandidate(
                url: URL(fileURLWithPath: "/photo-\(index).jpg"), location: index % 5 == 0 ? nil : pose)
        }
        let low = PhotoBudgetSelector.select(candidates, budget: 40)
        let high = PhotoBudgetSelector.select(candidates, budget: 150)
        XCTAssertEqual(low, PhotoBudgetSelector.select(candidates, budget: 40))
        XCTAssertTrue(Set(low).isSubset(of: Set(high)))
        XCTAssertTrue(low.contains(candidates[0].url))
        XCTAssertEqual(Set(low).count, 40)
        XCTAssertEqual(high.count, 150)
    }
}

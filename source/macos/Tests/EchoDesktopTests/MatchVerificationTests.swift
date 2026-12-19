import Foundation
import Testing

@testable import EchoDesktop

struct MatchVerificationTests {
    @Test func distinguishesRejectedAndUnverifiedCandidates() {
        let unverified = ImageMatch(a: [1, 2], b: [3, 4], score: 0.1, manual: false)
        #expect(unverified.geometricInlier == nil)
        #expect(unverified.verificationLabel.contains("Unverified point"))
        var rejected = unverified
        rejected.geometricInlier = false
        #expect(rejected.verificationLabel.contains("Rejected"))
        #expect(rejected.verificationLabel.contains("excluded from alignment"))
        var passed = unverified
        passed.geometricInlier = true
        #expect(passed.verificationLabel.contains("Passed pair geometry"))
        #expect(passed.verificationLabel.contains("3D consistency checked during alignment"))
        let line = ImageMatch(a: [1, 2], b: [3, 4], score: 0.1, manual: false, kind: "line")
        #expect(line.verificationLabel.contains("Unverified line"))
        #expect(line.verificationLabel.contains("excluded from alignment"))
    }
}

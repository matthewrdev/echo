#if DEBUG
    import Ansight
    import Foundation

    final class EchoCameraDiagnosticsTool: AnsightTool, @unchecked Sendable {
        // Accessed only on the main queue, including during tool execution.
        private weak var controller: CameraCaptureController?

        init(controller: CameraCaptureController) { self.controller = controller }

        var descriptor: AnsightToolDescriptor {
            AnsightToolDescriptor(
                id: "echo.camera_diagnostics", name: "Echo camera diagnostics",
                description:
                    "Reports camera visibility and the most recent overlap analysis without image or location data.",
                category: "echo", policy: .read, keywords: "camera guidance overlap matches timing")
        }

        func execute(arguments: [String: String]) throws -> AnsightToolExecutionResult {
            let transportKeys = [
                AnsightToolExecutionArgumentNames.requestId, AnsightToolExecutionArgumentNames.sessionId,
            ]
            guard arguments.keys.allSatisfy({ transportKeys.contains($0) }) else {
                return .failure("This tool takes no arguments.")
            }
            if Thread.isMainThread { return MainActor.assumeIsolated { snapshot() } }
            return DispatchQueue.main.sync { MainActor.assumeIsolated { snapshot() } }
        }

        @MainActor private func snapshot() -> AnsightToolExecutionResult {
            guard let controller else { return .success(.object(["cameraOpen": .bool(false)])) }
            let result = controller.latestGuidance
            return .success(
                .object([
                    "cameraOpen": .bool(controller.viewIfLoaded?.window != nil),
                    "state": .string(result?.state ?? "no-reference"),
                    "prompt": .string(result?.prompt ?? "Take a photo to start overlap guidance."),
                    "features": .number(Double(result?.featureCount ?? 0)),
                    "candidates": .number(Double(result?.candidateCount ?? 0)),
                    "verifiedMatches": .number(Double(result?.verifiedCount ?? 0)),
                    "coveredCells": .number(Double(result?.coveredCells ?? 0)),
                    "displayedFeatureMatches": .number(Double(result?.correspondences.count ?? 0)),
                    "matchedLines": .number(Double(result?.lines.count ?? 0)),
                    "hasGhostWarp": .bool(result?.warp != nil),
                    "analysisMilliseconds": .number(result?.analysisMilliseconds ?? 0),
                ]))
        }
    }
#endif

// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "EchoMobile",
    platforms: [.macOS(.v14), .iOS(.v17)],
    products: [
        .executable(name: "EchoField", targets: ["EchoField"]),
        .library(name: "EchoTestSupport", targets: ["EchoTestSupport"]),
        .library(name: "EchoDensity", targets: ["EchoDensity"]),
        .library(name: "EchoMaps", targets: ["EchoMaps"]),
        .library(name: "EchoDiagnostics", targets: ["EchoDiagnostics"]),
        .library(name: "EchoMobile", targets: ["EchoMobile"]),
        .library(name: "EchoQuickTransfer", targets: ["EchoQuickTransfer"]),
    ],
    targets: [
        .executableTarget(name: "EchoField", dependencies: ["EchoMobile"]),
        .target(name: "EchoTestSupport"),
        .target(name: "EchoDensity"),
        .target(name: "EchoMaps", resources: [.process("Resources")]),
        .target(name: "EchoDiagnostics"),
        .target(name: "EchoMobile", dependencies: ["EchoDiagnostics", "EchoMaps"]),
        .target(name: "EchoQuickTransfer", dependencies: ["EchoDiagnostics"]),
        .testTarget(name: "EchoDiagnosticsTests", dependencies: ["EchoDiagnostics"]),
        .testTarget(
            name: "EchoQuickTransferTests", dependencies: ["EchoQuickTransfer"], resources: [.copy("Fixtures")]),
        .testTarget(name: "EchoMobileTests", dependencies: ["EchoMobile", "EchoTestSupport"]),
    ]
)

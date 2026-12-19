// swift-tools-version: 5.9
import Foundation
import PackageDescription

let infoPlist = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
    .appendingPathComponent("../../scripts/Info.plist").standardizedFileURL.path

// Opt in for local diagnostics; ordinary distribution builds do not link Ansight.
let ansightEnabled = ProcessInfo.processInfo.environment["ECHO_ANSIGHT"] == "1"
let ansightDependencies: [Package.Dependency] = [
    .package(url: "https://github.com/ansight-ai/ansight-sdk.git", from: "1.11.0")
]
let ansightProducts: [Target.Dependency] =
    ansightEnabled
    ? [.product(name: "Ansight", package: "ansight-sdk")] : []

let package = Package(
    name: "EchoDesktop",
    platforms: [.macOS(.v14)],
    products: [
        .executable(name: "EchoDesktop", targets: ["EchoDesktop"]),
        .executable(name: "EchoMonitor", targets: ["EchoMonitor"]),
        .executable(name: "EchoRender", targets: ["EchoRender"]),
    ],
    dependencies: [.package(path: "../shared"), .package(path: "../engine/Echo.Export/Native")] + ansightDependencies,
    targets: [
        .target(name: "EchoJobs"),
        .executableTarget(name: "EchoMonitor", dependencies: ["EchoJobs"]),
        .target(name: "EchoDrone"),
        .target(
            name: "EchoRendering",
            dependencies: [
                .product(name: "EchoDensity", package: "shared"), .product(name: "EchoDracoCodec", package: "Native"),
            ],
            exclude: ["README.md"]),
        .executableTarget(
            name: "EchoDesktop",
            dependencies: [
                "EchoJobs", "EchoDrone", "EchoRendering", .product(name: "EchoDensity", package: "shared"),
                .product(name: "EchoMaps", package: "shared"),
                .product(name: "EchoMobile", package: "shared"),
                .product(name: "EchoAtlas", package: "shared"),
                .product(name: "EchoQuickTransfer", package: "shared"),
                .product(name: "EchoDiagnostics", package: "shared"),
            ] + ansightProducts,
            swiftSettings: ansightEnabled ? [.define("ECHO_ANSIGHT")] : [],
            linkerSettings: [
                .unsafeFlags([
                    "-Xlinker", "-sectcreate", "-Xlinker", "__TEXT", "-Xlinker", "__info_plist", "-Xlinker", infoPlist,
                ])
            ]),
        .executableTarget(name: "EchoRender", dependencies: ["EchoDrone", "EchoRendering"]),
        .testTarget(
            name: "EchoDesktopTests",
            dependencies: [
                "EchoDesktop", "EchoJobs", "EchoDrone", "EchoRendering",
                .product(name: "EchoTestSupport", package: "shared"),
                .product(name: "EchoDensity", package: "shared"),
            ]),
    ]
)

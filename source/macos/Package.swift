// swift-tools-version: 5.9
import Foundation
import PackageDescription

let infoPlist = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
    .appendingPathComponent("../../scripts/Info.plist").standardizedFileURL.path

let package = Package(
    name: "EchoDesktop",
    platforms: [.macOS(.v14)],
    products: [
        .executable(name: "EchoDesktop", targets: ["EchoDesktop"]),
        .executable(name: "EchoRender", targets: ["EchoRender"]),
    ],
    dependencies: [.package(path: "../shared"), .package(path: "../engine/Echo.Export/Native")],
    targets: [
        .target(name: "EchoDrone"),
        .target(
            name: "EchoRendering", dependencies: [.product(name: "EchoDracoCodec", package: "Native")],
            exclude: ["README.md"]),
        .executableTarget(
            name: "EchoDesktop",
            dependencies: [
                "EchoDrone", "EchoRendering", .product(name: "EchoMobile", package: "shared"),
                .product(name: "EchoQuickTransfer", package: "shared"),
                .product(name: "EchoDiagnostics", package: "shared"),
            ],
            linkerSettings: [
                .unsafeFlags([
                    "-Xlinker", "-sectcreate", "-Xlinker", "__TEXT", "-Xlinker", "__info_plist", "-Xlinker", infoPlist,
                ])
            ]),
        .executableTarget(name: "EchoRender", dependencies: ["EchoDrone", "EchoRendering"]),
        .testTarget(name: "EchoDesktopTests", dependencies: ["EchoDesktop", "EchoDrone", "EchoRendering"]),
    ]
)

// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "EchoMobile",
    platforms: [.macOS(.v14), .iOS(.v17)],
    products: [
        .library(name: "EchoMobile", targets: ["EchoMobile"]),
    ],
    targets: [
        .target(name: "EchoMobile"),
        .testTarget(name: "EchoMobileTests", dependencies: ["EchoMobile"]),
    ]
)

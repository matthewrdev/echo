// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "EchoMobile",
    platforms: [.macOS(.v14), .iOS(.v17)],
    products: [
        .library(name: "EchoMobile", targets: ["EchoMobile"]),
        .library(name: "EchoQuickTransfer", targets: ["EchoQuickTransfer"]),
    ],
    targets: [
        .target(name: "EchoMobile"),
        .target(name: "EchoQuickTransfer"),
        .testTarget(name: "EchoQuickTransferTests", dependencies: ["EchoQuickTransfer"], resources: [.copy("Fixtures")]),
        .testTarget(name: "EchoMobileTests", dependencies: ["EchoMobile"]),
    ]
)

// swift-tools-version: 5.9
import Foundation
import PackageDescription

let sourceList = try String(
    contentsOf: URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Draco/sources.txt"),
    encoding: .utf8)
let package = Package(
    name: "EchoDraco",
    platforms: [.macOS(.v14)],
    products: [.library(name: "EchoDracoCodec", targets: ["EchoDracoCodec"])],
    targets: [
        .target(
            name: "EchoDracoCodec", path: ".",
            exclude: ["EchoDraco.cpp", "Draco/sources.txt"],
            sources: ["EchoDracoDecoder.cpp"] + sourceList.split(separator: "\n").map { "Draco/" + $0 },
            publicHeadersPath: "include", cxxSettings: [.headerSearchPath("Draco")])
    ],
    cxxLanguageStandard: .cxx17
)

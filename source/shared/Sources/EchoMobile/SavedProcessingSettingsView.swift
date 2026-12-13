import SwiftUI

struct SavedProcessingSettingsView: View {
    let review: DesktopReview
    @Environment(\.dismiss) private var dismiss

    private var values: [String: Any] {
        let data =
            review.quality?.settingsJson?.data(using: .utf8)
            ?? review.processingSettings.flatMap { try? JSONEncoder().encode($0) }
        guard let data, let values = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return [:] }
        return values
    }

    var body: some View {
        NavigationStack {
            Form {
                if values.isEmpty {
                    Text("No processing settings were retained in this result.")
                }
                ForEach(groups, id: \.self) { group in
                    Section(group) {
                        ForEach(values.keys.filter { category($0) == group }.sorted(), id: \.self) { key in
                            SavedSettingRow(name: label(key), value: values[key]!)
                        }
                    }
                }
            }
            .navigationTitle("Processing settings")
            .toolbar { Button("Done") { dismiss() } }
            #if os(iOS)
                .navigationBarTitleDisplayMode(.inline)
            #endif
        }
        #if os(macOS)
            .frame(minWidth: 480, minHeight: 480)
        #endif
    }

    private var groups: [String] {
        ["Input", "Features", "Matching", "Alignment", "Depth", "Point cloud", "Surface", "Mesh", "Texture", "Other"]
            .filter { group in values.keys.contains { category($0) == group } }
    }

    private func category(_ key: String) -> String {
        let key = key.lowercased()
        if key.hasPrefix("feature") || key == "imagedimension" { return "Features" }
        if key.hasPrefix("match") || key.hasPrefix("pair") { return "Matching" }
        if key.hasPrefix("bundle") || key.hasPrefix("alignment") { return "Alignment" }
        if key.hasPrefix("depth") { return "Depth" }
        if key.hasPrefix("cloud") { return "Point cloud" }
        if key.hasPrefix("fusion") || key.hasPrefix("surface") { return "Surface" }
        if key.hasPrefix("mesh") || key.hasPrefix("face") { return "Mesh" }
        if key.hasPrefix("texture") { return "Texture" }
        if key.hasPrefix("photo") || key == "maximumseconds" || key == "localreconstruction" { return "Input" }
        return "Other"
    }

    private func label(_ key: String) -> String {
        let names = [
            "maximumSeconds": "Time limit (s)", "imageDimension": "Image size (px)",
            "featureWidth": "Image width (px)", "depthWidth": "Image width (px)", "textureSize": "Texture size (px)",
        ]
        if let name = names[key] { return name }
        return key.replacingOccurrences(of: "([a-z0-9])([A-Z])", with: "$1 $2", options: .regularExpression)
            .replacingOccurrences(of: "_", with: " ").capitalized
            .replacingOccurrences(of: " Mb", with: " (MB)")
            .replacingOccurrences(of: " Pixels", with: " (px)")
            .replacingOccurrences(of: " Degrees", with: " (°)")
            .replacingOccurrences(of: " Seconds", with: " (s)")
    }
}

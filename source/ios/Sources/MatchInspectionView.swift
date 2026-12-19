import EchoMobile
import SwiftUI

struct MatchInspectionView: View {
    let preview: URL
    let saved: SavedDesktopReview
    @State private var inspection: MatchInspection?
    @State private var image: UIImage?
    @State private var filter = "All"
    @State private var error: String?

    private var matches: [InspectionMatch] {
        (inspection?.matches ?? []).filter {
            filter == "All" || (filter == "Accepted" && $0.geometricInlier == true)
                || (filter == "Rejected" && $0.geometricInlier == false)
                || (filter == "Unverified" && $0.geometricInlier == nil)
        }
    }
    var body: some View {
        VStack {
            if let inspection, let image {
                Text(name(inspection.a) + " ↔ " + name(inspection.b)).font(.caption).padding(.horizontal)
                Picker("Matches", selection: $filter) {
                    ForEach(["All", "Accepted", "Rejected", "Unverified"], id: \.self) { Text($0) }
                }.pickerStyle(.segmented).padding(.horizontal)
                GeometryReader { geometry in
                    let ratio = Double(inspection.widthA + inspection.widthB) / Double(inspection.height)
                    let width = min(geometry.size.width, geometry.size.height * ratio)
                    let height = width / ratio
                    ZStack {
                        Image(uiImage: image).resizable()
                        Canvas { context, size in
                            for match in matches {
                                var path = Path()
                                path.move(
                                    to: CGPoint(
                                        x: match.a[0] / Double(inspection.widthA + inspection.widthB) * size.width,
                                        y: match.a[1] / Double(inspection.height) * size.height))
                                path.addLine(
                                    to: CGPoint(
                                        x: (Double(inspection.widthA) + match.b[0])
                                            / Double(inspection.widthA + inspection.widthB) * size.width,
                                        y: match.b[1] / Double(inspection.height) * size.height))
                                context.stroke(
                                    path,
                                    with: .color(
                                        match.geometricInlier == true
                                            ? .green : match.geometricInlier == false ? .red : .cyan), lineWidth: 0.7)
                            }
                        }
                    }.frame(width: width, height: height).frame(maxWidth: .infinity, maxHeight: .infinity)
                }
                Text("\(matches.count) shown · \(inspection.total) candidates saved for this pair").font(.caption)
                Text(
                    "Green: geometric inliers · red: geometric outliers · cyan: not verified. Up to 2,000 candidates retained; descriptor rejects are not saved."
                )
                .font(.caption2).foregroundStyle(.secondary).padding()
            } else if let error {
                Text(error).padding()
            } else {
                ProgressView()
            }
        }.navigationTitle("Photo matches").navigationBarTitleDisplayMode(.inline)
            .task {
                do {
                    let result = try JSONDecoder().decode(MatchInspection.self, from: Data(contentsOf: preview))
                    try result.validate()
                    guard let left = saved.review.photos.first(where: { $0.id == result.a }),
                        let right = saved.review.photos.first(where: { $0.id == result.b })
                    else { throw MobileError("Pair photos unavailable.") }
                    let a = saved.photoURL(left)
                    let b = saved.photoURL(right)
                    image = try await Task.detached(priority: .userInitiated) {
                        try Self.render(result, left: a, right: b)
                    }.value
                    inspection = result
                } catch { self.error = error.localizedDescription }
            }
    }

    nonisolated private static func render(_ pair: MatchInspection, left: URL, right: URL) throws -> UIImage {
        guard let a = UIImage(contentsOfFile: left.path), let b = UIImage(contentsOfFile: right.path),
            Int(a.size.width) == pair.widthA, Int(b.size.width) == pair.widthB,
            Int(max(a.size.height, b.size.height)) == pair.height
        else { throw MobileError("Saved photos do not match this pair.") }
        let size = CGSize(width: pair.widthA + pair.widthB, height: pair.height)
        let format = UIGraphicsImageRendererFormat()
        format.scale = min(1, 1440 / max(size.width, size.height))
        format.opaque = true
        return UIGraphicsImageRenderer(size: size, format: format).image { context in
            UIColor.black.setFill()
            context.fill(CGRect(origin: .zero, size: size))
            a.draw(at: .zero)
            b.draw(at: CGPoint(x: a.size.width, y: 0))
        }
    }

    private func name(_ id: String) -> String { saved.review.photos.first { $0.id == id }?.name ?? id }
}

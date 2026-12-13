import EchoMaps
import SwiftUI
import UniformTypeIdentifiers

public struct FlightComparisonView: View {
    private let review: DesktopReview?
    @State private var plan: FlightDocument?
    @State private var actual: FlightDocument?
    @State private var importPlan = true
    @State private var importing = false
    @State private var exporting = false
    @State private var exportFile: FlightExportFile?
    @State private var exportName = "flight-comparison.kmz"
    @State private var exportType = UTType(importedAs: "com.google.earth.kmz", conformingTo: .zip)
    @State private var showPlan = true
    @State private var showActual = true
    @State private var tolerance = 20.0
    @State private var comparison: FlightComparison?
    @State private var error: String?
    @State private var comparisonMessage: String?
    @State private var loading = false
    @State private var comparing = false
    @State private var mapIdentity = UUID().uuidString

    public init(review: DesktopReview? = nil, plan: FlightDocument? = nil, actual: FlightDocument? = nil) {
        self.review = review
        _plan = State(initialValue: plan)
        _actual = State(initialValue: actual)
    }
    private var calculationID: String {
        (plan?.geometries.first?.id ?? "") + (actual?.geometries.first?.id ?? "") + String(tolerance)
    }
    public var body: some View {
        VStack(spacing: 8) {
            map.frame(minHeight: 220).accessibilityIdentifier("flight-comparison-map")
                .overlay(alignment: .bottomTrailing) {
                    VStack(alignment: .trailing, spacing: 8) {
                        Button("Import plan") {
                            importPlan = true
                            importing = true
                        }
                        Button("Import actual track") {
                            importPlan = false
                            importing = true
                        }
                        Menu("Export") {
                            Button("Comparison overlay (KMZ)") {
                                do {
                                    prepareExport(
                                        try FlightKMLWriter.comparison(plan: plan, actual: actual),
                                        name: "flight-comparison.kmz")
                                } catch { self.error = error.localizedDescription }
                            }.disabled(plan == nil && actual == nil)
                            if let plan, let original = plan.original {
                                Button("Original plan (unchanged)") { prepareExport(original, name: plan.name) }
                            }
                            if let actual, let original = actual.original {
                                Button("Original actual track (unchanged)") {
                                    prepareExport(original, name: actual.name)
                                }
                            }
                        }
                    }.buttonStyle(.bordered).disabled(loading)
                        .padding(10).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 16)).padding(12)
                }
            ScrollView {
                VStack(alignment: .leading, spacing: 8) {
                    Toggle(plan.map { "Plan · " + $0.name } ?? "Plan", isOn: $showPlan).tint(.blue)
                    Toggle(actual.map { "Actual · " + $0.name } ?? "Actual", isOn: $showActual).tint(.green)
                    HStack {
                        Text("Horizontal tolerance")
                        Slider(value: $tolerance, in: 5...100, step: 5)
                        Text("\(Int(tolerance)) m").monospacedDigit()
                    }
                    if let comparison {
                        Text(
                            "Mean offset \(comparison.meanDeviation, specifier: "%.1f") m · 95th percentile \(comparison.p95Deviation, specifier: "%.1f") m · sample max \(comparison.maximumDeviation, specifier: "%.1f") m"
                        )
                        Text(
                            "\(comparison.withinTolerance * 100, specifier: "%.0f")% of actual samples within tolerance · \(comparison.plannedRouteVisited * 100, specifier: "%.0f")% of planned route near actual"
                        )
                        .accessibilityIdentifier("flight-comparison-metrics")
                        Text(
                            "\(comparison.sampleCount) actual samples assessed. Horizontal proximity only; no altitude, timing or camera-footprint comparison."
                        ).font(.caption)
                    } else if let comparisonMessage {
                        Text(comparisonMessage).font(.caption)
                    }
                    if comparing || loading { ProgressView(loading ? "Importing flight…" : "Comparing flight…") }
                    if let error { Text(error).foregroundStyle(.red) }
                    ForEach(Array(((plan?.warnings ?? []) + (actual?.warnings ?? [])).enumerated()), id: \.offset) {
                        _, warning in
                        Text(warning).font(.caption).foregroundStyle(.secondary)
                    }
                    DisclosureGroup("Import and export details") {
                        Text(
                            "Up to 1,000 point markers per layer are drawn. Import KML/KMZ routes or DJI waypoint KMZs; import the actual track as GPX, KML or KMZ. Comparison exports are ground-level map overlays, not executable drone missions. Original exports retain source altitude and mission settings."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                    }
                }.padding(.horizontal)
            }.frame(maxHeight: 240)
        }.padding(10).navigationTitle("Flight plan vs actual")
            .fileImporter(isPresented: $importing, allowedContentTypes: [.data], allowsMultipleSelection: false) {
                result in
                do {
                    guard let url = try result.get().first else { return }
                    let isPlan = importPlan
                    loading = true
                    error = nil
                    Task {
                        defer { loading = false }
                        do {
                            let document = try await Task.detached { try FlightDocumentReader().read(url: url) }.value
                            if isPlan { plan = document } else { actual = document }
                            mapIdentity = UUID().uuidString
                        } catch { self.error = error.localizedDescription }
                    }
                } catch { self.error = error.localizedDescription }
            }
            .fileExporter(
                isPresented: $exporting, document: exportFile, contentType: exportType, defaultFilename: exportName
            ) { result in
                if case .failure(let failure) = result { error = failure.localizedDescription }
            }
            .task { if actual == nil, let review { actual = FlightDocument.captureLocations(review) } }
            .task(id: calculationID) {
                comparison = nil
                comparisonMessage = nil
                guard let plan, let actual else { return }
                comparing = true
                let tolerance = tolerance
                do {
                    let work = Task.detached {
                        try FlightComparison(plan: plan, actual: actual, tolerance: tolerance)
                    }
                    let result = try await withTaskCancellationHandler {
                        try await work.value
                    } onCancel: {
                        work.cancel()
                    }
                    try Task.checkCancellation()
                    comparison = result
                    comparing = false
                } catch is CancellationError {} catch {
                    comparisonMessage = error.localizedDescription
                    comparing = false
                }
            }
    }

    private var map: some View {
        MapboxMap(
            scene: FlightMapScene.make(
                plan: showPlan ? plan : nil, actual: showActual ? actual : nil, identity: mapIdentity))
    }

    private func prepareExport(_ data: Data, name: String) {
        exportName = name
        exportType =
            (name as NSString).pathExtension.lowercased() == "kmz"
            ? UTType(importedAs: "com.google.earth.kmz", conformingTo: .zip)
            : UTType(filenameExtension: (name as NSString).pathExtension, conformingTo: .xml) ?? .xml
        exportFile = FlightExportFile(data: data)
        exporting = true
    }
}

import EchoDiagnostics
import EchoMobile
import SwiftUI

struct CaptureCameraScreen: View {
    let logger: any EchoLogging
    let location: CaptureLocationService
    let photoCount: Int
    let located: [LocatedPhoto]
    let plannedTrack: PlannedTrack?
    @Binding var capturePath: CapturePath
    let recordPath: Bool
    let savePath: (CapturePath) throws -> Void
    @Environment(\.scenePhase) private var phase
    @State private var pathError: String?
    @State private var lastFix: Date?
    let terrain: CaptureTerrain?
    var referenceData: Data? = nil
    let onPhoto: @Sendable (Data) -> String?
    @Environment(\.dismiss) private var dismiss
    @AppStorage("capture-mini-map-visible") private var showMap = true
    @AppStorage("capture-alignment-grid-visible") private var showGrid = false
    @AppStorage("capture-mini-map-x") private var mapX = 1.0
    @AppStorage("capture-mini-map-y") private var mapY = 0.0
    @GestureState private var translation = CGSize.zero

    var body: some View {
        let save: @Sendable (Data) -> String? = onPhoto
        ZStack {
            CameraCaptureView(logger: logger, location: location, referenceData: referenceData, onPhoto: save)
                .ignoresSafeArea()
            if showGrid { CaptureAlignmentGrid().ignoresSafeArea() }
            GeometryReader { geometry in
                let landscape = geometry.size.width > geometry.size.height
                let width = 160.0
                let top = 90.0
                let bottom = landscape ? 96.0 : 200.0
                let height = min(184.0, max(100, geometry.size.height - top - bottom))
                let travelX = max(0, geometry.size.width - width - 24 - (landscape ? 108 : 0))
                let travelY = max(0, geometry.size.height - height - top - bottom)
                if showMap {
                    CaptureMiniMap(
                        location: location, located: located, plannedTrack: plannedTrack, capturePath: capturePath,
                        terrain: terrain,
                        hide: { showMap = false }
                    ) {
                        HStack(spacing: 4) {
                            Image(systemName: "arrow.up.and.down.and.arrow.left.and.right")
                            Spacer(minLength: 0)
                        }
                        .frame(maxWidth: .infinity, minHeight: 34)
                        .contentShape(Rectangle())
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel("Move capture map")
                        .accessibilityIdentifier("capture-map-drag-handle")
                        .gesture(
                            DragGesture(minimumDistance: 3, coordinateSpace: .named("capture-screen"))
                                .updating($translation) { value, state, _ in state = value.translation }
                                .onEnded { value in
                                    if travelX > 0 { mapX = min(1, max(0, mapX + value.translation.width / travelX)) }
                                    if travelY > 0 { mapY = min(1, max(0, mapY + value.translation.height / travelY)) }
                                }
                        )
                        .accessibilityAction(named: "Move to left") { mapX = 0 }
                        .accessibilityAction(named: "Move to right") { mapX = 1 }
                        .accessibilityAction(named: "Move up") { mapY = 0 }
                        .accessibilityAction(named: "Move down") { mapY = 1 }
                    }
                    .frame(width: width, height: height)
                    .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 14))
                    .clipShape(RoundedRectangle(cornerRadius: 14))
                    .overlay { RoundedRectangle(cornerRadius: 14).stroke(.white.opacity(0.4)) }
                    .shadow(radius: 6)
                    .offset(
                        x: 12 + min(travelX, max(0, mapX * travelX + translation.width)),
                        y: top + min(travelY, max(0, mapY * travelY + translation.height))
                    )
                    .transaction { $0.animation = nil }
                }
                HStack(spacing: 8) {
                    Button {
                        dismiss()
                    } label: {
                        Image(systemName: "xmark").frame(width: 48, height: 48)
                    }
                    .accessibilityLabel("Done").accessibilityIdentifier("close-camera")
                    .background(.ultraThinMaterial, in: Circle())
                    Label("\(photoCount)", systemImage: "photo.stack").font(.caption)
                        .padding(10).background(.ultraThinMaterial, in: Capsule())
                        .accessibilityLabel("\(photoCount) photographs captured")
                    if recordPath {
                        Image(systemName: "location.fill").foregroundStyle(lastFix == nil ? Color.orange : .green)
                            .accessibilityLabel(lastFix == nil ? "Waiting for GPS" : "Recording GPS path")
                    }
                    Spacer()
                    Button {
                        showGrid.toggle()
                    } label: {
                        Image(systemName: "grid").frame(width: 44, height: 44)
                    }
                    .accessibilityLabel("Alignment grid").accessibilityValue(showGrid ? "On" : "Off")
                    .accessibilityIdentifier("capture-grid-toggle")
                    .background(.ultraThinMaterial, in: Circle())
                    if !showMap {
                        Button {
                            showMap = true
                        } label: {
                            Image(systemName: "map").frame(width: 44, height: 44)
                        }
                        .accessibilityLabel("Show capture map").accessibilityIdentifier("show-capture-mini-map")
                        .background(.ultraThinMaterial, in: Circle())
                    }
                }.buttonStyle(.plain).foregroundStyle(.white).padding(.horizontal, 12).padding(.top, 6)
            }.coordinateSpace(name: "capture-screen")
        }
        .background(.black).statusBarHidden().persistentSystemOverlays(.hidden)
        .task(id: phase) {
            guard recordPath, phase == .active else { return }
            lastFix = nil
            while !Task.isCancelled {
                let now = Date()
                if let pose = location.snapshot(), let accuracy = pose.accuracy, accuracy <= 25 {
                    let continuing = lastFix.map { now.timeIntervalSince($0) < 15 } ?? false
                    if capturePath.record(pose, continuing: continuing) {
                        do { try savePath(capturePath) } catch {
                            pathError = error.localizedDescription
                            lastFix = nil
                            return
                        }
                    }
                    lastFix = now
                } else if let lastFix, now.timeIntervalSince(lastFix) > 15 {
                    self.lastFix = nil
                }
                do { try await Task.sleep(for: .seconds(2)) } catch { return }
            }
        }
        .alert(
            "Path recording paused",
            isPresented: Binding(get: { pathError != nil }, set: { if !$0 { pathError = nil } })
        ) {
            Button("OK") { pathError = nil }
        } message: {
            Text(pathError ?? "")
        }
        .accessibilityAction(.escape) { dismiss() }
    }
}

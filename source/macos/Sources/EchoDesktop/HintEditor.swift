import EchoRendering
import SwiftUI

struct HintEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var latitude = ""
    @State private var longitude = ""
    @State private var altitude = ""
    @State private var altitudeDatum = "unknown"
    @State private var yaw = ""
    @State private var pitch = ""
    @State private var roll = ""
    @State private var otherImage = ""
    @State private var ax = ""
    @State private var ay = ""
    @State private var bx = ""
    @State private var by = ""
    @State private var surveyType = "survey-check"
    @State private var surveyLatitude = ""
    @State private var surveyLongitude = ""
    @State private var surveyAltitude = ""
    @State private var surveyUncertainty = "0.05"

    var body: some View {
        Form {
            if let photo = workspace.selectedPhoto {
                Section("Camera hint · \(photo.name)") {
                    Text(
                        "GPS and orientation are starting estimates. Leave both coordinates or both orientation angles blank to supply only the other measurement."
                    ).foregroundStyle(.secondary)
                    HStack {
                        TextField("Latitude", text: $latitude)
                        TextField("Longitude", text: $longitude)
                        TextField("Altitude (m)", text: $altitude)
                    }
                    HStack {
                        TextField("Altitude reference", text: $altitudeDatum)
                        Menu("Choose reference") {
                            Button("Unknown") { altitudeDatum = "unknown" }
                            Button("WGS84 ellipsoid") { altitudeDatum = "WGS84 ellipsoid" }
                            Button("Mean sea level (geoid unspecified)") {
                                altitudeDatum = "mean sea level (geoid unspecified)"
                            }
                            Button("EGM96 geoid") { altitudeDatum = "EGM96 geoid" }
                        }
                    }
                    Text("Selecting a reference labels the entered altitude; it does not convert the value.")
                        .font(.caption).foregroundStyle(.secondary)
                    HStack {
                        TextField("Yaw (°)", text: $yaw)
                        TextField("Pitch (°)", text: $pitch)
                        TextField("Roll (°)", text: $roll)
                    }
                    Button("Save camera hint") { saveCamera(photo) }.disabled(!workspace.canEdit)
                }
                Section("Image overlap and tie points") {
                    Picker("Other photograph", selection: $otherImage) {
                        Text("Select another image").tag("")
                        ForEach((workspace.inspection?.project.images ?? []).filter { $0.id != photo.id }) { image in
                            Text(image.name).tag(image.id)
                        }
                    }
                    Button("Suggest these images overlap") {
                        workspace.save(hint: ImageHint(type: "overlap", imageId: photo.id, otherImageId: otherImage))
                    }.disabled(!workspace.canEdit || otherImage.isEmpty)
                    Text(
                        "Tie points use full-resolution pixels in the normalized photos. Identify the same physical point in both images."
                    ).foregroundStyle(.secondary)
                    HStack {
                        TextField("This image X", text: $ax)
                        TextField("Y", text: $ay)
                        TextField("Other image X", text: $bx)
                        TextField("Y", text: $by)
                    }
                    Button("Save tie point") {
                        guard let x1 = Double(ax), let y1 = Double(ay), let x2 = Double(bx), let y2 = Double(by) else {
                            workspace.errorMessage = "Enter four numeric pixel coordinates."
                            return
                        }
                        workspace.save(
                            hint: ImageHint(
                                type: "tie", imageId: photo.id, otherImageId: otherImage, pixel: [x1, y1],
                                otherPixel: [x2, y2]))
                    }.disabled(!workspace.canEdit || otherImage.isEmpty)
                }
                Section("Survey control and independent checkpoints") {
                    Picker("Purpose", selection: $surveyType) {
                        Text("Independent checkpoint").tag("survey-check")
                        Text("Ground control").tag("ground-control")
                    }
                    Text(
                        "Identify the surveyed point in this photograph and the other photograph using the pixel fields above. Ground controls influence alignment; independent checkpoints are held out to measure accuracy."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    HStack {
                        TextField("Survey latitude", text: $surveyLatitude)
                        TextField("Survey longitude", text: $surveyLongitude)
                        TextField("Ellipsoidal altitude (m)", text: $surveyAltitude)
                    }
                    TextField("Survey uncertainty (m)", text: $surveyUncertainty)
                    Text(
                        "Coordinates must use WGS84 latitude/longitude and WGS84 ellipsoidal heights. At least three consistent, non-collinear controls are needed. Process alignment again after changing controls, then inspect the quality report."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    Button("Save surveyed point") { saveSurvey(photo) }
                        .disabled(!workspace.canEdit || otherImage.isEmpty)
                }
                Section("Saved hints") {
                    ForEach((workspace.inspection?.project.hints ?? []).filter { $0.imageId == photo.id }) { hint in
                        HStack {
                            Text("\(hint.type.capitalized) · \(hint.enabled ? "enabled" : "disabled")")
                            Spacer()
                            Button("Disable") { workspace.disable(hint: hint) }.disabled(
                                !workspace.canEdit || !hint.enabled)
                        }
                    }
                }
            } else {
                Text("Select a photograph to add placement, overlap, or tie-point hints.")
            }
        }
        .formStyle(.grouped)
        .task(id: workspace.selectedPhotoID) {
            let photo = workspace.selectedPhoto
            latitude = photo?.gps.map { String($0.latitude) } ?? ""
            longitude = photo?.gps.map { String($0.longitude) } ?? ""
            altitude = photo?.gps?.altitude.map { String($0) } ?? ""
            altitudeDatum = photo?.gps?.altitudeDatum ?? "unknown"
            yaw = photo?.attitude.map { String($0.yaw) } ?? ""
            pitch = photo?.attitude.map { String($0.pitch) } ?? ""
            roll = photo?.attitude.map { String($0.roll) } ?? ""
        }
    }

    private func saveSurvey(_ photo: Photo) {
        guard let lat = Double(surveyLatitude), lat.isFinite, (-85...85).contains(lat),
            let lon = Double(surveyLongitude), lon.isFinite, (-180...180).contains(lon),
            let height = Double(surveyAltitude), height.isFinite,
            let uncertainty = Double(surveyUncertainty), uncertainty.isFinite, uncertainty > 0,
            let x1 = Double(ax), let y1 = Double(ay), let x2 = Double(bx), let y2 = Double(by),
            [x1, y1, x2, y2].allSatisfy({ $0.isFinite && $0 >= 0 }), otherImage != photo.id
        else {
            workspace.errorMessage =
                "Enter valid survey coordinates, positive uncertainty, and non-negative pixel coordinates in two different photographs."
            return
        }
        workspace.save(
            hint: ImageHint(
                type: surveyType, imageId: photo.id, otherImageId: otherImage,
                position: GeoPosition(
                    latitude: lat, longitude: lon, altitude: height,
                    altitudeDatum: "WGS84 ellipsoid", uncertaintyMetres: uncertainty),
                pixel: [x1, y1], otherPixel: [x2, y2]))
    }

    private func saveCamera(_ photo: Photo) {
        var hint = ImageHint(type: "camera", imageId: photo.id)
        if !latitude.isEmpty || !longitude.isEmpty {
            guard let lat = Double(latitude), let lon = Double(longitude) else {
                workspace.errorMessage = "Enter both latitude and longitude as numbers."
                return
            }
            hint.position = GeoPosition(
                latitude: lat, longitude: lon, altitude: Double(altitude), altitudeDatum: altitudeDatum,
                uncertaintyMetres: 10)
        }
        if !yaw.isEmpty || !pitch.isEmpty {
            guard let yawValue = Double(yaw), let pitchValue = Double(pitch) else {
                workspace.errorMessage = "Enter both yaw and pitch as numbers."
                return
            }
            hint.attitude = Attitude(yaw: yawValue, pitch: pitchValue, roll: Double(roll) ?? 0)
        }
        workspace.save(hint: hint)
    }
}

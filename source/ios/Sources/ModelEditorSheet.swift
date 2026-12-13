enum ModelEditorSheet: String, Identifiable {
    case colour = "Colour"
    case transform = "Scale and orientation"
    case information = "Model information"
    case export = "Export edited model"

    var id: String { rawValue }
}

enum ProcessingFailureAdvice {
    static func action(for error: String) -> String? {
        let message = error.lowercased()
        if ["no space", "disk budget", "disk space", "disk full"].contains(where: message.contains) {
            return "Check free space and the disk budget. Review generated files before resuming."
        }
        if ["out of memory", "outofmemory", "memory budget", "mib is available"].contains(where: message.contains) {
            return "Review the memory budget, close other apps or try Fast quality with a smaller depth width."
        }
        if ["unregistered", "triangulat", "register cameras", "insufficient matches", "overlap", "camera alignment"]
            .contains(where: message.contains)
        {
            return "Inspect matched pairs and unplaced cameras. Add overlapping views across gaps and retry alignment."
        }
        if ["permission denied", "access denied", "read-only"].contains(where: message.contains) {
            return "Check access to the project folder, original photos and output volume."
        }
        return nil
    }
}

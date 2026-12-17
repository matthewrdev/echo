import EchoDrone
import Foundation

struct DroneImportRequest: Identifiable {
    let id = UUID()
    let source: DroneSource?
    let target: DroneImportTarget?
}

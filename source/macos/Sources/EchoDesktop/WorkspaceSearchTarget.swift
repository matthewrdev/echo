import Foundation

enum WorkspaceSearchTarget {
    case images
    case destination(String, WorkspaceDestination)
    case filter(String, ProjectArtifactFilter)
    case polygon(String)
    case terrain
    case dem(String)
    case sheet(WorkspaceSheet)
}

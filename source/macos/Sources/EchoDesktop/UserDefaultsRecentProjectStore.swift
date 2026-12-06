import Foundation

final class UserDefaultsRecentProjectStore: RecentProjectStore {
    private let defaults: UserDefaults
    private let key = "recentProjectsV1"

    init(defaults: UserDefaults) { self.defaults = defaults }

    func load() -> [RecentProject] {
        guard let data = defaults.data(forKey: key),
            let projects = try? JSONDecoder().decode([RecentProject].self, from: data)
        else { return [] }
        var seen: Set<String> = []
        let migrated = projects.sorted { $0.lastOpened > $1.lastOpened }.compactMap { project -> RecentProject? in
            let path = ProjectFileLocation.canonical(project.path)
            guard seen.insert(path).inserted else { return nil }
            return RecentProject(path: path, name: project.name, lastOpened: project.lastOpened)
        }
        return save(migrated)
    }

    func record(path: String, name: String) -> [RecentProject] {
        let canonical = ProjectFileLocation.canonical(path)
        var projects = load().filter { $0.path != canonical }
        projects.insert(RecentProject(path: canonical, name: name, lastOpened: Date()), at: 0)
        return save(projects)
    }

    func remove(path: String) -> [RecentProject] {
        save(load().filter { $0.path != ProjectFileLocation.canonical(path) })
    }

    func rename(path: String, name: String) -> [RecentProject] {
        save(
            load().map { project in
                project.path == ProjectFileLocation.canonical(path)
                    ? RecentProject(path: project.path, name: name, lastOpened: project.lastOpened) : project
            })
    }

    private func save(_ projects: [RecentProject]) -> [RecentProject] {
        if let data = try? JSONEncoder().encode(projects) { defaults.set(data, forKey: key) }
        return projects
    }
}

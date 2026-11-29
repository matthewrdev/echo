enum ActivityLogScope {
    case running
    case stage
    case commands

    func stage(selected: PipelineStage, running: RunProgress?) -> PipelineStage {
        if self == .running, let running, let stage = PipelineStage(rawValue: running.stage) {
            return stage
        }
        return selected
    }
}

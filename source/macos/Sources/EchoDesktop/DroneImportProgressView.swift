import SwiftUI

struct DroneImportProgressView: View {
    let monitor: DroneImportMonitor
    @State private var started = Date()

    var body: some View {
        TimelineView(.periodic(from: started, by: 0.2)) { context in
            let progress = monitor.snapshot
            VStack(alignment: .leading, spacing: 12) {
                HStack {
                    Text(progress.stage).font(.headline).lineLimit(1)
                    Spacer()
                    Text(
                        Duration.seconds(max(0, context.date.timeIntervalSince(started))).formatted(
                            .time(pattern: .minuteSecond))
                    )
                    .foregroundStyle(.secondary).monospacedDigit()
                }
                ProgressView(value: progress.fraction).progressViewStyle(.linear)
                    .accessibilityLabel(progress.stage)
                Text(progress.detail).font(.callout.monospacedDigit()).foregroundStyle(.secondary)
                    .lineLimit(2).truncationMode(.middle)
            }
            .frame(width: 480)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

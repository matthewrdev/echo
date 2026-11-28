import SwiftUI

struct PhoneIntegerSetting: View {
    let title: String
    @Binding var value: Int
    let range: ClosedRange<Int>
    var step = 1
    var body: some View {
        HStack {
            Stepper(title, value: $value, in: range, step: step)
            TextField(title, value: $value, format: .number.grouping(.never))
                .keyboardType(.numberPad).multilineTextAlignment(.trailing).frame(width: 78)
                .onSubmit { value = min(range.upperBound, max(range.lowerBound, value)) }
        }
    }
}

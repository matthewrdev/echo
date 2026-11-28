import SwiftUI

struct PhoneDecimalSetting: View {
    let title: String
    @Binding var value: Double
    let range: ClosedRange<Double>
    var body: some View {
        HStack {
            Text(title)
            Spacer()
            TextField(title, value: $value, format: .number.grouping(.never))
                .keyboardType(.decimalPad).multilineTextAlignment(.trailing).frame(width: 95)
                .onSubmit { value = min(range.upperBound, max(range.lowerBound, value)) }
        }
    }
}

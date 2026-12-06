import EchoRendering
import SwiftUI

struct GlbInformationView: View {
    let information: GlbInformation

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 20) {
                ForEach(information.sections, id: \.title) { section in
                    VStack(alignment: .leading, spacing: 8) {
                        Text(section.title).font(.title3.bold())
                        if section.entries.isEmpty {
                            Text("None").foregroundStyle(.secondary)
                        }
                        ForEach(Array(section.entries.enumerated()), id: \.offset) { _, entry in
                            GroupBox {
                                Grid(alignment: .topLeading, horizontalSpacing: 20, verticalSpacing: 6) {
                                    ForEach(Array(entry.fields.enumerated()), id: \.offset) { _, field in
                                        GridRow(alignment: .top) {
                                            Text(field.label).foregroundStyle(.secondary)
                                            Text(field.value).textSelection(.enabled)
                                                .frame(maxWidth: .infinity, alignment: .leading)
                                        }
                                    }
                                }.padding(4).frame(maxWidth: .infinity, alignment: .leading)
                            } label: {
                                Text(entry.title).textSelection(.enabled)
                            }
                        }
                    }
                }
                DisclosureGroup("glTF JSON") {
                    Text(information.json).font(.system(.caption, design: .monospaced))
                        .textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                }
            }.padding(16)
        }
        .accessibilityIdentifier("glb.information")
    }
}

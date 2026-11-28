import Foundation

@MainActor
public protocol QuickTransferDatagrams: AnyObject {
    func open() async throws
    func send(_ data: [UInt8]) throws
    func drain() throws -> [[UInt8]]
    func close()
}

import CoreBluetooth
import EchoDiagnostics
import Foundation

@MainActor
public final class DJIBluetoothConnection: NSObject, QuickTransferBluetooth, @preconcurrency CBCentralManagerDelegate,
    @preconcurrency CBPeripheralDelegate
{
    private let logger: any EchoLogging
    private let identity: String
    private let mediaIdentity: String
    private var central: CBCentralManager?
    private var peripherals: [UUID: CBPeripheral] = [:]
    private var devices: [UUID: QuickTransferDevice] = [:]
    private var peripheral: CBPeripheral?
    private var writer: CBCharacteristic?
    private var notifying: Set<String> = []
    private var failure: Error?
    private var streams: [String: DUMLStream] = [:]
    private var paired = false
    private var needsApproval = false
    private var ssid: String?
    private var password: String?
    private var sequence: UInt16 = 0xa000

    public init(identity: String, logger: any EchoLogging, mediaIdentity: String? = nil) {
        self.logger = logger
        self.identity = identity
        self.mediaIdentity = mediaIdentity ?? identity
        super.init()
    }

    public func scan() async throws -> [QuickTransferDevice] {
        close()
        if central == nil { central = CBCentralManager(delegate: self, queue: .main) }
        try await wait(seconds: 5) { self.central?.state != .unknown && self.central?.state != .resetting }
        guard central?.state == .poweredOn else {
            throw QuickTransferError("Enable Bluetooth and allow Echo to use it in Settings.")
        }
        logger.info("drone.bluetooth.scanStarted")
        devices = [:]
        peripherals = [:]
        central?.scanForPeripherals(withServices: [CBUUID(string: "FFF0")])
        defer { central?.stopScan() }
        try await Task.sleep(for: .seconds(5))
        logger.info("drone.bluetooth.scanCompleted", fields: ["devices": String(devices.count)])
        return devices.values.sorted { $0.name < $1.name }
    }

    public func connect(_ device: QuickTransferDevice, status: (String) -> Void) async throws
        -> QuickTransferCredentials
    {
        close()
        guard let found = peripherals[device.id], let central, central.state == .poweredOn else {
            throw QuickTransferError("Scan again to find the drone.")
        }
        peripheral = found
        found.delegate = self
        central.connect(found)
        do {
            logger.info("drone.bluetooth.connecting")
            status("Connecting over Bluetooth…")
            try await wait(seconds: 12) { self.writer != nil && self.notifying.contains("FFF4") }
            // Mini 3 Pro DJI Fly subscribes FFF4's CCCD, then announces its
            // software identity on FFF5. It does not write FFF4's value.
            try await writeWhenReady(
                command: 0x93, payload: DJIBluetoothHandshake.deviceInformation(identity: mediaIdentity))
            try await writeWhenReady(
                command: 0x45,
                payload: DJIBytes.string(identity.replacingOccurrences(of: "-", with: "")) + DJIBytes.string("DJI FLY"))
            let deadline = ContinuousClock.now + .seconds(45)
            var announced = false
            while !paired {
                try check()
                if needsApproval && !announced {
                    status("Confirm on the Mini 3 Pro: hold its power button for two seconds while its lights flash.")
                    logger.info("drone.bluetooth.approvalRequired")
                    announced = true
                }
                guard ContinuousClock.now < deadline else {
                    throw QuickTransferError(
                        "Pairing timed out. Confirm on the drone when its lights flash, then retry.")
                }
                try await Task.sleep(for: .milliseconds(50))
            }
            logger.info("drone.bluetooth.paired")
            status("Reading the drone's Wi-Fi connection…")
            for _ in 0..<8 {
                if ssid == nil { try await writeWhenReady(command: 7) }
                try await Task.sleep(for: .milliseconds(250))
                if password == nil { try await writeWhenReady(command: 0x0e) }
                try await Task.sleep(for: .milliseconds(350))
                try check()
                if ssid != nil && password != nil { break }
            }
            guard let ssid, let password, ssid.utf8.count <= 32, (8...63).contains(password.utf8.count) else {
                throw QuickTransferError(
                    "The drone paired but did not provide usable Wi-Fi credentials. This firmware may need a different handshake."
                )
            }
            // The aircraft already advertises its AP. The captured Fly handover
            // joins it directly, without the Osmo ConnectToWiFi (07/47) command.
            logger.info("drone.bluetooth.credentialsReceived")
            return QuickTransferCredentials(ssid: ssid, password: password)
        } catch {
            logger.failure("drone.bluetooth.connect", error: error)
            close()
            throw error
        }
    }

    public func close() {
        central?.stopScan()
        if let peripheral {
            peripheral.delegate = nil
            central?.cancelPeripheralConnection(peripheral)
        }
        peripheral = nil
        writer = nil
        notifying = []
        streams = [:]
        failure = nil
        paired = false
        needsApproval = false
        ssid = nil
        password = nil
    }

    public func centralManagerDidUpdateState(_ central: CBCentralManager) {
        if central.state != .poweredOn, peripheral != nil {
            failure = QuickTransferError("Bluetooth became unavailable.")
        }
    }

    public func centralManager(
        _ central: CBCentralManager, didDiscover peripheral: CBPeripheral,
        advertisementData: [String: Any], rssi: NSNumber
    ) {
        let name = advertisementData[CBAdvertisementDataLocalNameKey] as? String ?? peripheral.name ?? "DJI device"
        let manufacturer = advertisementData[CBAdvertisementDataManufacturerDataKey] as? Data
        let advertisedDJI = manufacturer?.starts(with: [0xaa, 0x08]) == true
        let namedDJI = name.localizedCaseInsensitiveContains("DJI") || name.localizedCaseInsensitiveContains("Mini 3")
        guard advertisedDJI || namedDJI else { return }
        peripherals[peripheral.identifier] = peripheral
        devices[peripheral.identifier] = QuickTransferDevice(id: peripheral.identifier, name: name)
    }

    public func centralManager(_ central: CBCentralManager, didConnect peripheral: CBPeripheral) {
        guard peripheral === self.peripheral else { return }
        peripheral.discoverServices([CBUUID(string: "FFF0")])
    }

    public func centralManager(_ central: CBCentralManager, didFailToConnect peripheral: CBPeripheral, error: Error?) {
        guard peripheral === self.peripheral else { return }
        failure = error ?? QuickTransferError("Could not connect to the drone.")
    }

    public func centralManager(
        _ central: CBCentralManager, didDisconnectPeripheral peripheral: CBPeripheral, error: Error?
    ) {
        guard peripheral === self.peripheral else { return }
        failure = error ?? QuickTransferError("The drone's Bluetooth connection closed.")
    }

    public func peripheral(_ peripheral: CBPeripheral, didDiscoverServices error: Error?) {
        guard peripheral === self.peripheral else { return }
        if let error {
            failure = error
            return
        }
        for service in peripheral.services ?? [] {
            peripheral.discoverCharacteristics([CBUUID(string: "FFF4"), CBUUID(string: "FFF5")], for: service)
        }
    }

    public func peripheral(_ peripheral: CBPeripheral, didDiscoverCharacteristicsFor service: CBService, error: Error?)
    {
        guard peripheral === self.peripheral else { return }
        if let error {
            failure = error
            return
        }
        for characteristic in service.characteristics ?? [] {
            switch characteristic.uuid.uuidString {
            case "FFF4": break
            case "FFF5": writer = characteristic
            default: continue
            }
            if characteristic.uuid == CBUUID(string: "FFF4") {
                peripheral.setNotifyValue(true, for: characteristic)
            }
        }
    }

    public func peripheral(
        _ peripheral: CBPeripheral, didUpdateNotificationStateFor characteristic: CBCharacteristic, error: Error?
    ) {
        guard peripheral === self.peripheral else { return }
        if let error {
            failure = error
            return
        }
        if characteristic.isNotifying { notifying.insert(characteristic.uuid.uuidString) }
    }

    public func peripheral(_ peripheral: CBPeripheral, didWriteValueFor characteristic: CBCharacteristic, error: Error?)
    {
        guard peripheral === self.peripheral else { return }
        if let error { failure = error }
    }

    public func peripheral(
        _ peripheral: CBPeripheral, didUpdateValueFor characteristic: CBCharacteristic, error: Error?
    ) {
        guard peripheral === self.peripheral else { return }
        if let error {
            failure = error
            return
        }
        guard let data = characteristic.value else { return }
        let key = characteristic.uuid.uuidString
        var stream = streams[key] ?? DUMLStream()
        let frames = stream.append(Array(data))
        streams[key] = stream
        for frame in frames where frame.set == 7 && frame.sender == 7 && frame.receiver == 2 {
            switch frame.command {
            case 0x45:
                paired = frame.payload == [0, 1]
                needsApproval = frame.payload == [0, 2]
                if !paired && !needsApproval { failure = QuickTransferError("The drone declined pairing.") }
            case 0x46:
                if frame.payload.first == 1 {
                    do {
                        try write(command: 0x46, payload: [0], flags: 0xc0, id: frame.sequence)
                        paired = true
                    } catch { failure = error }
                }
            case 7: ssid = DJIBytes.responseString(frame.payload)
            case 0x0e: password = DJIBytes.responseString(frame.payload)
            default: break
            }
        }
    }

    private func writeWhenReady(command: UInt8, payload: [UInt8] = []) async throws {
        try await wait(seconds: 5) {
            guard let peripheral = self.peripheral else { return false }
            return peripheral.canSendWriteWithoutResponse
                && peripheral.maximumWriteValueLength(for: .withoutResponse) >= payload.count + 13
        }
        try write(command: command, payload: payload)
    }

    private func write(command: UInt8, payload: [UInt8] = [], flags: UInt8 = 0x40, id: UInt16? = nil) throws {
        try check()
        guard let peripheral, let writer else { throw QuickTransferError("Bluetooth is disconnected.") }
        sequence &+= 1
        let bytes = DUMLFrame(
            receiver: 7, sequence: id ?? sequence, flags: flags,
            set: 7, command: command, payload: payload
        ).encoded()
        guard peripheral.canSendWriteWithoutResponse,
            bytes.count <= peripheral.maximumWriteValueLength(for: .withoutResponse)
        else {
            throw QuickTransferError("The drone's Bluetooth link cannot accept the pairing request. Retry nearby.")
        }
        peripheral.writeValue(Data(bytes), for: writer, type: .withoutResponse)
    }

    private func check() throws {
        try Task.checkCancellation()
        if let failure { throw failure }
    }

    private func wait(seconds: Int, until condition: () -> Bool) async throws {
        let deadline = ContinuousClock.now + .seconds(seconds)
        while !condition() {
            try check()
            guard ContinuousClock.now < deadline else {
                throw QuickTransferError("The drone's Bluetooth service did not respond.")
            }
            try await Task.sleep(for: .milliseconds(50))
        }
    }
}

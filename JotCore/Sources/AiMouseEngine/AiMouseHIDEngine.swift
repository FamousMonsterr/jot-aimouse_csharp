// Copyright 2026 Jot-AiMouse contributors
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     https://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

import CoreBluetooth
import Foundation
import IOKit
import IOKit.hid

/// Dual-transport native macOS hardware driver for VenFish / MicLink / Telink
/// Bluetooth & 2.4 GHz AI voice mice (including `AiMouse M108L`).
///
/// Why BOTH `IOHIDManager` AND `CoreBluetooth`?
/// - Over Bluetooth HID on macOS, `AiMouse M108L` exposes a compound `IOHIDDevice`
///   whose `PrimaryUsagePage = 1` (Mouse) while carrying vendor reports `0xA6`
///   (button events) and `0xA5` (ADPCM audio) inside a Vendor Collection (`0xFF81`).
///   Opening by VID/PID (`0x248A:0x71AC`) or product name WITHOUT filtering on
///   `UsagePage 0xFF81` receives `0xA6`/`0xA5` reports immediately via `IOHIDManager`.
/// - Some MicLink / VenFish firmware revisions also transmit button notifications
///   and ADPCM audio over the companion BLE GATT services (`A8253F01` / `A1520001`).
/// - Running both listeners with automatic 80ms event deduplication guarantees
///   rock-solid button detection across Bluetooth LE and 2.4 GHz USB modes.
public final class AiMouseHIDEngine: NSObject, ObservableObject, @unchecked Sendable {
    public struct PacketLogEntry: Identifiable, Sendable {
        public let id = UUID()
        public let timestamp: Date
        public let transport: String
        public let hex: String
        public let decoded: String
    }

    public enum ConnectionState: Equatable, Sendable {
        case stopped
        case scanning
        case connected(name: String, transport: String)
        case permissionDenied
    }

    @Published public private(set) var connectionState: ConnectionState = .stopped
    @Published public private(set) var recentPackets: [PacketLogEntry] = []
    @Published public private(set) var lastButtonDescription: String = "No button pressed yet"

    /// Fired when the mouse triggers a dictation/action button. Called on an internal queue.
    public var onButtonEvent: ((AiMouseProtocol.ButtonRole, Bool) -> Void)?

    public var isConnected: Bool {
        stateLock.lock()
        defer { stateLock.unlock() }
        return !hidDevices.isEmpty || activePeripheral != nil
    }

    // MARK: - Internal state

    private let stateLock = NSLock()
    private var started = false
    private var voiceStreamActive = false
    private var adpcmDecoder = ImaAdpcmDecoder()
    private var bleAudioAccumulator = Data()
    private var audioConsumerID: UUID?
    private var audioConsumer: (([Int16]) -> Void)?

    // Event deduplication (HID + BLE can both report the same press)
    private var lastEventRole: AiMouseProtocol.ButtonRole?
    private var lastEventDown: Bool?
    private var lastEventTime: TimeInterval = 0

    // Custom learned button overrides stored in UserDefaults
    private let defaults = UserDefaults.standard
    private var learningCompletion: ((UInt8) -> Void)?

    // IOHIDManager (runs on a dedicated CFRunLoop thread, matching EventTapEngine)
    private var hidThread: Thread?
    private var hidRunLoop: CFRunLoop?
    private var hidManager: IOHIDManager?
    private var hidDevices: [IOHIDDevice] = []
    private var hidReportBuffers: [UnsafeMutablePointer<UInt8>] = []

    // CoreBluetooth
    private let bleQueue = DispatchQueue(label: "com.famousmonsterr.jot-aimouse.ble")
    private var central: CBCentralManager?
    private var activePeripheral: CBPeripheral?
    private var bleWriteChar: CBCharacteristic?
    private var bleNotifyChar: CBCharacteristic?

    public override init() {
        super.init()
    }

    deinit {
        stop()
    }

    // MARK: - Lifecycle

    public func start() {
        stateLock.lock()
        if started {
            stateLock.unlock()
            return
        }
        started = true
        stateLock.unlock()

        updateConnectionState(.scanning)
        startHID()
        startBLE()
        Log.aiMouse.info("AiMouseHIDEngine started (IOHIDManager + CoreBluetooth)")
    }

    public func stop() {
        stateLock.lock()
        guard started else {
            stateLock.unlock()
            return
        }
        started = false
        voiceStreamActive = false
        audioConsumer = nil
        audioConsumerID = nil
        stateLock.unlock()

        stopHID()
        stopBLE()
        updateConnectionState(.stopped)
        Log.aiMouse.info("AiMouseHIDEngine stopped")
    }

    // MARK: - Audio consumer & Mouse Microphone control

    public func setAudioConsumer(id: UUID, consumer: @escaping ([Int16]) -> Void) {
        stateLock.lock()
        audioConsumerID = id
        audioConsumer = consumer
        adpcmDecoder.reset()
        bleAudioAccumulator.removeAll(keepingCapacity: true)
        stateLock.unlock()
    }

    public func clearAudioConsumer(id: UUID) {
        stateLock.lock()
        if audioConsumerID == id {
            audioConsumer = nil
            audioConsumerID = nil
        }
        stateLock.unlock()
    }

    public func openMouseMicrophone() {
        stateLock.lock()
        voiceStreamActive = true
        adpcmDecoder.reset()
        bleAudioAccumulator.removeAll(keepingCapacity: true)
        stateLock.unlock()

        sendCommand(AiMouseProtocol.cmdOpenMic)
        sendCommand(AiMouseProtocol.cmdOpenLed)
    }

    public func closeMouseMicrophone() {
        stateLock.lock()
        voiceStreamActive = false
        stateLock.unlock()

        sendCommand(AiMouseProtocol.cmdCloseMic)
        sendCommand(AiMouseProtocol.cmdCloseLed)
    }

    /// Captures the very next non-zero control command byte from the mouse so
    /// users with uncommon MicLink/VenFish models can bind their custom button.
    public func beginLearningPrimaryButton(completion: @escaping @Sendable (UInt8) -> Void) {
        stateLock.lock()
        learningCompletion = completion
        stateLock.unlock()
    }

    public func cancelLearningPrimaryButton() {
        stateLock.lock()
        learningCompletion = nil
        stateLock.unlock()
    }

    public var customPrimaryDownCode: UInt8? {
        let val = defaults.integer(forKey: "aiMouseCustomDownCode")
        return val > 0 ? UInt8(val & 0xFF) : nil
    }

    public var customPrimaryUpCode: UInt8? {
        let val = defaults.integer(forKey: "aiMouseCustomUpCode")
        return val > 0 ? UInt8(val & 0xFF) : nil
    }

    public func setCustomPrimaryCodes(down: UInt8?, up: UInt8?) {
        if let down {
            defaults.set(Int(down), forKey: "aiMouseCustomDownCode")
        } else {
            defaults.removeObject(forKey: "aiMouseCustomDownCode")
        }
        if let up {
            defaults.set(Int(up), forKey: "aiMouseCustomUpCode")
        } else {
            defaults.removeObject(forKey: "aiMouseCustomUpCode")
        }
    }

    // MARK: - Outbound commands

    private func sendCommand(_ command: Data) {
        // 1. Send over CoreBluetooth GATT if connected
        bleQueue.async { [weak self] in
            guard let self, let peripheral = self.activePeripheral, let char = self.bleWriteChar else { return }
            let writeType: CBCharacteristicWriteType = char.properties.contains(.writeWithoutResponse)
                ? .withoutResponse
                : .withResponse
            peripheral.writeValue(command, for: char, type: writeType)
        }

        // 2. Send over IOHID output report 0xA6 if HID device is open
        let devices = stateLock.withLock { hidDevices }
        guard !devices.isEmpty else { return }
        let report = AiMouseProtocol.hidReportA6(command: command)
        report.withUnsafeBytes { raw in
            guard let ptr = raw.baseAddress?.assumingMemoryBound(to: UInt8.self) else { return }
            for device in devices {
                IOHIDDeviceSetReport(device, kIOHIDReportTypeOutput, CFIndex(0xA6), ptr, report.count)
            }
        }
    }

    // MARK: - IOHIDManager transport

    private func startHID() {
        let thread = Thread { [weak self] in
            self?.hidThreadMain()
        }
        thread.name = "com.famousmonsterr.jot-aimouse.hid"
        thread.qualityOfService = .userInteractive
        hidThread = thread
        thread.start()
    }

    private func stopHID() {
        if let rl = hidRunLoop {
            CFRunLoopStop(rl)
        }
        if let manager = hidManager {
            IOHIDManagerClose(manager, IOOptionBits(kIOHIDOptionsTypeNone))
        }
        stateLock.withLock {
            hidDevices.removeAll()
            for buf in hidReportBuffers {
                buf.deallocate()
            }
            hidReportBuffers.removeAll()
        }
        hidManager = nil
        hidRunLoop = nil
        hidThread = nil
    }

    private func hidThreadMain() {
        let manager = IOHIDManagerCreate(kCFAllocatorDefault, IOOptionBits(kIOHIDOptionsTypeNone))
        hidManager = manager

        // Match ALL HID devices and filter in matchingCallback by VID/PID or product name.
        // CRITICAL: Do NOT filter by UsagePage 0xFF81 — macOS reports AiMouse M108L as
        // PrimaryUsagePage = 1 (Generic Desktop) / PrimaryUsage = 2 (Mouse).
        IOHIDManagerSetDeviceMatching(manager, nil)

        let ctx = Unmanaged.passUnretained(self).toOpaque()
        IOHIDManagerRegisterDeviceMatchingCallback(manager, { context, _, _, device in
            guard let context else { return }
            let engine = Unmanaged<AiMouseHIDEngine>.fromOpaque(context).takeUnretainedValue()
            engine.handleHIDDeviceMatched(device)
        }, ctx)

        IOHIDManagerRegisterDeviceRemovalCallback(manager, { context, _, _, device in
            guard let context else { return }
            let engine = Unmanaged<AiMouseHIDEngine>.fromOpaque(context).takeUnretainedValue()
            engine.handleHIDDeviceRemoved(device)
        }, ctx)

        guard let rl = CFRunLoopGetCurrent() else { return }
        hidRunLoop = rl
        IOHIDManagerScheduleWithRunLoop(manager, rl, CFRunLoopMode.defaultMode.rawValue)

        let openResult = IOHIDManagerOpen(manager, IOOptionBits(kIOHIDOptionsTypeNone))
        if openResult == kIOReturnNotPermitted {
            Log.aiMouse.warning("IOHIDManagerOpen returned kIOReturnNotPermitted — Input Monitoring permission needed")
            updateConnectionState(.permissionDenied)
        } else if openResult != kIOReturnSuccess {
            Log.aiMouse.warning("IOHIDManagerOpen status: \(openResult)")
        }

        CFRunLoopRun()
    }

    private func isTargetAiMouse(_ device: IOHIDDevice) -> (matched: Bool, name: String, vid: Int, pid: Int) {
        let vid = (IOHIDDeviceGetProperty(device, kIOHIDVendorIDKey as CFString) as? NSNumber)?.intValue ?? 0
        let pid = (IOHIDDeviceGetProperty(device, kIOHIDProductIDKey as CFString) as? NSNumber)?.intValue ?? 0
        let product = (IOHIDDeviceGetProperty(device, kIOHIDProductKey as CFString) as? String) ?? ""
        let manufacturer = (IOHIDDeviceGetProperty(device, kIOHIDManufacturerKey as CFString) as? String) ?? ""
        let combined = "\(manufacturer) \(product)".lowercased()

        // Exact AiMouse M108L match
        if vid == AiMouseProtocol.telinkVendorID && pid == AiMouseProtocol.m108LProductID {
            return (true, product.isEmpty ? "AiMouse M108L" : product, vid, pid)
        }
        // Product name match (MicLink, VenFish, AiMouse, M108, M500, M600, etc.)
        if AiMouseProtocol.knownProductSubstrings.contains(where: { combined.contains($0) }) {
            return (true, product.isEmpty ? "AI Mouse" : product, vid, pid)
        }
        // Known Telink / MicLink VID with vendor report buffer (>= 32 bytes)
        let maxIn = (IOHIDDeviceGetProperty(device, kIOHIDMaxInputReportSizeKey as CFString) as? NSNumber)?.intValue ?? 0
        if AiMouseProtocol.knownVendorIDs.contains(vid) && maxIn >= 32 {
            return (true, product.isEmpty ? String(format: "AI Mouse (%04X:%04X)", vid, pid) : product, vid, pid)
        }
        return (false, product, vid, pid)
    }

    private func handleHIDDeviceMatched(_ device: IOHIDDevice) {
        let info = isTargetAiMouse(device)
        guard info.matched else { return }

        let alreadyTracked = stateLock.withLock { hidDevices.contains(where: { $0 === device }) }
        guard !alreadyTracked else { return }

        let ret = IOHIDDeviceOpen(device, IOOptionBits(kIOHIDOptionsTypeNone))
        if ret == kIOReturnNotPermitted {
            Log.aiMouse.warning("IOHIDDeviceOpen denied for \(info.name, privacy: .public) — grant Input Monitoring in System Settings")
            updateConnectionState(.permissionDenied)
            return
        }

        let bufSize = max(
            256,
            (IOHIDDeviceGetProperty(device, kIOHIDMaxInputReportSizeKey as CFString) as? NSNumber)?.intValue ?? 256
        )
        let buffer = UnsafeMutablePointer<UInt8>.allocate(capacity: bufSize)
        buffer.initialize(repeating: 0, count: bufSize)

        stateLock.withLock {
            hidDevices.append(device)
            hidReportBuffers.append(buffer)
        }

        let ctx = Unmanaged.passUnretained(self).toOpaque()
        IOHIDDeviceRegisterInputReportCallback(
            device,
            buffer,
            bufSize,
            { context, _, _, _, reportID, report, reportLength in
                guard let context, reportLength > 0 else { return }
                let engine = Unmanaged<AiMouseHIDEngine>.fromOpaque(context).takeUnretainedValue()
                let data = Data(bytes: report, count: reportLength)
                engine.handleHIDInputReport(reportID: UInt8(reportID & 0xFF), data: data)
            },
            ctx
        )

        Log.aiMouse.info("HID connected: \(info.name, privacy: .public) (VID=0x\(String(info.vid, radix: 16), privacy: .public) PID=0x\(String(info.pid, radix: 16), privacy: .public))")
        updateConnectionState(.connected(name: info.name, transport: "Bluetooth HID"))
    }

    private func handleHIDDeviceRemoved(_ device: IOHIDDevice) {
        let removed: Bool = stateLock.withLock {
            guard let idx = hidDevices.firstIndex(where: { $0 === device }) else { return false }
            hidDevices.remove(at: idx)
            return true
        }
        guard removed else { return }
        Log.aiMouse.info("HID AI Mouse disconnected")
        refreshConnectionState()
    }

    private func handleHIDInputReport(reportID: UInt8, data: Data) {
        // Ignore high-frequency standard pointer movement (Report ID 0x03) and standard keys (0x01)
        if reportID == 0x03 || reportID == 0x01 { return }

        guard let event = AiMouseProtocol.parseHIDReport(reportID: reportID, data: data) else {
            if reportID == 0xA6 || reportID == 0x0C || reportID == 0x1C {
                recordPacket(transport: "HID 0x\(String(format: "%02X", reportID))", data: data, decoded: "Ignored control")
            }
            return
        }
        dispatchParsedEvent(event, transport: "HID 0x\(String(format: "%02X", reportID))", rawData: data)
    }

    // MARK: - CoreBluetooth GATT transport

    private func startBLE() {
        bleQueue.async { [weak self] in
            guard let self else { return }
            self.central = CBCentralManager(delegate: self, queue: self.bleQueue, options: [
                CBCentralManagerOptionShowPowerAlertKey: false,
            ])
        }
    }

    private func stopBLE() {
        bleQueue.async { [weak self] in
            guard let self else { return }
            if let central = self.central {
                central.stopScan()
                if let p = self.activePeripheral {
                    central.cancelPeripheralConnection(p)
                }
            }
            self.activePeripheral = nil
            self.bleWriteChar = nil
            self.bleNotifyChar = nil
            self.central = nil
        }
    }

    private func attachConnectedOrScanBLE(_ central: CBCentralManager) {
        let serviceUUIDs = [
            CBUUID(string: AiMouseProtocol.blePrimaryServiceUUID),
            CBUUID(string: AiMouseProtocol.bleAltServiceUUID),
        ]

        // 1. Grab already-connected Bluetooth HID mice directly (no pairing popup needed!)
        let connected = central.retrieveConnectedPeripherals(withServices: serviceUUIDs)
        if let peripheral = connected.first {
            Log.aiMouse.info("BLE found already-connected AI Mouse: \(peripheral.name ?? "AiMouse", privacy: .public)")
            activePeripheral = peripheral
            peripheral.delegate = self
            central.connect(peripheral, options: nil)
            return
        }

        // 2. Also scan briefly for advertising peripherals carrying MicLink GATT services
        central.scanForPeripherals(withServices: serviceUUIDs, options: [
            CBCentralManagerScanOptionAllowDuplicatesKey: false,
        ])
    }

    // MARK: - Unified event & audio dispatch

    private func dispatchParsedEvent(_ event: AiMouseProtocol.ParsedEvent, transport: String, rawData: Data) {
        switch event {
        case .audioADPCM(let adpcm):
            handleIncomingADPCM(adpcm, isBLE: transport.hasPrefix("BLE"))

        case .buttonDown(let role, let rawCode):
            if checkLearningHook(rawCode: rawCode) { return }
            let mappedRole = overrideRoleIfCustom(rawCode: rawCode, fallback: role, isDown: true)
            recordPacket(transport: transport, data: rawData, decoded: "\(mappedRole.rawValue) DOWN (0x\(String(format: "%02X", rawCode)))")
            emitDeduplicated(role: mappedRole, isDown: true, rawCode: rawCode)

        case .buttonUp(let role, let rawCode):
            let mappedRole = overrideRoleIfCustom(rawCode: rawCode, fallback: role, isDown: false)
            recordPacket(transport: transport, data: rawData, decoded: "\(mappedRole.rawValue) UP (0x\(String(format: "%02X", rawCode)))")
            emitDeduplicated(role: mappedRole, isDown: false, rawCode: rawCode)

        case .unknownControl(let rawCode):
            if checkLearningHook(rawCode: rawCode) { return }
            if let customDown = customPrimaryDownCode, rawCode == customDown {
                recordPacket(transport: transport, data: rawData, decoded: "Custom Voice DOWN (0x\(String(format: "%02X", rawCode)))")
                emitDeduplicated(role: .voicePrimary, isDown: true, rawCode: rawCode)
            } else if let customUp = customPrimaryUpCode, rawCode == customUp {
                recordPacket(transport: transport, data: rawData, decoded: "Custom Voice UP (0x\(String(format: "%02X", rawCode)))")
                emitDeduplicated(role: .voicePrimary, isDown: false, rawCode: rawCode)
            } else {
                recordPacket(transport: transport, data: rawData, decoded: "Unknown code 0x\(String(format: "%02X", rawCode))")
            }
        }
    }

    private func checkLearningHook(rawCode: UInt8) -> Bool {
        let cb: ((UInt8) -> Void)? = stateLock.withLock {
            let fn = learningCompletion
            learningCompletion = nil
            return fn
        }
        guard let cb else { return false }
        cb(rawCode)
        return true
    }

    private func overrideRoleIfCustom(rawCode: UInt8, fallback: AiMouseProtocol.ButtonRole, isDown: Bool) -> AiMouseProtocol.ButtonRole {
        if isDown, let customDown = customPrimaryDownCode, rawCode == customDown {
            return .voicePrimary
        }
        if !isDown, let customUp = customPrimaryUpCode, rawCode == customUp {
            return .voicePrimary
        }
        return fallback
    }

    private func emitDeduplicated(role: AiMouseProtocol.ButtonRole, isDown: Bool, rawCode: UInt8) {
        let now = ProcessInfo.processInfo.systemUptime
        let duplicate: Bool = stateLock.withLock {
            if lastEventRole == role && lastEventDown == isDown && (now - lastEventTime) < 0.08 {
                return true
            }
            lastEventRole = role
            lastEventDown = isDown
            lastEventTime = now
            return false
        }
        guard !duplicate else { return }

        let desc = "\(role == .voicePrimary ? "Voice" : role == .voiceSecondary ? "Secondary" : "AI") \(isDown ? "Pressed" : "Released") (0x\(String(format: "%02X", rawCode)))"
        Task { @MainActor [weak self] in
            self?.lastButtonDescription = desc
        }
        onButtonEvent?(role, isDown)
    }

    private func handleIncomingADPCM(_ adpcm: Data, isBLE: Bool) {
        let (samples, consumer): ([Int16], (([Int16]) -> Void)?) = stateLock.withLock {
            guard let consumer = audioConsumer else { return ([], nil) }
            if isBLE {
                bleAudioAccumulator.append(adpcm)
                guard bleAudioAccumulator.count >= 100 else { return ([], nil) }
                let block = bleAudioAccumulator.prefix(100)
                bleAudioAccumulator.removeFirst(100)
                return (adpcmDecoder.decode(Data(block)), consumer)
            } else {
                return (adpcmDecoder.decode(adpcm), consumer)
            }
        }
        if !samples.isEmpty, let consumer {
            consumer(samples)
        }
    }

    // MARK: - UI state publishing

    private func refreshConnectionState() {
        let state: ConnectionState = stateLock.withLock {
            if let dev = hidDevices.first {
                let name = (IOHIDDeviceGetProperty(dev, kIOHIDProductKey as CFString) as? String) ?? "AiMouse M108L"
                return .connected(name: name, transport: activePeripheral != nil ? "Bluetooth HID + BLE GATT" : "Bluetooth HID")
            }
            if let p = activePeripheral {
                return .connected(name: p.name ?? "AiMouse", transport: "Bluetooth LE GATT")
            }
            return started ? .scanning : .stopped
        }
        updateConnectionState(state)
    }

    private func updateConnectionState(_ newState: ConnectionState) {
        Task { @MainActor [weak self] in
            self?.connectionState = newState
        }
    }

    private func recordPacket(transport: String, data: Data, decoded: String) {
        let entry = PacketLogEntry(
            timestamp: Date(),
            transport: transport,
            hex: AiMouseProtocol.hexString(data.prefix(16)),
            decoded: decoded
        )
        Task { @MainActor [weak self] in
            guard let self else { return }
            self.recentPackets.insert(entry, at: 0)
            if self.recentPackets.count > 25 {
                self.recentPackets.removeLast(self.recentPackets.count - 25)
            }
        }
    }
}

// MARK: - CBCentralManagerDelegate & CBPeripheralDelegate

extension AiMouseHIDEngine: CBCentralManagerDelegate, CBPeripheralDelegate {
    public func centralManagerDidUpdateState(_ central: CBCentralManager) {
        switch central.state {
        case .poweredOn:
            attachConnectedOrScanBLE(central)
        case .unauthorized:
            Log.aiMouse.warning("CoreBluetooth unauthorized — Bluetooth permission missing")
        default:
            break
        }
    }

    public func centralManager(
        _ central: CBCentralManager,
        didDiscover peripheral: CBPeripheral,
        advertisementData: [String: Any],
        rssi RSSI: NSNumber
    ) {
        let name = (peripheral.name ?? advertisementData[CBAdvertisementDataLocalNameKey] as? String ?? "").lowercased()
        let matchesName = AiMouseProtocol.knownProductSubstrings.contains(where: { name.contains($0) })
        if matchesName || activePeripheral == nil {
            central.stopScan()
            activePeripheral = peripheral
            peripheral.delegate = self
            central.connect(peripheral, options: nil)
        }
    }

    public func centralManager(_ central: CBCentralManager, didConnect peripheral: CBPeripheral) {
        Log.aiMouse.info("BLE connected to \(peripheral.name ?? "AI Mouse", privacy: .public)")
        peripheral.discoverServices([
            CBUUID(string: AiMouseProtocol.blePrimaryServiceUUID),
            CBUUID(string: AiMouseProtocol.bleAltServiceUUID),
        ])
        refreshConnectionState()
    }

    public func centralManager(_ central: CBCentralManager, didDisconnectPeripheral peripheral: CBPeripheral, error: Error?) {
        if activePeripheral?.identifier == peripheral.identifier {
            activePeripheral = nil
            bleWriteChar = nil
            bleNotifyChar = nil
            refreshConnectionState()
            if stateLock.withLock({ started }), central.state == .poweredOn {
                attachConnectedOrScanBLE(central)
            }
        }
    }

    public func peripheral(_ peripheral: CBPeripheral, didDiscoverServices error: Error?) {
        guard error == nil, let services = peripheral.services else { return }
        for service in services {
            let uuid = service.uuid.uuidString.uppercased()
            if uuid == AiMouseProtocol.blePrimaryServiceUUID {
                peripheral.discoverCharacteristics([
                    CBUUID(string: AiMouseProtocol.blePrimaryWriteUUID),
                    CBUUID(string: AiMouseProtocol.blePrimaryNotifyUUID),
                ], for: service)
            } else if uuid == AiMouseProtocol.bleAltServiceUUID {
                peripheral.discoverCharacteristics([
                    CBUUID(string: AiMouseProtocol.bleAltWriteUUID),
                    CBUUID(string: AiMouseProtocol.bleAltNotifyUUID),
                ], for: service)
            }
        }
    }

    public func peripheral(_ peripheral: CBPeripheral, didDiscoverCharacteristicsFor service: CBService, error: Error?) {
        guard error == nil, let chars = service.characteristics else { return }
        for char in chars {
            let uuid = char.uuid.uuidString.uppercased()
            if uuid == AiMouseProtocol.blePrimaryWriteUUID || uuid == AiMouseProtocol.bleAltWriteUUID {
                bleWriteChar = char
            } else if uuid == AiMouseProtocol.blePrimaryNotifyUUID || uuid == AiMouseProtocol.bleAltNotifyUUID {
                bleNotifyChar = char
                peripheral.setNotifyValue(true, for: char)
                Log.aiMouse.info("BLE subscribed to AI Mouse notifications (\(uuid, privacy: .public))")
            }
        }
        refreshConnectionState()
    }

    public func peripheral(_ peripheral: CBPeripheral, didUpdateValueFor characteristic: CBCharacteristic, error: Error?) {
        guard error == nil, let data = characteristic.value, !data.isEmpty else { return }
        let streaming = stateLock.withLock { voiceStreamActive }
        guard let event = AiMouseProtocol.parseBLEFrame(data, voiceStreamActive: streaming) else {
            recordPacket(transport: "BLE", data: data, decoded: "Ignored BLE frame")
            return
        }
        dispatchParsedEvent(event, transport: "BLE", rawData: data)
    }
}

private extension NSLock {
    @inline(__always)
    func withLock<T>(_ body: () -> T) -> T {
        lock()
        defer { unlock() }
        return body()
    }
}

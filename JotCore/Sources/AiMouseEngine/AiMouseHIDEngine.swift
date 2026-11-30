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
/// Architecture matched to hardware behavior:
/// 1. `IOHIDManager` matches by VID/PID (`0x248A:0x71AC`) or product name without
///    filtering on `UsagePage 0xFF81`, allocates a 64 KB report buffer, registers
///    input report callback + explicitly schedules the device on the run loop.
/// 2. `CoreBluetooth` reads live Battery % (`180F` / `2A19`) and Firmware Version
///    (`180A` / `2A26`) for `AiMouse M108L`, AND subscribes to MicLink GATT
///    notification characteristics (`A8253F03/04/06` and `A1520003`) for BT 5.2 models.
/// 3. Exposes live hardware identification (`detectedMouse`), Input Monitoring
///    permission checks (`hasInputMonitoringPermission` / `requestInputMonitoringPermission`),
///    and interactive button-test / custom-learn hooks for Onboarding & Settings.
public final class AiMouseHIDEngine: NSObject, ObservableObject, @unchecked Sendable {
    public struct DetectedMouseInfo: Equatable, Sendable {
        public var name: String
        public var manufacturer: String
        public var vendorID: Int
        public var productID: Int
        public var transport: String
        public var batteryPercent: Int?
        public var firmwareVersion: String?

        public var vidPidLabel: String {
            String(format: "VID 0x%04X · PID 0x%04X", vendorID, productID)
        }
    }

    public struct PacketLogEntry: Identifiable, Sendable {
        public let id = UUID()
        public let timestamp: Date
        public let transport: String
        public let hex: String
        public let decoded: String
    }

    public struct ButtonTestEvent: Equatable, Sendable {
        public let button: AiMouseProtocol.PhysicalButton
        public let gesture: AiMouseProtocol.ButtonGesture
        public let rawCode: UInt8
        public let transport: String
        public let timestamp: Date
    }

    public enum ConnectionState: Equatable, Sendable {
        case stopped
        case scanning
        case connected(name: String, transport: String)
        case permissionDenied
    }

    @Published public private(set) var connectionState: ConnectionState = .stopped
    @Published public private(set) var detectedMouse: DetectedMouseInfo?
    @Published public private(set) var recentPackets: [PacketLogEntry] = []
    @Published public private(set) var lastButtonDescription: String = "No button pressed yet"
    @Published public private(set) var lastButtonEvent: ButtonTestEvent?
    @Published public private(set) var inputMonitoringGranted: Bool = AiMouseHIDEngine.hasInputMonitoringPermission
    @Published public private(set) var lastAudioSampleRateHz: Int = 16_000
    @Published public private(set) var audioPacketsReceived: Int = 0

    /// Fired when the mouse triggers a hardware button + gesture (skipped while `interceptForTesting` is true).
    public var onButtonEvent: ((AiMouseProtocol.PhysicalButton, AiMouseProtocol.ButtonGesture, UInt8) -> Void)?

    /// When true (during onboarding button test), button presses update `lastButtonEvent`
    /// and `recentPackets` without starting live dictation sessions.
    public var interceptForTesting: Bool {
        get { stateLock.withLock { _interceptForTesting } }
        set { stateLock.withLock { _interceptForTesting = newValue } }
    }

    public var isConnected: Bool {
        stateLock.withLock { !hidDevices.isEmpty || bleHasVoiceGATT }
    }

    public static var hasInputMonitoringPermission: Bool {
        IOHIDCheckAccess(kIOHIDRequestTypeListenEvent) == kIOHIDAccessTypeGranted
    }

    @discardableResult
    public static func requestInputMonitoringPermission() -> Bool {
        IOHIDRequestAccess(kIOHIDRequestTypeListenEvent)
    }

    // MARK: - Internal state

    private let stateLock = NSLock()
    private var started = false
    private var _interceptForTesting = false
    private var voiceStreamActive = false
    private var adpcmDecoder = ImaAdpcmDecoder()
    private var bleAudioAccumulator = Data()
    private var audioConsumerID: UUID?
    private var audioConsumer: (([Int16], Int) -> Void)?
    private var loggedFirstAudioPacketInSession = false

    // Serial queue pacing outbound HID commands (~50ms apart, matching Telink HOGP firmware timing)
    private let commandQueue = DispatchQueue(label: "com.famousmonsterr.jot-aimouse.hid-cmd", qos: .userInitiated)

    // Event deduplication (80ms)
    private var lastEventButton: AiMouseProtocol.PhysicalButton?
    private var lastEventGesture: AiMouseProtocol.ButtonGesture?
    private var lastEventTime: TimeInterval = 0

    // Custom learned button overrides stored in UserDefaults
    private let defaults = UserDefaults.standard
    private var learningCompletion: ((UInt8) -> Void)?

    // IOHIDManager (dedicated run loop thread)
    private var hidThread: Thread?
    private var hidRunLoop: CFRunLoop?
    private var hidManager: IOHIDManager?
    private var hidDevices: [IOHIDDevice] = []
    private var hidReportBuffers: [UnsafeMutablePointer<UInt8>] = []
    private var permissionPollTimer: DispatchSourceTimer?

    // CoreBluetooth (Battery % + Device Info + optional GATT voice channel)
    private let bleQueue = DispatchQueue(label: "com.famousmonsterr.jot-aimouse.ble")
    private var central: CBCentralManager?
    private var activePeripheral: CBPeripheral?
    private var bleWriteChar: CBCharacteristic?
    private var bleHasVoiceGATT = false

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

        refreshInputMonitoringStatus()
        updateConnectionState(.scanning)
        startHID()
        startBLE()
        startPermissionWatcher()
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

        permissionPollTimer?.cancel()
        permissionPollTimer = nil
        stopHID()
        stopBLE()
        updateConnectionState(.stopped)
        Log.aiMouse.info("AiMouseHIDEngine stopped")
    }

    /// Re-initializes the HID listener (e.g. immediately after Input Monitoring permission is granted).
    public func reconnectHID() {
        refreshInputMonitoringStatus()
        stopHID()
        if stateLock.withLock({ started }) {
            startHID()
        }
    }

    public func refreshInputMonitoringStatus() {
        let granted = Self.hasInputMonitoringPermission
        Task { @MainActor [weak self] in
            self?.inputMonitoringGranted = granted
        }
    }

    private func startPermissionWatcher() {
        permissionPollTimer?.cancel()
        let timer = DispatchSource.makeTimerSource(queue: DispatchQueue.global(qos: .utility))
        timer.schedule(deadline: .now() + 1.5, repeating: 1.5)
        timer.setEventHandler { [weak self] in
            guard let self else { return }
            let granted = Self.hasInputMonitoringPermission
            Task { @MainActor [weak self] in
                guard let self else { return }
                let wasGranted = self.inputMonitoringGranted
                self.inputMonitoringGranted = granted
                if granted && (!wasGranted || self.connectionState == .permissionDenied) {
                    Log.aiMouse.info("Input Monitoring permission granted — reconnecting HID driver")
                    self.reconnectHID()
                }
            }
        }
        timer.resume()
        permissionPollTimer = timer
    }

    // MARK: - Audio consumer & Mouse Microphone control

    public func setAudioConsumer(id: UUID, consumer: @escaping ([Int16], Int) -> Void) {
        stateLock.lock()
        audioConsumerID = id
        audioConsumer = consumer
        adpcmDecoder.reset()
        bleAudioAccumulator.removeAll(keepingCapacity: true)
        loggedFirstAudioPacketInSession = false
        stateLock.unlock()
        Task { @MainActor [weak self] in
            self?.audioPacketsReceived = 0
        }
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
        loggedFirstAudioPacketInSession = false
        stateLock.unlock()

        sendCommand(opcode: AiMouseProtocol.opOpenMic, label: "OpenMic")
        // MicLink spaces HID output reports by ~50ms on Telink HOGP; send OpenLed after OpenMic settles.
        sendCommand(opcode: AiMouseProtocol.opOpenLed, label: "OpenLed")
    }

    public func closeMouseMicrophone() {
        stateLock.lock()
        voiceStreamActive = false
        stateLock.unlock()

        sendCommand(opcode: AiMouseProtocol.opCloseMic, label: "CloseMic")
        sendCommand(opcode: AiMouseProtocol.opCloseLed, label: "CloseLed")
    }

    /// Turns the AiMouse M108L status LED on/off independently (e.g. while recording with Mac mic).
    public func setMouseLED(_ on: Bool) {
        sendCommand(
            opcode: on ? AiMouseProtocol.opOpenLed : AiMouseProtocol.opCloseLed,
            label: on ? "OpenLed" : "CloseLed"
        )
    }

    /// Captures the very next non-zero control command byte from the mouse.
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

    private func sendCommand(opcode: UInt8, label: String) {
        let bleFrame = Data([0x4D, 0x04, opcode, 0x4C])

        // 1. Send over CoreBluetooth GATT if mouse supports MicLink GATT write
        bleQueue.async { [weak self] in
            guard let self, let peripheral = self.activePeripheral, let char = self.bleWriteChar else { return }
            let writeType: CBCharacteristicWriteType = char.properties.contains(.writeWithoutResponse)
                ? .withoutResponse
                : .withResponse
            peripheral.writeValue(bleFrame, for: char, type: writeType)
        }

        // 2. Send over IOHIDDeviceSetReport serialized with a 50ms inter-command gap
        //    (matches MLHIDDevice's 50ms throttle for Telink BLE HOGP devices).
        commandQueue.async { [weak self] in
            guard let self else { return }
            let devices = self.stateLock.withLock { self.hidDevices }
            guard !devices.isEmpty else { return }

            for device in devices {
                let maxOut = (IOHIDDeviceGetProperty(device, kIOHIDMaxOutputReportSizeKey as CFString) as? NSNumber)?.intValue ?? 0
                let transport = ((IOHIDDeviceGetProperty(device, kIOHIDTransportKey as CFString) as? String) ?? "").lowercased()

                // Bluetooth HOGP (AiMouse M108L: MaxOutputReportSize = 33) uses Report 0xA6: [A6 03 4D <op> 4C 00...]
                let isUsbDongle = transport.contains("usb") && maxOut >= 64
                let reportID: UInt8 = isUsbDongle ? 0x0C : 0xA6
                let reportLen = maxOut > 0 ? maxOut : (isUsbDongle ? 64 : 33)
                let report = isUsbDongle
                    ? AiMouseProtocol.hidReport0C(opcode: opcode, reportLength: reportLen)
                    : AiMouseProtocol.hidReportA6(opcode: opcode, reportLength: reportLen)

                var status: IOReturn = kIOReturnError
                report.withUnsafeBytes { raw in
                    guard let ptr = raw.baseAddress?.assumingMemoryBound(to: UInt8.self) else { return }
                    status = IOHIDDeviceSetReport(device, kIOHIDReportTypeOutput, CFIndex(reportID), ptr, report.count)
                    if status != kIOReturnSuccess, report.count > 1 {
                        // macOS HOGP fallback: some stacks strip the leading reportID byte when reportID != 0
                        status = IOHIDDeviceSetReport(device, kIOHIDReportTypeOutput, CFIndex(reportID), ptr + 1, report.count - 1)
                    }
                }
                let hexPreview = AiMouseProtocol.hexString(report.prefix(6))
                self.appendRollingLog(
                    String(format: "[TX %@] id=0x%02X len=%d bytes=[%@] ret=0x%08X", label, reportID, report.count, hexPreview, UInt32(bitPattern: status))
                )
            }
            // 50ms spacing prevents back-to-back BLE HOGP report collisions
            Thread.sleep(forTimeInterval: 0.05)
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

        // Match ALL HID devices and filter by VID/PID or product name in callback.
        // AiMouse M108L exposes PrimaryUsagePage=1/Usage=2 while carrying 0xA6/0xA5 inside 0xFF81.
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
        IOHIDManagerScheduleWithRunLoop(manager, rl, CFRunLoopMode.commonModes.rawValue)

        let openResult = IOHIDManagerOpen(manager, IOOptionBits(kIOHIDOptionsTypeNone))
        if openResult == kIOReturnNotPermitted {
            Log.aiMouse.warning("IOHIDManagerOpen returned kIOReturnNotPermitted — Input Monitoring permission needed")
            updateConnectionState(.permissionDenied)
        } else if openResult != kIOReturnSuccess {
            Log.aiMouse.warning("IOHIDManagerOpen status: \(openResult)")
        }

        // Also inspect already-attached devices immediately so `detectedMouse` populates even before permission is granted.
        if let existing = IOHIDManagerCopyDevices(manager) as? Set<IOHIDDevice> {
            for dev in existing {
                handleHIDDeviceMatched(dev)
            }
        }

        CFRunLoopRun()
    }

    private func isTargetAiMouse(_ device: IOHIDDevice) -> (matched: Bool, name: String, manufacturer: String, vid: Int, pid: Int, transport: String) {
        let vid = (IOHIDDeviceGetProperty(device, kIOHIDVendorIDKey as CFString) as? NSNumber)?.intValue ?? 0
        let pid = (IOHIDDeviceGetProperty(device, kIOHIDProductIDKey as CFString) as? NSNumber)?.intValue ?? 0
        let product = (IOHIDDeviceGetProperty(device, kIOHIDProductKey as CFString) as? String) ?? ""
        let manufacturer = (IOHIDDeviceGetProperty(device, kIOHIDManufacturerKey as CFString) as? String) ?? ""
        let transport = (IOHIDDeviceGetProperty(device, kIOHIDTransportKey as CFString) as? String) ?? "Bluetooth HID"
        let combined = "\(manufacturer) \(product)".lowercased()

        if vid == AiMouseProtocol.telinkVendorID && pid == AiMouseProtocol.m108LProductID {
            return (true, product.isEmpty ? "AiMouse M108L" : product, manufacturer.isEmpty ? "Miclink" : manufacturer, vid, pid, transport)
        }
        if AiMouseProtocol.knownProductSubstrings.contains(where: { combined.contains($0) }) {
            return (true, product.isEmpty ? "AI Mouse" : product, manufacturer.isEmpty ? "Miclink" : manufacturer, vid, pid, transport)
        }
        let maxIn = (IOHIDDeviceGetProperty(device, kIOHIDMaxInputReportSizeKey as CFString) as? NSNumber)?.intValue ?? 0
        if AiMouseProtocol.knownVendorIDs.contains(vid) && maxIn >= 32 {
            return (true, product.isEmpty ? String(format: "AI Mouse (%04X:%04X)", vid, pid) : product, manufacturer.isEmpty ? "Telink / Miclink" : manufacturer, vid, pid, transport)
        }
        return (false, product, manufacturer, vid, pid, transport)
    }

    private func handleHIDDeviceMatched(_ device: IOHIDDevice) {
        let info = isTargetAiMouse(device)
        guard info.matched else { return }

        // Publish mouse identification IMMEDIATELY — even if Input Monitoring isn't granted yet!
        Task { @MainActor [weak self] in
            guard let self else { return }
            let existingBattery = self.detectedMouse?.batteryPercent
            let existingFW = self.detectedMouse?.firmwareVersion
            self.detectedMouse = DetectedMouseInfo(
                name: info.name,
                manufacturer: info.manufacturer,
                vendorID: info.vid,
                productID: info.pid,
                transport: info.transport,
                batteryPercent: existingBattery,
                firmwareVersion: existingFW
            )
        }

        let alreadyTracked = stateLock.withLock { hidDevices.contains(where: { $0 === device }) }
        guard !alreadyTracked else { return }

        let ret = IOHIDDeviceOpen(device, IOOptionBits(kIOHIDOptionsTypeNone))
        if ret == kIOReturnNotPermitted {
            Log.aiMouse.warning("IOHIDDeviceOpen denied for \(info.name, privacy: .public) — grant Input Monitoring in System Settings")
            updateConnectionState(.permissionDenied)
            return
        }

        // Match MLHIDDevice's 64 KB buffer + explicit device run-loop scheduling.
        let bufSize = 65_535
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

        if let rl = hidRunLoop {
            IOHIDDeviceScheduleWithRunLoop(device, rl, CFRunLoopMode.commonModes.rawValue)
        }

        Log.aiMouse.info("HID connected: \(info.name, privacy: .public) (VID=0x\(String(info.vid, radix: 16), privacy: .public) PID=0x\(String(info.pid, radix: 16), privacy: .public))")
        updateConnectionState(.connected(name: info.name, transport: info.transport))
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
        // Ignore high-frequency standard pointer movement (Report ID 0x03)
        if reportID == 0x03 { return }
        // Ignore empty/release keyboard reports (0x01 all-zero)
        if reportID == 0x01 { return }

        guard let event = AiMouseProtocol.parseHIDReport(reportID: reportID, data: data) else {
            // Surface any non-pointer non-zero report in Live Monitor so users can see Consumer/custom buttons too
            if reportID != 0xA5 {
                let hasNonZeroPayload = data.dropFirst().contains(where: { $0 != 0 })
                if hasNonZeroPayload {
                    recordPacket(transport: "HID 0x\(String(format: "%02X", reportID))", data: data, decoded: "Raw report")
                }
            }
            return
        }
        dispatchParsedEvent(event, transport: "HID 0x\(String(format: "%02X", reportID))", rawData: data)
    }

    // MARK: - CoreBluetooth transport (Battery % + Device Info + optional MicLink GATT)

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
            self.stateLock.withLock { self.bleHasVoiceGATT = false }
            self.central = nil
        }
    }

    private func attachConnectedOrScanBLE(_ central: CBCentralManager) {
        let voiceServices = [
            CBUUID(string: AiMouseProtocol.blePrimaryServiceUUID),
            CBUUID(string: AiMouseProtocol.bleAltServiceUUID),
        ]
        // Also check standard Battery (180F) & Device Info (180A) so HOGP mice like AiMouse M108L
        // report live Battery % and Firmware Version!
        let infoServices = [
            CBUUID(string: "180F"),
            CBUUID(string: "180A"),
        ]

        let voiceConnected = central.retrieveConnectedPeripherals(withServices: voiceServices)
        let infoConnected = central.retrieveConnectedPeripherals(withServices: infoServices)
        let allCandidates = voiceConnected + infoConnected

        if let peripheral = allCandidates.first(where: { p in
            let name = (p.name ?? "").lowercased()
            return AiMouseProtocol.knownProductSubstrings.contains(where: { name.contains($0) })
        }) ?? voiceConnected.first {
            Log.aiMouse.info("BLE found connected AI Mouse: \(peripheral.name ?? "AiMouse", privacy: .public)")
            activePeripheral = peripheral
            peripheral.delegate = self
            central.connect(peripheral, options: nil)
            return
        }

        // Fallback scan for MicLink GATT peripherals
        central.scanForPeripherals(withServices: voiceServices, options: [
            CBCentralManagerScanOptionAllowDuplicatesKey: false,
        ])
    }

    // MARK: - Unified event & audio dispatch

    private func dispatchParsedEvent(_ event: AiMouseProtocol.ParsedEvent, transport: String, rawData: Data) {
        switch event {
        case .audioADPCM(let frame):
            handleIncomingADPCM(frame, isBLE: transport.hasPrefix("BLE"), rawData: rawData)

        case .button(let button, let gesture, let rawCode):
            if checkLearningHook(rawCode: rawCode) { return }
            let mappedButton = overrideButtonIfCustom(rawCode: rawCode, fallback: button)
            recordPacket(
                transport: transport,
                data: rawData,
                decoded: "\(mappedButton.displayName) · \(gesture.displayName) (0x\(String(format: "%02X", rawCode)))"
            )
            emitDeduplicated(button: mappedButton, gesture: gesture, rawCode: rawCode, transport: transport)

        case .unknownControl(let rawCode):
            if checkLearningHook(rawCode: rawCode) { return }
            if let customDown = customPrimaryDownCode, rawCode == customDown {
                recordPacket(transport: transport, data: rawData, decoded: "Custom Voice · Click (0x\(String(format: "%02X", rawCode)))")
                emitDeduplicated(button: .voicePrimary, gesture: .shortClick, rawCode: rawCode, transport: transport)
            } else if let customUp = customPrimaryUpCode, rawCode == customUp {
                recordPacket(transport: transport, data: rawData, decoded: "Custom Voice · Release (0x\(String(format: "%02X", rawCode)))")
                emitDeduplicated(button: .voicePrimary, gesture: .longPressUp, rawCode: rawCode, transport: transport)
            } else {
                recordPacket(transport: transport, data: rawData, decoded: "Control 0x\(String(format: "%02X", rawCode))")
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

    private func overrideButtonIfCustom(rawCode: UInt8, fallback: AiMouseProtocol.PhysicalButton) -> AiMouseProtocol.PhysicalButton {
        if let customDown = customPrimaryDownCode, rawCode == customDown {
            return .voicePrimary
        }
        if let customUp = customPrimaryUpCode, rawCode == customUp {
            return .voicePrimary
        }
        return fallback
    }

    private func emitDeduplicated(
        button: AiMouseProtocol.PhysicalButton,
        gesture: AiMouseProtocol.ButtonGesture,
        rawCode: UInt8,
        transport: String
    ) {
        let now = ProcessInfo.processInfo.systemUptime
        let (duplicate, testing): (Bool, Bool) = stateLock.withLock {
            if lastEventButton == button && lastEventGesture == gesture && (now - lastEventTime) < 0.08 {
                return (true, _interceptForTesting)
            }
            lastEventButton = button
            lastEventGesture = gesture
            lastEventTime = now
            return (false, _interceptForTesting)
        }
        guard !duplicate else { return }

        let desc = "\(button.displayName) · \(gesture.displayName) (0x\(String(format: "%02X", rawCode)))"
        let ev = ButtonTestEvent(button: button, gesture: gesture, rawCode: rawCode, transport: transport, timestamp: Date())
        appendRollingLog("[\(transport)] \(desc)")
        Task { @MainActor [weak self] in
            self?.lastButtonDescription = desc
            self?.lastButtonEvent = ev
        }
        if !testing {
            onButtonEvent?(button, gesture, rawCode)
        }
    }

    private func appendRollingLog(_ line: String) {
        let url = FileLayout.appSupportRoot.appendingPathComponent("aimouse.log")
        let entry = "\(ISO8601DateFormatter().string(from: Date())) \(line)\n"
        guard let data = entry.data(using: .utf8) else { return }
        try? FileManager.default.createDirectory(at: FileLayout.appSupportRoot, withIntermediateDirectories: true)
        if let fh = try? FileHandle(forWritingTo: url) {
            defer { try? fh.close() }
            _ = try? fh.seekToEnd()
            try? fh.write(contentsOf: data)
        } else {
            try? data.write(to: url)
        }
    }

    private func handleIncomingADPCM(_ frame: AiMouseProtocol.AudioFrame, isBLE: Bool, rawData: Data) {
        let (samples, consumer, firstPacket): ([Int16], (([Int16], Int) -> Void)?, Bool) = stateLock.withLock {
            guard let consumer = audioConsumer else { return ([], nil, false) }
            let isFirst = !loggedFirstAudioPacketInSession
            if isFirst {
                loggedFirstAudioPacketInSession = true
            }
            if isBLE {
                bleAudioAccumulator.append(frame.payload)
                guard bleAudioAccumulator.count >= 100 else { return ([], nil, isFirst) }
                let block = bleAudioAccumulator.prefix(100)
                bleAudioAccumulator.removeFirst(100)
                return (adpcmDecoder.decode(Data(block), highNibbleFirst: false), consumer, isFirst)
            } else {
                if let pred = frame.initialPredictor, let idx = frame.initialStepIndex {
                    adpcmDecoder.reset(predictor: pred, stepIndex: idx)
                }
                return (adpcmDecoder.decode(frame.payload, highNibbleFirst: frame.highNibbleFirst), consumer, isFirst)
            }
        }

        if firstPacket {
            let hdrHex = AiMouseProtocol.hexString(rawData.prefix(12))
            let info = "Audio stream active: \(frame.sampleRateHz)Hz, payload=\(frame.payload.count)B, pred=\(frame.initialPredictor ?? 0), idx=\(frame.initialStepIndex ?? 0), hdr=[\(hdrHex)]"
            Log.aiMouse.info("\(info, privacy: .public)")
            appendRollingLog("[RX 0xA5] \(info)")
            recordPacket(transport: isBLE ? "BLE Audio" : "HID 0xA5", data: rawData, decoded: "Mouse Mic \(frame.sampleRateHz / 1000) kHz (\(frame.payload.count)B ADPCM)")
        }

        if !samples.isEmpty, let consumer {
            consumer(samples, frame.sampleRateHz)
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.audioPacketsReceived += 1
                self.lastAudioSampleRateHz = frame.sampleRateHz
            }
        }
    }

    // MARK: - UI state publishing

    private func refreshConnectionState() {
        let state: ConnectionState = stateLock.withLock {
            if let dev = hidDevices.first {
                let name = (IOHIDDeviceGetProperty(dev, kIOHIDProductKey as CFString) as? String) ?? "AiMouse M108L"
                let transport = (IOHIDDeviceGetProperty(dev, kIOHIDTransportKey as CFString) as? String) ?? "Bluetooth HID"
                return .connected(name: name, transport: bleHasVoiceGATT ? "\(transport) + BLE GATT" : transport)
            }
            if bleHasVoiceGATT, let p = activePeripheral {
                return .connected(name: p.name ?? "AiMouse", transport: "Bluetooth LE GATT")
            }
            if !Self.hasInputMonitoringPermission {
                return .permissionDenied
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
            CBUUID(string: "180F"),
            CBUUID(string: "180A"),
        ])
    }

    public func centralManager(_ central: CBCentralManager, didDisconnectPeripheral peripheral: CBPeripheral, error: Error?) {
        if activePeripheral?.identifier == peripheral.identifier {
            activePeripheral = nil
            bleWriteChar = nil
            stateLock.withLock { bleHasVoiceGATT = false }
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
                peripheral.discoverCharacteristics(nil, for: service)
            } else if uuid == AiMouseProtocol.bleAltServiceUUID {
                peripheral.discoverCharacteristics(nil, for: service)
            } else if uuid == "180F" {
                peripheral.discoverCharacteristics([CBUUID(string: "2A19")], for: service)
            } else if uuid == "180A" {
                peripheral.discoverCharacteristics([CBUUID(string: "2A26"), CBUUID(string: "2A29")], for: service)
            }
        }
    }

    public func peripheral(_ peripheral: CBPeripheral, didDiscoverCharacteristicsFor service: CBService, error: Error?) {
        guard error == nil, let chars = service.characteristics else { return }
        for char in chars {
            let uuid = char.uuid.uuidString.uppercased()
            if uuid == "2A19" {
                peripheral.readValue(for: char)
                if char.properties.contains(.notify) {
                    peripheral.setNotifyValue(true, for: char)
                }
            } else if uuid == "2A26" || uuid == "2A29" {
                peripheral.readValue(for: char)
            } else if uuid == AiMouseProtocol.blePrimaryWriteUUID || uuid == AiMouseProtocol.bleAltWriteUUID {
                bleWriteChar = char
            } else if uuid == AiMouseProtocol.blePrimaryNotifyUUID
                        || uuid == "A8253F04-0C51-4000-B84F-1500068FB5A3"
                        || uuid == "A8253F06-0C51-4000-B84F-1500068FB5A3"
                        || uuid == AiMouseProtocol.bleAltNotifyUUID {
                stateLock.withLock { bleHasVoiceGATT = true }
                peripheral.setNotifyValue(true, for: char)
                Log.aiMouse.info("BLE subscribed to AI Mouse notifications (\(uuid, privacy: .public))")
            }
        }
        refreshConnectionState()
    }

    public func peripheral(_ peripheral: CBPeripheral, didUpdateValueFor characteristic: CBCharacteristic, error: Error?) {
        guard error == nil, let data = characteristic.value, !data.isEmpty else { return }
        let uuid = characteristic.uuid.uuidString.uppercased()
        if uuid == "2A19" {
            let pct = Int(data[0])
            Task { @MainActor [weak self] in
                guard let self else { return }
                if var info = self.detectedMouse {
                    info.batteryPercent = pct
                    self.detectedMouse = info
                } else {
                    self.detectedMouse = DetectedMouseInfo(
                        name: peripheral.name ?? "AiMouse M108L",
                        manufacturer: "Miclink",
                        vendorID: AiMouseProtocol.telinkVendorID,
                        productID: AiMouseProtocol.m108LProductID,
                        transport: "Bluetooth Low Energy",
                        batteryPercent: pct,
                        firmwareVersion: nil
                    )
                }
            }
            return
        }
        if uuid == "2A26", let fw = String(data: data, encoding: .utf8)?.trimmingCharacters(in: .controlCharacters) {
            Task { @MainActor [weak self] in
                self?.detectedMouse?.firmwareVersion = fw
            }
            return
        }
        if uuid == "2A29", let mfg = String(data: data, encoding: .utf8)?.trimmingCharacters(in: .controlCharacters) {
            Task { @MainActor [weak self] in
                if !mfg.isEmpty { self?.detectedMouse?.manufacturer = mfg }
            }
            return
        }

        let streaming = stateLock.withLock { voiceStreamActive }
        guard let event = AiMouseProtocol.parseBLEFrame(data, voiceStreamActive: streaming) else {
            recordPacket(transport: "BLE", data: data, decoded: "BLE control")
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

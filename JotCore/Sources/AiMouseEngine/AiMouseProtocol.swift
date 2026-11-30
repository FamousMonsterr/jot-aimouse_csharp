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

import Foundation

/// Pure hardware protocol definitions & packet parser for VenFish / MicLink /
/// Telink-based Bluetooth & 2.4 GHz AI voice mice (including `AiMouse M108L`).
///
/// Verified hardware gesture model:
/// Each physical button on `AiMouse M108L` emits four distinct hardware-debounced
/// `0xA6` (HID) / `4D .. 4C` (BLE) command bytes:
///   - `shortClick`     (event 1): quick press & release
///   - `doubleClick`    (event 2): quick double tap
///   - `longPressDown`  (event 3): press held past firmware threshold (~300ms)
///   - `longPressUp`    (event 4): release after a long press
public enum AiMouseProtocol {
    // MARK: - Known hardware identifiers

    /// Telink Semiconductor VID used by MicLink / VenFish AiMouse M108L & siblings.
    public static let telinkVendorID: Int = 0x248A
    /// Exact ProductID for `AiMouse M108L`.
    public static let m108LProductID: Int = 0x71AC

    /// Known vendor IDs across MicLink / VenFish / Telink / Beken AI voice mice.
    public static let knownVendorIDs: Set<Int> = [
        0x248A, // Telink (AiMouse M108L, M500, M600, VenFish BLE)
        0x3554, // Compx / 2.4G AI mouse receivers
        0x1D57, // Xenta / generic 2.4G voice dongles
        0x25A7, // Areson / MicLink OEM receivers
        0x1EA7, // SHARKOON / Telink OEM
    ]

    /// Product-name substrings recognized automatically during HID/BLE discovery.
    public static let knownProductSubstrings: [String] = [
        "aimouse",
        "miclink",
        "venfish",
        "m108",
        "m208",
        "m500",
        "m600",
        "voice mouse",
        "ai mouse",
    ]

    // MARK: - BLE GATT UUIDs

    /// Primary MicLink / VenFish BLE GATT service.
    public static let blePrimaryServiceUUID = "A8253F01-0C51-4000-B84F-1500068FB5A3"
    public static let blePrimaryWriteUUID   = "A8253F02-0C51-4000-B84F-1500068FB5A3"
    public static let blePrimaryNotifyUUID  = "A8253F03-0C51-4000-B84F-1500068FB5A3"

    /// Bluetooth 5.2 MicLink / VenFish BLE GATT service variant.
    public static let bleAltServiceUUID     = "A1520001-5A21-4F05-BC7D-AF01F617B664"
    public static let bleAltWriteUUID       = "A1520002-5A21-4F05-BC7D-AF01F617B664"
    public static let bleAltNotifyUUID      = "A1520003-5A21-4F05-BC7D-AF01F617B664"

    // MARK: - Outbound commands (Host → Mouse)

    /// Command opcodes shared across Bluetooth HID (`0xA6`), 2.4 GHz USB HID (`0x0C`/`0x0D`), and BLE GATT.
    public static let opOpenMic:  UInt8 = 0x62
    public static let opCloseMic: UInt8 = 0x63
    public static let opOpenLed:  UInt8 = 0x64
    public static let opCloseLed: UInt8 = 0x65

    /// 4-byte BLE GATT command frames (`4D 04 <op> 4C`).
    public static let cmdOpenMic  = Data([0x4D, 0x04, opOpenMic,  0x4C])
    public static let cmdCloseMic = Data([0x4D, 0x04, opCloseMic, 0x4C])
    public static let cmdOpenLed  = Data([0x4D, 0x04, opOpenLed,  0x4C])
    public static let cmdCloseLed = Data([0x4D, 0x04, opCloseLed, 0x4C])

    /// Builds a Bluetooth HOGP `0xA6` HID Output Report (`AiMouse M108L` / Telink `chipPlan=6`):
    /// `[0xA6, 0x03, 0x4D, <op>, 0x4C, 0x00, ...]` padded to `reportLength` (33 bytes on M108L).
    public static func hidReportA6(opcode: UInt8, reportLength: Int = 33) -> Data {
        let len = max(reportLength, 5)
        var buf = Data(repeating: 0, count: len)
        buf[0] = 0xA6
        buf[1] = 0x03
        buf[2] = 0x4D
        buf[3] = opcode
        buf[4] = 0x4C
        return buf
    }

    /// Builds a 2.4 GHz USB dongle `0x0C` HID Output Report (`[0x0C, 0x4D, 0x04, <op>, 0x4C, 0...]`).
    public static func hidReport0C(opcode: UInt8, reportLength: Int = 64) -> Data {
        let len = max(reportLength, 5)
        var buf = Data(repeating: 0, count: len)
        buf[0] = 0x0C
        buf[1] = 0x4D
        buf[2] = 0x04
        buf[3] = opcode
        buf[4] = 0x4C
        return buf
    }

    /// Backwards-compatible helper accepting a 4-byte `4D 04 <op> 4C` command.
    public static func hidReportA6(command: Data, reportLength: Int = 33) -> Data {
        let opcode = command.count >= 3 ? command[command.startIndex + 2] : 0
        return hidReportA6(opcode: opcode, reportLength: reportLength)
    }

    // MARK: - Physical buttons & hardware gestures

    public enum PhysicalButton: String, CaseIterable, Equatable, Sendable, Identifiable {
        /// Key 1 (`keyType = 3`): Primary Voice / Dictation button.
        case voicePrimary
        /// Key 2 (`keyType = 4`): Secondary Voice / Translate / Search button.
        case voiceSecondary
        /// Key 3 (`keyType = 5`): Dedicated AI / Smart button.
        case aiButton
        /// Key 4 (`keyType = 6`): Side / Extra button 1.
        case sideButton1
        /// Key 5 (`keyType = 7`): Side / Extra button 2.
        case sideButton2
        /// Explicit hardware cancel button.
        case cancel

        public var id: String { rawValue }

        public var displayName: String {
            switch self {
            case .voicePrimary: return "Voice Button (Key 1)"
            case .voiceSecondary: return "Translate / Search Button (Key 2)"
            case .aiButton: return "AI Button (Key 3)"
            case .sideButton1: return "Side Button 1 (Key 4)"
            case .sideButton2: return "Side Button 2 (Key 5)"
            case .cancel: return "Cancel Button"
            }
        }
    }

    public enum ButtonGesture: String, Equatable, Sendable {
        /// Firmware event 1: quick single click (no separate release byte).
        case shortClick
        /// Firmware event 2: quick double click.
        case doubleClick
        /// Firmware event 3: button held down (push-to-talk start).
        case longPressDown
        /// Firmware event 4: button released after hold (push-to-talk stop).
        case longPressUp

        public var displayName: String {
            switch self {
            case .shortClick: return "Short Click"
            case .doubleClick: return "Double Click"
            case .longPressDown: return "Hold Start"
            case .longPressUp: return "Hold Release"
            }
        }
    }

    public struct AudioFrame: Equatable, Sendable {
        public let payload: Data
        /// Per-packet IMA ADPCM initial predictor carried in HID Report `0xA5` bytes `[5..6]`.
        public let initialPredictor: Int32?
        /// Per-packet IMA ADPCM initial step index carried in HID Report `0xA5` byte `[4]`.
        public let initialStepIndex: Int32?
        /// `true` for Bluetooth HID Report `0xA5` (high nibble first), `false` for 2.4 GHz / BLE GATT.
        public let highNibbleFirst: Bool
        /// Audio sample rate in Hz (`16_000` when Report `0xA5` byte `[3]` bit 7 is 1, `8_000` when 0).
        public let sampleRateHz: Int

        public init(
            payload: Data,
            initialPredictor: Int32? = nil,
            initialStepIndex: Int32? = nil,
            highNibbleFirst: Bool = false,
            sampleRateHz: Int = 16_000
        ) {
            self.payload = payload
            self.initialPredictor = initialPredictor
            self.initialStepIndex = initialStepIndex
            self.highNibbleFirst = highNibbleFirst
            self.sampleRateHz = sampleRateHz
        }
    }

    public enum ParsedEvent: Equatable, Sendable {
        case button(PhysicalButton, gesture: ButtonGesture, rawCode: UInt8)
        case audioADPCM(AudioFrame)
        case unknownControl(rawCode: UInt8)
    }

    /// Parses an incoming macOS `IOHIDDevice` input report (`reportID` + full `report` bytes).
    public static func parseHIDReport(reportID: UInt8, data: Data) -> ParsedEvent? {
        guard !data.isEmpty else { return nil }

        let bytes: [UInt8]
        if data[data.startIndex] == reportID {
            bytes = Array(data)
        } else {
            bytes = [reportID] + Array(data)
        }

        // 1. Report 0xA5: Bluetooth HID / USB Audio stream
        // Header layout (7 bytes, verified live on AiMouse M108L / Telink HOGP):
        //   [0] = 0xA5 (reportID)
        //   [3] bit 7 = sample rate flag (1 → 16 kHz, 0 → 8 kHz)
        //   [4] = per-packet ADPCM stepIndex (0...88)
        //   [5..6] = big-endian Int16 initial ADPCM predictor
        //   [7...] = 57-byte (0x39) or 114-byte (0x72) IMA ADPCM payload, HIGH nibble first
        if reportID == 0xA5 {
            guard bytes.count > 7 else { return nil }
            let sampleRateHz = ((bytes[3] >> 7) & 1) == 1 ? 16_000 : 8_000
            let stepIndex = Int32(bytes[4])
            let predictor = Int32(Int16(bitPattern: (UInt16(bytes[5]) << 8) | UInt16(bytes[6])))

            var payload = Data(bytes[7...])
            // macOS IOHID sometimes zero-pads a 64-byte (57B payload) report to MaxInputReportSize (121B).
            if payload.count >= 114 {
                let tailStart = payload.index(payload.startIndex, offsetBy: 57)
                if payload[tailStart...].allSatisfy({ $0 == 0 }) {
                    payload = Data(payload.prefix(57))
                }
            }
            guard !payload.isEmpty else { return nil }
            return .audioADPCM(AudioFrame(
                payload: payload,
                initialPredictor: predictor,
                initialStepIndex: stepIndex,
                highNibbleFirst: true,
                sampleRateHz: sampleRateHz
            ))
        }

        // 2. Report 0x0D 0x5A 0x3F 0x02: 2.4GHz USB dongle ADPCM audio (6-byte header + 50B ADPCM)
        if bytes.count >= 10, bytes[0] == 0x0D, bytes[1] == 0x5A, bytes[2] == 0x3F, bytes[3] == 0x02 {
            let payload = Data(bytes[6...min(bytes.count - 1, 55)])
            return payload.isEmpty ? nil : .audioADPCM(AudioFrame(payload: payload, highNibbleFirst: false, sampleRateHz: 16_000))
        }

        // 3. Report 0xA6: AiMouse M108L Bluetooth HID / USB control & button events (`bytes[3]` = cmd)
        if reportID == 0xA6 {
            guard bytes.count >= 4 else { return nil }
            return classifyControlCommand(bytes[3])
        }

        // 4. 2.4GHz dongle wrapped `4D <len> <cmd> ... 4C` frames inside 0x0C / 0x1C / 0x0D reports
        if let start = bytes.firstIndex(of: 0x4D), start + 2 < bytes.count {
            let tail = Array(bytes[start...])
            if let end = tail.firstIndex(of: 0x4C), end >= 2 {
                let frame = Data(tail[0...end])
                return parseBLEFrame(frame, voiceStreamActive: false)
            }
        }

        return nil
    }

    /// Parses an incoming CoreBluetooth GATT notification from `A8253F03` or `A1520003`.
    public static func parseBLEFrame(_ data: Data, voiceStreamActive: Bool) -> ParsedEvent? {
        guard !data.isEmpty else { return nil }
        let bytes = Array(data)

        if bytes.count >= 4, bytes.first == 0x4D, bytes.last == 0x4C {
            return classifyControlCommand(bytes[2])
        }
        if bytes.count == 3, bytes.first == 0x4D, bytes.last == 0x4C {
            return classifyControlCommand(bytes[1])
        }
        if voiceStreamActive {
            return .audioADPCM(AudioFrame(payload: data, highNibbleFirst: false, sampleRateHz: 16_000))
        }
        return nil
    }

    /// Exact verified command-byte → (PhysicalButton, ButtonGesture) mapping for MicLink /
    /// VenFish / AiMouse M108L (HID `0xA6` byte[3] and BLE `4D .. <cmd> .. 4C`).
    public static func classifyControlCommand(_ cmd: UInt8) -> ParsedEvent? {
        switch cmd {
        // MARK: Key 1 — Primary Voice Button (MicLink keyType = 3)
        // NOTE: 0x62 (OpenMic ACK) and 0x63 (CloseMic ACK) are echoed back by AiMouse M108L
        // when the host opens/closes the mouse microphone — they MUST be ignored as ACKs below!
        case 0x33, 0xB0:
            return .button(.voicePrimary, gesture: .shortClick, rawCode: cmd)
        case 0x40:
            return .button(.voicePrimary, gesture: .doubleClick, rawCode: cmd)
        case 0x37, 0xB2, 0x5A, 0x9C:
            return .button(.voicePrimary, gesture: .longPressDown, rawCode: cmd)
        case 0x38, 0xB3, 0x9D, 0x93, 0x9A:
            return .button(.voicePrimary, gesture: .longPressUp, rawCode: cmd)

        // MARK: Key 2 — Translate / Search Button (MicLink keyType = 4)
        case 0x35, 0xB8:
            return .button(.voiceSecondary, gesture: .shortClick, rawCode: cmd)
        case 0x41:
            return .button(.voiceSecondary, gesture: .doubleClick, rawCode: cmd)
        case 0x31, 0xBA:
            return .button(.voiceSecondary, gesture: .longPressDown, rawCode: cmd)
        case 0x32, 0xBB:
            return .button(.voiceSecondary, gesture: .longPressUp, rawCode: cmd)

        // MARK: Key 3 — AI / Smart Button (MicLink keyType = 5)
        case 0x42, 0xB4, 0x8E, 0x90, 0x9F, 0xAA, 0xAC, 0xC0:
            return .button(.aiButton, gesture: .shortClick, rawCode: cmd)
        case 0x43, 0x8F, 0xAB, 0xAF, 0xC3:
            return .button(.aiButton, gesture: .doubleClick, rawCode: cmd)
        case 0x44, 0xB6:
            return .button(.aiButton, gesture: .longPressDown, rawCode: cmd)
        case 0x45, 0xB7:
            return .button(.aiButton, gesture: .longPressUp, rawCode: cmd)

        // MARK: Key 4 — Side Button 1 (MicLink keyType = 6)
        case 0x46:
            return .button(.sideButton1, gesture: .shortClick, rawCode: cmd)
        case 0x47:
            return .button(.sideButton1, gesture: .doubleClick, rawCode: cmd)
        case 0x48:
            return .button(.sideButton1, gesture: .longPressDown, rawCode: cmd)
        case 0x49:
            return .button(.sideButton1, gesture: .longPressUp, rawCode: cmd)

        // MARK: Key 5 — Side Button 2 (MicLink keyType = 7)
        case 0x50, 0xA2:
            return .button(.sideButton2, gesture: .shortClick, rawCode: cmd)
        case 0x51:
            return .button(.sideButton2, gesture: .doubleClick, rawCode: cmd)
        case 0x52:
            return .button(.sideButton2, gesture: .longPressDown, rawCode: cmd)
        case 0x53, 0xA3:
            return .button(.sideButton2, gesture: .longPressUp, rawCode: cmd)

        // MARK: Explicit Cancel
        case 0x9B:
            return .button(.cancel, gesture: .shortClick, rawCode: cmd)

        // Keepalive / OpenMic(0x62) / CloseMic(0x63) / LED(0x64,0x65) / battery / DPI ack packets — ignore silently
        case 0x00, 0x10, 0x62, 0x63, 0x64, 0x65, 0x68, 0x69, 0x6A, 0x6B, 0x6C, 0x6D, 0x6E, 0x70, 0x80, 0x81, 0x82:
            return nil

        default:
            return .unknownControl(rawCode: cmd)
        }
    }

    /// Formats bytes as uppercase hex pairs for live diagnostics in Settings → AI Mouse.
    public static func hexString(_ data: Data) -> String {
        data.map { String(format: "%02X", $0) }.joined(separator: " ")
    }
}

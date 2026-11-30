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

    /// Primary MicLink / VenFish BLE GATT service (AiMouse M108L).
    public static let blePrimaryServiceUUID = "A8253F01-0C51-4000-B84F-1500068FB5A3"
    public static let blePrimaryWriteUUID   = "A8253F02-0C51-4000-B84F-1500068FB5A3"
    public static let blePrimaryNotifyUUID  = "A8253F03-0C51-4000-B84F-1500068FB5A3"

    /// Bluetooth 5.2 MicLink / VenFish BLE GATT service variant.
    public static let bleAltServiceUUID     = "A1520001-5A21-4F05-BC7D-AF01F617B664"
    public static let bleAltWriteUUID       = "A1520002-5A21-4F05-BC7D-AF01F617B664"
    public static let bleAltNotifyUUID      = "A1520003-5A21-4F05-BC7D-AF01F617B664"

    // MARK: - Outbound commands (Host → Mouse)

    public static let cmdOpenMic  = Data([0x4D, 0x04, 0x62, 0x4C])
    public static let cmdCloseMic = Data([0x4D, 0x04, 0x63, 0x4C])
    public static let cmdOpenLed  = Data([0x4D, 0x04, 0x64, 0x4C])
    public static let cmdCloseLed = Data([0x4D, 0x04, 0x65, 0x4C])

    /// Builds a 32-byte HID Report `0xA6` output buffer wrapping a 4-byte `4D .. 4C` command.
    public static func hidReportA6(command: Data) -> Data {
        var buf = Data(repeating: 0, count: 32)
        buf[0] = 0xA6
        for (idx, b) in command.prefix(31).enumerated() {
            buf[1 + idx] = b
        }
        return buf
    }

    // MARK: - Parsed events

    public enum ButtonRole: String, Equatable, Sendable {
        /// Primary voice dictation button (Voice Typing / Speech-to-Text).
        case voicePrimary
        /// Secondary voice button (Voice Translate / Voice Search on 2-voice-key mice).
        case voiceSecondary
        /// Auxiliary AI / Smart / Screenshot / Custom button.
        case aiAuxiliary
        /// Hardware cancel key.
        case cancel
    }

    public enum ParsedEvent: Equatable, Sendable {
        case buttonDown(role: ButtonRole, rawCode: UInt8)
        case buttonUp(role: ButtonRole, rawCode: UInt8)
        case audioADPCM(Data)
        case unknownControl(rawCode: UInt8)
    }

    /// Parses an incoming macOS `IOHIDDevice` input report (`reportID` + full `report` bytes).
    ///
    /// Supports:
    /// - Report `0xA5`: IMA ADPCM audio stream (strips 7-byte vendor header).
    /// - Report `0xA6`: Bluetooth HID & USB control/button report (`bytes[3]` = command byte).
    /// - Report `0x0D` (`0D 5A 3F 02 ...`): 2.4 GHz dongle ADPCM audio (strips 6-byte header).
    /// - Report `0x0C` / `0x1C` / `0x0D` (`0C 4D ...`, `1C 4D ...`, `0D 5A 4D ...`): 2.4 GHz dongle button reports.
    public static func parseHIDReport(reportID: UInt8, data: Data) -> ParsedEvent? {
        guard !data.isEmpty else { return nil }

        // Ensure first byte reflects reportID (macOS IOHID callbacks include reportID at index 0
        // when report IDs are used in the descriptor, as in AiMouse M108L's 0xA5/0xA6 descriptor).
        let bytes: [UInt8]
        if data[data.startIndex] == reportID {
            bytes = Array(data)
        } else {
            bytes = [reportID] + Array(data)
        }

        // 1. Report 0xA5: Bluetooth HID / USB Audio stream (7-byte header + IMA ADPCM payload)
        if reportID == 0xA5 {
            guard bytes.count > 7 else { return nil }
            let payload = Data(bytes[7...])
            return payload.isEmpty ? nil : .audioADPCM(payload)
        }

        // 2. Report 0x0D 0x5A 0x3F 0x02: 2.4GHz USB dongle ADPCM audio (6-byte header + 50B ADPCM)
        if bytes.count >= 10, bytes[0] == 0x0D, bytes[1] == 0x5A, bytes[2] == 0x3F, bytes[3] == 0x02 {
            let payload = Data(bytes[6...min(bytes.count - 1, 55)])
            return payload.isEmpty ? nil : .audioADPCM(payload)
        }

        // 3. Report 0xA6: AiMouse M108L Bluetooth HID / USB control & button events
        if reportID == 0xA6 {
            guard bytes.count >= 4 else { return nil }
            let cmd = bytes[3]
            return classifyControlCommand(cmd)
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
    ///
    /// - Control packets start with `0x4D` and end with `0x4C` (`4D <len> <cmd> ... 4C`).
    /// - When `voiceStreamActive` is true, non-framed packets are raw IMA ADPCM audio frames.
    public static func parseBLEFrame(_ data: Data, voiceStreamActive: Bool) -> ParsedEvent? {
        guard !data.isEmpty else { return nil }
        let bytes = Array(data)

        if bytes.count >= 4, bytes.first == 0x4D, bytes.last == 0x4C {
            // Standard MicLink BLE frame: [0x4D, length, cmd, ..., 0x4C]
            let cmd = bytes[2]
            return classifyControlCommand(cmd)
        }

        if bytes.count == 3, bytes.first == 0x4D, bytes.last == 0x4C {
            return classifyControlCommand(bytes[1])
        }

        // Raw ADPCM audio stream packets (typically 20-byte BLE notifications accumulated into 100-byte blocks).
        if voiceStreamActive {
            return .audioADPCM(data)
        }

        return nil
    }

    /// Maps verified MicLink / VenFish command bytes (shared across HID `0xA6` byte[3] and BLE `4D .. <cmd> .. 4C`)
    /// to semantic mouse button actions.
    public static func classifyControlCommand(_ cmd: UInt8) -> ParsedEvent? {
        switch cmd {
        // Primary Voice Dictation button (Hold to Talk)
        case 0x33, 0xB0, 0x62, 0x5A, 0x9C:
            return .buttonDown(role: .voicePrimary, rawCode: cmd)
        case 0x40, 0x63, 0x9D, 0x93, 0x9A:
            return .buttonUp(role: .voicePrimary, rawCode: cmd)

        // Secondary Voice button (Translate / Search key on multi-button mice)
        case 0x37, 0xB2, 0x35, 0xB8:
            return .buttonDown(role: .voiceSecondary, rawCode: cmd)
        case 0x38, 0xB3, 0x41:
            return .buttonUp(role: .voiceSecondary, rawCode: cmd)

        // Auxiliary AI / Smart / Custom buttons
        case 0x31, 0xBA, 0x42, 0xB4, 0x44, 0xB6, 0x46, 0x48,
             0x50, 0x51, 0x52, 0x53,
             0x8E, 0x90, 0x9F, 0xA2, 0xAA, 0xAC, 0xC0:
            return .buttonDown(role: .aiAuxiliary, rawCode: cmd)
        case 0x32, 0xBB, 0x43, 0x45, 0xB7, 0x47, 0x49,
             0x8F, 0xA3, 0xAB, 0xAF, 0xC3:
            return .buttonUp(role: .aiAuxiliary, rawCode: cmd)

        // Explicit cancel
        case 0x9B:
            return .buttonDown(role: .cancel, rawCode: cmd)

        // Noise / keepalive / battery / DPI / LED ack packets — ignore silently
        case 0x00, 0x10, 0x64, 0x65, 0x68, 0x69, 0x6A, 0x6B, 0x6C, 0x6D, 0x6E, 0x70, 0x80, 0x81, 0x82:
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

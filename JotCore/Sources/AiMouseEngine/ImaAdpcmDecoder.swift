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

/// Standard IMA/DVI ADPCM decoder (low nibble first) matching the hardware
/// audio codec used by Telink-based MicLink / VenFish / AiMouse M108L voice mice.
///
/// Each input byte decodes to two 16-bit signed linear PCM samples:
///  1. Low nibble (`byte & 0x0F`) first
///  2. High nibble (`(byte >> 4) & 0x0F`) second
public struct ImaAdpcmDecoder: Sendable {
    private static let indexTable: [Int32] = [
        -1, -1, -1, -1, 2, 4, 6, 8,
        -1, -1, -1, -1, 2, 4, 6, 8,
    ]

    private static let stepTable: [Int32] = [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17,
        19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
        50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
        130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
        337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
        876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
        2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
        5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
        15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    ]

    public private(set) var predictor: Int32 = 0
    public private(set) var stepIndex: Int32 = 0

    public init(predictor: Int32 = 0, stepIndex: Int32 = 0) {
        self.predictor = predictor
        self.stepIndex = min(max(stepIndex, 0), 88)
    }

    public mutating func reset(predictor: Int32 = 0, stepIndex: Int32 = 0) {
        self.predictor = predictor
        self.stepIndex = min(max(stepIndex, 0), 88)
    }

    /// Decodes a single 4-bit IMA ADPCM nibble into a 16-bit signed PCM sample.
    @inline(__always)
    public mutating func decodeNibble(_ nibble: UInt8) -> Int16 {
        let code = Int32(nibble & 0x0F)
        let step = Self.stepTable[Int(stepIndex)]

        var diff = step >> 3
        if (code & 4) != 0 { diff += step }
        if (code & 2) != 0 { diff += step >> 1 }
        if (code & 1) != 0 { diff += step >> 2 }

        if (code & 8) != 0 {
            predictor -= diff
        } else {
            predictor += diff
        }

        if predictor > 32_767 {
            predictor = 32_767
        } else if predictor < -32_768 {
            predictor = -32_768
        }

        stepIndex += Self.indexTable[Int(code)]
        if stepIndex < 0 {
            stepIndex = 0
        } else if stepIndex > 88 {
            stepIndex = 88
        }

        return Int16(predictor)
    }

    /// Decodes `adpcm` bytes into `[Int16]` PCM samples.
    ///
    /// - Parameters:
    ///   - adpcm: Raw 4-bit IMA ADPCM bytes (2 samples per byte).
    ///   - highNibbleFirst: `true` for Bluetooth HID Report `0xA5` packets (AiMouse M108L /
    ///     Telink HOGP), `false` for 2.4 GHz / BLE GATT streams (low nibble first).
    public mutating func decode(_ adpcm: Data, highNibbleFirst: Bool = false) -> [Int16] {
        var samples = [Int16]()
        samples.reserveCapacity(adpcm.count * 2)
        if highNibbleFirst {
            for byte in adpcm {
                samples.append(decodeNibble((byte >> 4) & 0x0F))
                samples.append(decodeNibble(byte & 0x0F))
            }
        } else {
            for byte in adpcm {
                samples.append(decodeNibble(byte & 0x0F))
                samples.append(decodeNibble((byte >> 4) & 0x0F))
            }
        }
        return samples
    }

    /// Decodes `adpcm` bytes into little-endian Int16 PCM `Data`.
    public mutating func decodeToLittleEndianData(_ adpcm: Data, highNibbleFirst: Bool = false) -> Data {
        let samples = decode(adpcm, highNibbleFirst: highNibbleFirst)
        var data = Data(capacity: samples.count * 2)
        for sample in samples {
            var le = sample.littleEndian
            withUnsafeBytes(of: &le) { data.append(contentsOf: $0) }
        }
        return data
    }
}

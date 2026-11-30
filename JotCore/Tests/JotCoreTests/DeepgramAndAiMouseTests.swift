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

import XCTest
@testable import JotCore

final class DeepgramAndAiMouseTests: XCTestCase {
    // MARK: - IMA ADPCM Decoder

    func testImaAdpcmDecodesZeroDataCleanly() {
        var decoder = ImaAdpcmDecoder()
        let pcm = decoder.decode(Data(repeating: 0x00, count: 100))
        XCTAssertEqual(pcm.count, 200)
        // Low nibble 0 followed by high nibble 0 stays near zero with small quantization steps.
        XCTAssertTrue(pcm.allSatisfy { abs(Int($0)) < 100 })
    }

    func testImaAdpcmLowNibbleFirstOrder() {
        // Byte 0x87: low nibble = 0x7 (+step), high nibble = 0x8 (-diff).
        var decoder = ImaAdpcmDecoder(predictor: 0, stepIndex: 10)
        let samples = decoder.decode(Data([0x87]))
        XCTAssertEqual(samples.count, 2)
        // First sample (low nibble 0x7) must move strongly positive.
        XCTAssertGreaterThan(samples[0], 0)
        // Second sample (high nibble 0x8, sign bit set) must move downward from sample[0].
        XCTAssertLessThan(samples[1], samples[0])
    }

    func testImaAdpcmClampsInt16Bounds() {
        var decoder = ImaAdpcmDecoder(predictor: 32_000, stepIndex: 88)
        let samples = decoder.decode(Data(repeating: 0x77, count: 8))
        XCTAssertTrue(samples.allSatisfy { $0 == Int16.max })
    }

    // MARK: - AiMouse HID & BLE Protocol

    func testHIDReportA6PrimaryVoiceDownAndUp() {
        let down = Data([0xA6, 0x4D, 0x04, 0x33, 0x4C, 0x00])
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: down),
            .buttonDown(role: .voicePrimary, rawCode: 0x33)
        )

        let up = Data([0xA6, 0x4D, 0x04, 0x40, 0x4C, 0x00])
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: up),
            .buttonUp(role: .voicePrimary, rawCode: 0x40)
        )
    }

    func testHIDReportA5StripsSevenByteHeader() {
        var packet = Data([0xA5, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06])
        let expectedAudio = Data([0xAA, 0xBB, 0xCC, 0xDD])
        packet.append(expectedAudio)
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA5, data: packet),
            .audioADPCM(expectedAudio)
        )
    }

    func testBLEControlFramesAndRawAudio() {
        // BLE Voice Start (0x5A) and Voice Stop (0x9D)
        let startFrame = Data([0x4D, 0x04, 0x5A, 0x4C])
        XCTAssertEqual(
            AiMouseProtocol.parseBLEFrame(startFrame, voiceStreamActive: false),
            .buttonDown(role: .voicePrimary, rawCode: 0x5A)
        )

        let stopFrame = Data([0x4D, 0x04, 0x9D, 0x4C])
        XCTAssertEqual(
            AiMouseProtocol.parseBLEFrame(stopFrame, voiceStreamActive: true),
            .buttonUp(role: .voicePrimary, rawCode: 0x9D)
        )

        // Non-framed 20-byte audio notification while streaming
        let rawChunk = Data(repeating: 0x2A, count: 20)
        XCTAssertEqual(
            AiMouseProtocol.parseBLEFrame(rawChunk, voiceStreamActive: true),
            .audioADPCM(rawChunk)
        )
        XCTAssertNil(AiMouseProtocol.parseBLEFrame(rawChunk, voiceStreamActive: false))
    }

    // MARK: - Deepgram Client URL & Parsing

    func testDeepgramConfigBuildsExpectedQueryItems() {
        let cfg = DeepgramConfig(model: "nova-3", language: "multi", smartFormat: true)
        let restURL = cfg.listenURL(keyterms: ["Antigravity", "DeepSeek"])
        let comps = URLComponents(url: restURL, resolvingAgainstBaseURL: false)
        let names = comps?.queryItems?.map(\.name) ?? []
        XCTAssertTrue(names.contains("model"))
        XCTAssertTrue(names.contains("language"))
        XCTAssertTrue(names.contains("smart_format"))
        XCTAssertEqual(comps?.queryItems?.filter { $0.name == "keyterm" }.map(\.value), ["Antigravity", "DeepSeek"])

        let wsURL = cfg.liveWebSocketURL(sampleRate: 16_000, keyterms: ["Jot"])
        XCTAssertEqual(wsURL.scheme, "wss")
        XCTAssertTrue(wsURL.absoluteString.contains("encoding=linear16"))
        XCTAssertTrue(wsURL.absoluteString.contains("sample_rate=16000"))
        XCTAssertTrue(wsURL.absoluteString.contains("interim_results=true"))
    }

    func testDeepgramParsesRussianTranscript() throws {
        let json = """
        {
          "results": {
            "channels": [
              {
                "alternatives": [
                  { "transcript": "Привет, это тест русской диктовки с мышки AiMouse!" }
                ]
              }
            ]
          }
        }
        """
        let parsed = try DeepgramClient.parseTranscript(from: Data(json.utf8))
        XCTAssertEqual(parsed, "Привет, это тест русской диктовки с мышки AiMouse!")
    }
}

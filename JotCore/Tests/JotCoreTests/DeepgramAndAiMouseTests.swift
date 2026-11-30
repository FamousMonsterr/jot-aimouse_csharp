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
        XCTAssertTrue(pcm.allSatisfy { abs(Int($0)) < 100 })
    }

    func testImaAdpcmLowAndHighNibbleOrders() {
        // Byte 0x87: low nibble = 0x7 (+step), high nibble = 0x8 (-diff).
        var lowFirst = ImaAdpcmDecoder(predictor: 0, stepIndex: 10)
        let loSamples = lowFirst.decode(Data([0x87]), highNibbleFirst: false)
        XCTAssertEqual(loSamples.count, 2)
        XCTAssertGreaterThan(loSamples[0], 0)
        XCTAssertLessThan(loSamples[1], loSamples[0])

        // High nibble first (used by Bluetooth HID Report 0xA5): 0x8 first (-diff), then 0x7 (+step).
        var highFirst = ImaAdpcmDecoder(predictor: 0, stepIndex: 10)
        let hiSamples = highFirst.decode(Data([0x87]), highNibbleFirst: true)
        XCTAssertEqual(hiSamples.count, 2)
        XCTAssertLessThan(hiSamples[0], 0)
        XCTAssertGreaterThan(hiSamples[1], hiSamples[0])
    }

    func testImaAdpcmClampsInt16Bounds() {
        var decoder = ImaAdpcmDecoder(predictor: 32_000, stepIndex: 88)
        let samples = decoder.decode(Data(repeating: 0x77, count: 8))
        XCTAssertTrue(samples.allSatisfy { $0 == Int16.max })
    }

    // MARK: - AiMouse HID & BLE Protocol (5 Buttons × 4 Gestures)

    func testHIDReportA6VoicePrimaryFourGestures() {
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x33, 0x4C, 0x00])),
            .button(.voicePrimary, gesture: .shortClick, rawCode: 0x33)
        )
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x40, 0x4C, 0x00])),
            .button(.voicePrimary, gesture: .doubleClick, rawCode: 0x40)
        )
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x37, 0x4C, 0x00])),
            .button(.voicePrimary, gesture: .longPressDown, rawCode: 0x37)
        )
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x38, 0x4C, 0x00])),
            .button(.voicePrimary, gesture: .longPressUp, rawCode: 0x38)
        )
    }

    func testHIDReportA6SecondaryAiAndSideButtons() {
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x35, 0x4C])),
            .button(.voiceSecondary, gesture: .shortClick, rawCode: 0x35)
        )
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x31, 0x4C])),
            .button(.voiceSecondary, gesture: .longPressDown, rawCode: 0x31)
        )
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x42, 0x4C])),
            .button(.aiButton, gesture: .shortClick, rawCode: 0x42)
        )
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x46, 0x4C])),
            .button(.sideButton1, gesture: .shortClick, rawCode: 0x46)
        )
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, 0x50, 0x4C])),
            .button(.sideButton2, gesture: .shortClick, rawCode: 0x50)
        )
    }

    func testHIDReportA6OpenMicOutputFormat() {
        let openMic = AiMouseProtocol.hidReportA6(opcode: AiMouseProtocol.opOpenMic, reportLength: 33)
        XCTAssertEqual(openMic.count, 33)
        XCTAssertEqual(Array(openMic.prefix(5)), [0xA6, 0x03, 0x4D, 0x62, 0x4C])

        let closeMic = AiMouseProtocol.hidReportA6(opcode: AiMouseProtocol.opCloseMic, reportLength: 33)
        XCTAssertEqual(Array(closeMic.prefix(5)), [0xA6, 0x03, 0x4D, 0x63, 0x4C])
    }

    func testHIDReportA6IgnoresMicAndLedAckCodes() {
        // 0x62 (OpenMic ACK), 0x63 (CloseMic ACK), 0x64 (OpenLed ACK), 0x65 (CloseLed ACK) must NOT fire button presses.
        for ack: UInt8 in [0x62, 0x63, 0x64, 0x65] {
            XCTAssertNil(AiMouseProtocol.parseHIDReport(reportID: 0xA6, data: Data([0xA6, 0x03, 0x4D, ack, 0x4C])))
        }
    }

    func testHIDReportA5HeaderSampleRateAndPredictor() {
        // Real AiMouse M108L packet header: bytes[3] = 0x80 (16 kHz), bytes[4] = 0x1D (29), bytes[5..6] = FE D2 (-302)
        var pkt16k = Data([0xA5, 0x77, 0x41, 0x80, 0x1D, 0xFE, 0xD2])
        let audio = Data(repeating: 0xAB, count: 57)
        pkt16k.append(audio)
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA5, data: pkt16k),
            .audioADPCM(AiMouseProtocol.AudioFrame(
                payload: audio,
                initialPredictor: -302,
                initialStepIndex: 29,
                highNibbleFirst: true,
                sampleRateHz: 16_000
            ))
        )

        // bytes[3] = 0x00 → bit 7 = 0 → 8 kHz; zero-padded 121-byte packet trims trailing 57 zero bytes
        var pkt8kPadded = Data([0xA5, 0x00, 0x00, 0x00, 5, 0x00, 0x00])
        pkt8kPadded.append(audio)
        pkt8kPadded.append(Data(repeating: 0x00, count: 57))
        XCTAssertEqual(
            AiMouseProtocol.parseHIDReport(reportID: 0xA5, data: pkt8kPadded),
            .audioADPCM(AiMouseProtocol.AudioFrame(
                payload: audio,
                initialPredictor: 0,
                initialStepIndex: 5,
                highNibbleFirst: true,
                sampleRateHz: 8_000
            ))
        )
    }

    func testBLEControlFramesAndRawAudio() {
        let startFrame = Data([0x4D, 0x04, 0x5A, 0x4C])
        XCTAssertEqual(
            AiMouseProtocol.parseBLEFrame(startFrame, voiceStreamActive: false),
            .button(.voicePrimary, gesture: .longPressDown, rawCode: 0x5A)
        )

        let stopFrame = Data([0x4D, 0x04, 0x9D, 0x4C])
        XCTAssertEqual(
            AiMouseProtocol.parseBLEFrame(stopFrame, voiceStreamActive: true),
            .button(.voicePrimary, gesture: .longPressUp, rawCode: 0x9D)
        )

        let rawChunk = Data(repeating: 0x2A, count: 20)
        XCTAssertEqual(
            AiMouseProtocol.parseBLEFrame(rawChunk, voiceStreamActive: true),
            .audioADPCM(AiMouseProtocol.AudioFrame(payload: rawChunk, highNibbleFirst: false, sampleRateHz: 16_000))
        )
        XCTAssertNil(AiMouseProtocol.parseBLEFrame(rawChunk, voiceStreamActive: false))
    }

    // MARK: - Deepgram Client URL & Parsing

    func testDeepgramConfigBuildsExpectedQueryItems() {
        let cfg = DeepgramConfig(
            model: "nova-3",
            language: "multi",
            smartFormat: true,
            removeFillers: true,
            paragraphs: true,
            dictationCommands: true
        )
        let restURL = cfg.listenURL(keyterms: ["Antigravity", "DeepSeek"])
        let comps = URLComponents(url: restURL, resolvingAgainstBaseURL: false)
        let items = Dictionary(grouping: comps?.queryItems ?? [], by: \.name)
        XCTAssertEqual(items["model"]?.first?.value, "nova-3")
        XCTAssertEqual(items["language"]?.first?.value, "multi")
        XCTAssertEqual(items["smart_format"]?.first?.value, "true")
        XCTAssertEqual(items["filler_words"]?.first?.value, "false")
        XCTAssertEqual(items["paragraphs"]?.first?.value, "true")
        XCTAssertEqual(items["dictation"]?.first?.value, "true")
        XCTAssertEqual(items["keyterm"]?.compactMap(\.value), ["Antigravity", "DeepSeek"])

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

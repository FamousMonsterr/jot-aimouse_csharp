// Copyright 2026 Google LLC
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

import AppKit
import Combine
import ServiceManagement
import SwiftUI
import JotCore

/// The one app window — System Settings idiom: icon-tile sidebar, grouped detail.
/// Your data (History, Dictionary) on top; app configuration below.
@MainActor
final class MainWindowController: NSWindowController {
    private var hosting: NSHostingView<MainView>?
    private let model: MainWindowModel
    private var titleObserver: AnyCancellable?

    init(
        store: HistoryStore?,
        aiMouseEngine: AiMouseHIDEngine,
        onRetry: @escaping (DictationRecord) -> Void,
        onDeleteAllHistory: @escaping () -> Void,
        onRunSetupWizard: @escaping () -> Void = {}
    ) {
        model = MainWindowModel()
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 920, height: 640),
            styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        window.title = model.selection.title
        window.titlebarAppearsTransparent = true
        window.center()
        super.init(window: window)
        titleObserver = model.$selection.sink { [weak window] section in
            window?.title = section.title
        }
        window.contentView = NSHostingView(rootView: MainView(
            model: model,
            store: store,
            aiMouseEngine: aiMouseEngine,
            onRetry: onRetry,
            onDeleteAllHistory: onDeleteAllHistory,
            onRunSetupWizard: onRunSetupWizard
        ))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

    func show(section: MainSection) {
        model.selection = section
        showWindow(nil)
        NSApp.activate(ignoringOtherApps: true)
    }
}

enum MainSection: String, CaseIterable, Identifiable {
    case history, dictionary
    case aiMouse, general, dictation, privacy, advanced
    case about
    var id: String { rawValue }

    var title: String {
        switch self {
        case .history: return "History"
        case .dictionary: return "Dictionary"
        case .aiMouse: return "AI Mouse"
        case .general: return "General"
        case .dictation: return "Dictation"
        case .privacy: return "Privacy & Storage"
        case .advanced: return "API Keys & Advanced"
        case .about: return "About"
        }
    }

    var icon: String {
        switch self {
        case .history: return "clock.arrow.circlepath"
        case .dictionary: return "character.book.closed.fill"
        case .aiMouse: return "computermouse.fill"
        case .general: return "gearshape.fill"
        case .dictation: return "waveform"
        case .privacy: return "hand.raised.fill"
        case .advanced: return "key.fill"
        case .about: return "info.circle.fill"
        }
    }

    var tileColor: Color {
        switch self {
        case .history: return JotUI.Colors.gBlue
        case .dictionary: return Color(nsColor: .systemOrange)
        case .aiMouse: return Color(nsColor: .systemPurple)
        case .general: return Color(nsColor: .systemGray)
        case .dictation: return Color(nsColor: .systemTeal)
        case .privacy: return Color(nsColor: .systemGreen)
        case .advanced: return Color(nsColor: .systemIndigo)
        case .about: return Color(nsColor: .systemPink)
        }
    }

    static let dataSections: [MainSection] = [.history, .dictionary]
    static let settingsSections: [MainSection] = [.aiMouse, .dictation, .general, .privacy, .advanced, .about]
}

@MainActor
final class MainWindowModel: ObservableObject {
    @Published var selection: MainSection = .aiMouse
}

private struct MainView: View {
    @ObservedObject var model: MainWindowModel
    let store: HistoryStore?
    let aiMouseEngine: AiMouseHIDEngine
    let onRetry: (DictationRecord) -> Void
    let onDeleteAllHistory: () -> Void
    let onRunSetupWizard: () -> Void

    var body: some View {
        HStack(spacing: 0) {
            sidebar
            Divider()
            detail
        }
        .frame(minWidth: 920, minHeight: 640)
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("Jot AI Mouse")
                .font(JotUI.TypeScale.title())
                .padding(.horizontal, 14)
                .padding(.top, 20)
                .padding(.bottom, 12)
            ForEach(MainSection.dataSections) { section in
                SidebarRow(section: section, selected: model.selection == section) {
                    model.selection = section
                }
            }
            Text("Settings")
                .font(JotUI.TypeScale.labelSmall())
                .foregroundStyle(.secondary)
                .padding(.horizontal, 14)
                .padding(.top, 16)
                .padding(.bottom, 4)
            ForEach(MainSection.settingsSections) { section in
                SidebarRow(section: section, selected: model.selection == section) {
                    model.selection = section
                }
            }
            Spacer()
        }
        .padding(.horizontal, 8)
        .frame(width: 215)
        .background(.thickMaterial)
    }

    @ViewBuilder
    private var detail: some View {
        Group {
            switch model.selection {
            case .history:
                if let store {
                    HistoryPane(store: store, onRetry: onRetry)
                } else {
                    ContentUnavailableView("History unavailable", systemImage: "clock.badge.exclamationmark")
                }
            case .dictionary:
                DictionaryView()
            case .aiMouse:
                AiMousePane(engine: aiMouseEngine, onRunSetupWizard: onRunSetupWizard).formStyle(.grouped)
            case .general:
                GeneralPane(onRunSetupWizard: onRunSetupWizard).formStyle(.grouped)
            case .dictation:
                DictationPane().formStyle(.grouped)
            case .privacy:
                PrivacyPane(onDeleteAllHistory: onDeleteAllHistory).formStyle(.grouped)
            case .advanced:
                AdvancedPane().formStyle(.grouped)
            case .about:
                AboutPane()
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(nsColor: .windowBackgroundColor))
    }
}

private struct SidebarRow: View {
    let section: MainSection
    let selected: Bool
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Image(systemName: section.icon)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 22, height: 22)
                    .background(RoundedRectangle(cornerRadius: 6).fill(section.tileColor))
                Text(section.title)
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(selected ? Color.white : .primary)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 5)
            .background(
                RoundedRectangle(cornerRadius: JotUI.Radius.small)
                    .fill(selected ? JotUI.Colors.primary
                          : hovering ? Color.primary.opacity(JotUI.StateLayer.hover)
                          : .clear)
            )
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

// MARK: - AI Mouse (VenFish / MicLink / AiMouse M108L)

struct AiMousePane: View {
    @ObservedObject var engine: AiMouseHIDEngine
    let onRunSetupWizard: () -> Void
    private let settings = SettingsStore()

    @State private var enabled = SettingsStore().aiMouseEnabled
    @State private var audioSource = SettingsStore().aiMouseAudioSource
    @State private var primaryClickAction = SettingsStore().aiMousePrimaryButtonAction
    @State private var primaryDoubleClickAction = SettingsStore().aiMousePrimaryDoubleClickAction
    @State private var secondaryAction = SettingsStore().aiMouseSecondaryButtonAction
    @State private var secondaryDoubleClickAction = SettingsStore().aiMouseSecondaryDoubleClickAction
    @State private var aiButtonAction = SettingsStore().aiMouseAiButtonAction
    @State private var sideButtonAction = SettingsStore().aiMouseSideButtonAction
    @State private var ledSync = SettingsStore().aiMouseLedSyncEnabled
    @State private var testMode = false
    @State private var learning = false
    @State private var learnedNote: String?

    var body: some View {
        Form {
            Section {
                HStack(spacing: 12) {
                    statusIcon
                    VStack(alignment: .leading, spacing: 3) {
                        HStack(spacing: 6) {
                            Text(statusHeadline)
                                .font(JotUI.TypeScale.body())
                            if let pct = engine.detectedMouse?.batteryPercent {
                                Label("\(pct)%", systemImage: "battery.100")
                                    .font(JotUI.TypeScale.labelSmall())
                                    .foregroundStyle(JotUI.Colors.success)
                                    .padding(.horizontal, 6)
                                    .padding(.vertical, 1)
                                    .background(Capsule().fill(JotUI.Colors.success.opacity(0.14)))
                            }
                        }
                        Text(statusSubtitle)
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                    if case .permissionDenied = engine.connectionState {
                        Button("Grant Input Monitoring") {
                            _ = AiMouseHIDEngine.requestInputMonitoringPermission()
                            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!)
                        }
                        .buttonStyle(.borderedProminent)
                    } else {
                        Button("Setup Wizard…", action: onRunSetupWizard)
                            .buttonStyle(.bordered)
                    }
                }
                .padding(.vertical, 2)

                Toggle("Enable AI Mouse hardware buttons", isOn: $enabled)
                    .onChange(of: enabled) { _, val in
                        settings.setAiMouseEnabled(val)
                    }

                Toggle("Sync mouse LED indicator while recording", isOn: $ledSync)
                    .onChange(of: ledSync) { _, val in
                        settings.setAiMouseLedSyncEnabled(val)
                    }
            } header: {
                Text("Identified AI Mouse")
            } footer: {
                Text("Supports VenFish, MicLink, and Telink Bluetooth & 2.4 GHz AI mice (including AiMouse M108L). Quit MicLink Pro so it doesn't intercept mouse buttons or open Baidu.")
            }

            Section {
                Toggle("Test buttons here (pause live dictation while testing)", isOn: $testMode)
                    .onChange(of: testMode) { _, active in
                        engine.interceptForTesting = active
                    }

                HStack(spacing: 10) {
                    Image(systemName: engine.lastButtonEvent != nil ? "checkmark.circle.fill" : "cursorarrow.click.2")
                        .foregroundStyle(engine.lastButtonEvent != nil ? JotUI.Colors.success : .secondary)
                    if let ev = engine.lastButtonEvent {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(ev.button.displayName)
                                .font(JotUI.TypeScale.body())
                            Text("\(ev.gesture.displayName) · 0x\(String(format: "%02X", ev.rawCode)) · \(ev.transport)")
                                .font(JotUI.TypeScale.code)
                                .foregroundStyle(.secondary)
                        }
                    } else {
                        Text("Press any button on your mouse (Click, Double-Click, or Hold) to identify it here.")
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                }
            } header: {
                Text("Interactive Button Checker")
            }

            Section {
                Picker("Microphone source", selection: $audioSource) {
                    ForEach(SettingsStore.AiMouseAudioSource.allCases) { src in
                        Text(src.displayName).tag(src)
                    }
                }
                .onChange(of: audioSource) { _, src in
                    settings.setAiMouseAudioSource(src)
                }

                Picker("Voice Button (Key 1) — Short Click", selection: $primaryClickAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: primaryClickAction) { _, act in
                    settings.setAiMousePrimaryButtonAction(act)
                }

                Picker("Voice Button (Key 1) — Double Click", selection: $primaryDoubleClickAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: primaryDoubleClickAction) { _, act in
                    settings.setAiMousePrimaryDoubleClickAction(act)
                }

                Picker("Translate / Search (Key 2) — Click / Hold", selection: $secondaryAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: secondaryAction) { _, act in
                    settings.setAiMouseSecondaryButtonAction(act)
                }

                Picker("Translate / Search (Key 2) — Double Click", selection: $secondaryDoubleClickAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: secondaryDoubleClickAction) { _, act in
                    settings.setAiMouseSecondaryDoubleClickAction(act)
                }

                Picker("AI Button (Key 3)", selection: $aiButtonAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: aiButtonAction) { _, act in
                    settings.setAiMouseAiButtonAction(act)
                }

                Picker("Side Buttons (Key 4 / Key 5)", selection: $sideButtonAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: sideButtonAction) { _, act in
                    settings.setAiMouseSideButtonAction(act)
                }
            } header: {
                Text("Microphone & All 5 Mouse Buttons")
            } footer: {
                Text("Short-clicking Key 1 toggles hands-free dictation (1 click start, 1 click stop); holding Key 1 always works as Push-to-Talk. Use \"AI Mouse Built-in Mic\" on Mac mini / desktops without a mic.")
            }

            Section {
                HStack {
                    Button(learning ? "Press your mouse Voice button now…" : "Learn Custom Voice Button") {
                        if learning {
                            learning = false
                            engine.cancelLearningPrimaryButton()
                        } else {
                            learning = true
                            learnedNote = nil
                            engine.beginLearningPrimaryButton { code in
                                Task { @MainActor in
                                    engine.setCustomPrimaryCodes(down: code, up: nil)
                                    learning = false
                                    learnedNote = String(format: "Bound custom code 0x%02X to primary Voice button.", code)
                                }
                            }
                        }
                    }
                    .disabled(!enabled)

                    if engine.customPrimaryDownCode != nil {
                        Button("Reset Default M108L Codes") {
                            engine.setCustomPrimaryCodes(down: nil, up: nil)
                            learnedNote = "Restored built-in AiMouse M108L / MicLink codes."
                        }
                    }
                    Spacer()
                    Button("Input Monitoring…") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!)
                    }
                    .buttonStyle(.link)
                    Button("Bluetooth…") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Bluetooth")!)
                    }
                    .buttonStyle(.link)
                    Button("Open Log…") {
                        let logURL = FileLayout.appSupportRoot.appendingPathComponent("aimouse.log")
                        if FileManager.default.fileExists(atPath: logURL.path) {
                            NSWorkspace.shared.activateFileViewerSelecting([logURL])
                        } else {
                            NSWorkspace.shared.open(FileLayout.appSupportRoot)
                        }
                    }
                    .buttonStyle(.link)
                }
                if let learnedNote {
                    Text(learnedNote)
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.success)
                }
            } header: {
                Text("Custom Firmware & Diagnostics")
            }

            Section {
                LabeledContent("Last button") {
                    Text(engine.lastButtonDescription)
                        .font(JotUI.TypeScale.code)
                        .foregroundStyle(.secondary)
                }
                if engine.audioPacketsReceived > 0 {
                    LabeledContent("Mouse mic stream") {
                        Text("\(engine.audioPacketsReceived) packets @ \(engine.lastAudioSampleRateHz / 1000) kHz")
                            .font(JotUI.TypeScale.code)
                            .foregroundStyle(JotUI.Colors.success)
                    }
                }
                if engine.recentPackets.isEmpty {
                    Text("Press a Voice, Translate, or AI button on your mouse to see live HID / BLE packets here.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(.secondary)
                } else {
                    VStack(alignment: .leading, spacing: 4) {
                        ForEach(engine.recentPackets.prefix(10)) { pkt in
                            HStack(spacing: 8) {
                                Text(pkt.transport)
                                    .font(JotUI.TypeScale.code)
                                    .foregroundStyle(JotUI.Colors.primary)
                                    .frame(width: 72, alignment: .leading)
                                Text(pkt.decoded)
                                    .font(JotUI.TypeScale.labelSmall())
                                    .lineLimit(1)
                                Spacer()
                                Text(pkt.hex)
                                    .font(JotUI.TypeScale.code)
                                    .foregroundStyle(.secondary)
                                    .lineLimit(1)
                            }
                        }
                    }
                }
            } header: {
                Text("Live Hardware Monitor")
            }
        }
        .onDisappear {
            if testMode {
                testMode = false
                engine.interceptForTesting = false
            }
        }
    }

    @ViewBuilder
    private var statusIcon: some View {
        switch engine.connectionState {
        case .connected:
            Image(systemName: "checkmark.circle.fill")
                .font(.system(size: 20))
                .foregroundStyle(JotUI.Colors.success)
        case .permissionDenied:
            Image(systemName: "exclamationmark.triangle.fill")
                .font(.system(size: 20))
                .foregroundStyle(JotUI.Colors.error)
        case .scanning:
            ProgressView().controlSize(.small)
        case .stopped:
            Image(systemName: "pause.circle")
                .font(.system(size: 20))
                .foregroundStyle(.secondary)
        }
    }

    private var statusHeadline: String {
        switch engine.connectionState {
        case .connected(let name, _):
            return "\(name) connected"
        case .permissionDenied:
            if let info = engine.detectedMouse {
                return "\(info.name) detected — Input Monitoring needed"
            }
            return "Input Monitoring permission required"
        case .scanning:
            return "Listening for AI Mouse (Bluetooth / 2.4 GHz)…"
        case .stopped:
            return "AI Mouse listener paused"
        }
    }

    private var statusSubtitle: String {
        if let info = engine.detectedMouse {
            let fw = info.firmwareVersion.map { " · FW \($0)" } ?? ""
            return "\(info.manufacturer) · \(info.vidPidLabel) · \(info.transport)\(fw)"
        }
        switch engine.connectionState {
        case .connected(_, let transport):
            return "Active over \(transport)"
        case .permissionDenied:
            return "Enable Jot AI Mouse in System Settings → Privacy & Security → Input Monitoring"
        case .scanning:
            return "Pair AiMouse M108L in macOS Bluetooth Settings or plug in its 2.4 GHz receiver"
        case .stopped:
            return "Turn on the toggle below to connect"
        }
    }
}

// MARK: - General

struct GeneralPane: View {
    let onRunSetupWizard: () -> Void
    private let settings = SettingsStore()

    @State private var keyboardEnabled = SettingsStore().keyboardHotkeyEnabled
    @State private var hotkey = SettingsStore().hotkeyKey
    @State private var doubleTapLock = SettingsStore().doubleTapLockEnabled
    @State private var launchAtLogin = SMAppService.mainApp.status == .enabled

    var body: some View {
        Form {
            Section {
                Toggle("Enable optional keyboard hotkey (fn / Option)", isOn: $keyboardEnabled)
                    .onChange(of: keyboardEnabled) { _, val in
                        settings.setKeyboardHotkeyEnabled(val)
                    }
                if keyboardEnabled {
                    Picker("Dictation key", selection: $hotkey) {
                        ForEach(HotkeyKey.allCases, id: \.self) { key in
                            Text(key.displayName).tag(key)
                        }
                    }
                    .onChange(of: hotkey) { _, newKey in
                        settings.setHotkeyKey(newKey)
                    }
                    Toggle("Double-tap to lock hands-free", isOn: $doubleTapLock)
                        .onChange(of: doubleTapLock) { _, enabled in
                            settings.setDoubleTapLock(enabled)
                        }
                }
            } header: {
                Text("Keyboard Hotkey (Optional)")
            } footer: {
                Text("Off by default because Jot AI Mouse is built for your Bluetooth AI Mouse buttons. Turn this on only if you also want a keyboard shortcut.")
            }

            Section {
                Toggle("Start Jot AI Mouse at login", isOn: $launchAtLogin)
                    .onChange(of: launchAtLogin) { _, enabled in
                        guard enabled != (SMAppService.mainApp.status == .enabled) else { return }
                        do {
                            if enabled {
                                try SMAppService.mainApp.register()
                            } else {
                                try SMAppService.mainApp.unregister()
                            }
                        } catch {
                            Log.ui.error("launch-at-login toggle failed: \(error)")
                            launchAtLogin = SMAppService.mainApp.status == .enabled
                        }
                    }
                Button("Run AI Mouse Setup Wizard…", action: onRunSetupWizard)
            }
        }
        .onAppear {
            launchAtLogin = SMAppService.mainApp.status == .enabled
            keyboardEnabled = settings.keyboardHotkeyEnabled
            hotkey = settings.hotkeyKey
            doubleTapLock = settings.doubleTapLockEnabled
        }
        .onReceive(NotificationCenter.default.publisher(for: .gtSettingDidChange).receive(on: RunLoop.main)) { note in
            switch note.object as? String {
            case "keyboardHotkeyEnabled": keyboardEnabled = settings.keyboardHotkeyEnabled
            case "hotkeyKey": hotkey = settings.hotkeyKey
            case "doubleTapLock": doubleTapLock = settings.doubleTapLockEnabled
            default: break
            }
        }
    }
}

// MARK: - Dictation

struct DictationPane: View {
    private let settings = SettingsStore()
    @State private var provider = SettingsStore().transcriptionProvider
    @State private var deepgramLanguage = SettingsStore().deepgramLanguage
    @State private var deepgramModel = SettingsStore().deepgramModel
    @State private var deepgramSmartFormat = SettingsStore().deepgramSmartFormat
    @State private var deepgramRemoveFillers = SettingsStore().deepgramRemoveFillers
    @State private var deepgramParagraphs = SettingsStore().deepgramParagraphs
    @State private var deepgramDictationCommands = SettingsStore().deepgramDictationCommands
    @State private var deepgramLive = SettingsStore().deepgramLiveStreaming
    @State private var sounds = SettingsStore().soundsEnabled
    @State private var smartTranscription = SettingsStore().smartTranscriptionEnabled
    @State private var cleanupPass = SettingsStore().smartCleanupPassEnabled
    @State private var showIdleDot = SettingsStore().showIdleIndicator
    @State private var noiseHandling = SettingsStore().experimentalNoiseHandling
    @State private var liveTranscription = SettingsStore().liveTranscription

    var body: some View {
        Form {
            Section {
                Picker("Speech recognition engine", selection: $provider) {
                    ForEach(SettingsStore.TranscriptionProvider.allCases) { p in
                        Text(p.displayName).tag(p)
                    }
                }
                .onChange(of: provider) { _, val in
                    settings.setTranscriptionProvider(val)
                }

                if provider == .deepgram {
                    Picker("Default language", selection: $deepgramLanguage) {
                        ForEach(SettingsStore.DeepgramLanguagePreset.all) { lang in
                            Text(lang.label).tag(lang.code)
                        }
                    }
                    .onChange(of: deepgramLanguage) { _, code in
                        settings.setDeepgramLanguage(code)
                    }

                    Picker("Deepgram model", selection: $deepgramModel) {
                        Text("Nova-3 (Recommended — multilingual & Russian)").tag("nova-3")
                        Text("Nova-2 (Legacy)").tag("nova-2")
                    }
                    .onChange(of: deepgramModel) { _, model in
                        settings.setDeepgramModel(model)
                    }

                    Toggle("Smart formatting & punctuation", isOn: $deepgramSmartFormat)
                        .onChange(of: deepgramSmartFormat) { _, val in
                            settings.setDeepgramSmartFormat(val)
                        }

                    Toggle("Remove filler words (\"ээ\", \"um\", \"uh\")", isOn: $deepgramRemoveFillers)
                        .onChange(of: deepgramRemoveFillers) { _, val in
                            settings.setDeepgramRemoveFillers(val)
                        }

                    Toggle("Auto-split paragraphs on long dictations", isOn: $deepgramParagraphs)
                        .onChange(of: deepgramParagraphs) { _, val in
                            settings.setDeepgramParagraphs(val)
                        }

                    Toggle("Spoken punctuation commands (\"comma\", \"new line\")", isOn: $deepgramDictationCommands)
                        .onChange(of: deepgramDictationCommands) { _, val in
                            settings.setDeepgramDictationCommands(val)
                        }

                    Toggle("Live WebSocket streaming (real-time preview)", isOn: $deepgramLive)
                        .onChange(of: deepgramLive) { _, val in
                            settings.setDeepgramLiveStreaming(val)
                            if val { LiveStats().clearStreak() }
                        }
                }
            } header: {
                Text("Transcription Engine & Deepgram Nova-3")
            } footer: {
                if provider == .deepgram {
                    Text("Deepgram Nova-3 with \"Auto-detect (multi)\" understands Russian, English, code-switching, and 40+ languages. You can also bind a dedicated English or Russian mouse button in Settings → AI Mouse.")
                } else {
                    Text("Using Google Gemini speech recognition. Switch to Deepgram Nova-3 for fast multilingual / Russian live streaming.")
                }
            }

            Section {
                Toggle("Sounds", isOn: $sounds)
                    .onChange(of: sounds) { _, enabled in settings.setSoundsEnabled(enabled) }
                Toggle("Show resting indicator", isOn: $showIdleDot)
                    .onChange(of: showIdleDot) { _, show in settings.setShowIdleIndicator(show) }
            } footer: {
                Text("The resting dot grows into a Dictate button on hover; click it for hands-free. Off = the pill appears only while dictating.")
            }

            if provider == .gemini {
                Section {
                    Toggle("Smart transcription", isOn: $smartTranscription)
                        .onChange(of: smartTranscription) { _, enabled in
                            settings.setSmartTranscription(enabled)
                        }
                } footer: {
                    Text("Removes filler words and applies self-corrections as Gemini transcribes.")
                }

                Section {
                    Toggle("Match tone to the app you're in", isOn: $cleanupPass)
                        .onChange(of: cleanupPass) { _, enabled in
                            guard enabled != settings.smartCleanupPassEnabled else { return }
                            settings.setSmartCleanupPass(enabled)
                        }
                    Toggle("Better hearing in loud rooms", isOn: $noiseHandling)
                        .onChange(of: noiseHandling) { _, enabled in
                            settings.setExperimentalNoiseHandling(enabled)
                        }
                    Toggle("Gemini live transcription", isOn: $liveTranscription)
                        .onChange(of: liveTranscription) { _, enabled in
                            settings.setLiveTranscription(enabled)
                            if enabled { LiveStats().clearStreak() }
                        }
                        .disabled(settings.usesLegacyTranscribeEndpoint)
                } header: {
                    Text("Gemini Experimental")
                } footer: {
                    if settings.usesLegacyTranscribeEndpoint {
                        Text("Live transcription is unavailable while the legacy transcription endpoint is on in Advanced.")
                    } else {
                        VStack(alignment: .leading, spacing: 4) {
                            Text("Gemini-only options. If live streaming stumbles, Jot falls back to batch upload automatically.")
                            if let summary = LiveStats().summary {
                                Text(summary)
                            }
                        }
                    }
                }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: .gtSettingDidChange).receive(on: RunLoop.main)) { note in
            if note.object as? String == "smartTranscription" {
                smartTranscription = settings.smartTranscriptionEnabled
            }
            if note.object as? String == "liveTranscription" {
                liveTranscription = settings.liveTranscription
            }
            if note.object as? String == "smartCleanupPass" {
                cleanupPass = settings.smartCleanupPassEnabled
            }
            if note.object as? String == "experimentalNoiseHandling" {
                noiseHandling = settings.experimentalNoiseHandling
            }
        }
    }
}

// MARK: - Privacy & Storage

struct PrivacyPane: View {
    let onDeleteAllHistory: () -> Void
    private let settings = SettingsStore()
    @State private var retentionDays = SettingsStore().audioRetentionDays
    @State private var confirmingDelete = false

    var body: some View {
        Form {
            Section {
                Picker("Keep audio recordings", selection: $retentionDays) {
                    Text("Never (disables Retry)").tag(-1)
                    Text("24 hours").tag(1)
                    Text("7 days").tag(7)
                    Text("30 days").tag(30)
                    Text("Forever").tag(0)
                }
                .onChange(of: retentionDays) { _, days in
                    settings.setAudioRetentionDays(days)
                    // Off the main thread — the purge walks every recording folder
                    // and would hitch the pane with a large history (the 6h timer
                    // path already detaches).
                    Task.detached(priority: .utility) {
                        RetentionPolicy(audioRetentionDays: days).purgeExpiredAudio()
                    }
                }
            } footer: {
                Text("Transcripts stay in History until you delete them.")
            }

            Section {
                LabeledContent("Audio") {
                    Text(settings.transcriptionProvider == .deepgram
                         ? "Sent directly to Deepgram with your own API key"
                         : "Sent directly to Google Gemini with your own API key")
                }
                LabeledContent("Chinese vendor servers") { Text("Never contacted — Baidu / MicLink cloud is completely bypassed") }
                LabeledContent("Dictionary terms") { Text("Sent as keyterms / vocabulary hints so names are spelled right") }
                LabeledContent("Everything else") { Text("Never leaves this Mac") }
            } header: {
                Text("What leaves your Mac")
            } footer: {
                Text("No middleman server, no vendor account, no analytics, no screenshots, no keystroke logging.")
            }

            Section {
                Button("Delete All History…", role: .destructive) {
                    confirmingDelete = true
                }
                .confirmationDialog(
                    "Delete all dictation history? Audio and transcripts will be removed from this Mac.",
                    isPresented: $confirmingDelete
                ) {
                    Button("Delete Everything", role: .destructive) { onDeleteAllHistory() }
                }
            }
        }
    }
}

// MARK: - Advanced

struct AdvancedPane: View {
    private let settings = SettingsStore()
    private static let defaultConfig = GeminiConfig()

    // Deepgram key state
    @State private var dgApiKey = ""
    @State private var dgKeyStatus: KeyStatus = KeychainStore.loadDeepgramAPIKey() == nil ? .missing : .stored
    @State private var dgEndpoint = SettingsStore().deepgramEndpointOverride ?? ""

    // Gemini key state
    @State private var apiKey = ""
    @State private var keyStatus: KeyStatus = KeychainStore.loadAPIKey() == nil ? .missing : .stored
    @State private var endpoint = SettingsStore().endpointOverride ?? ""
    @State private var transcribeModel = SettingsStore().transcribeModelOverride ?? ""
    @State private var cleanupModel = SettingsStore().cleanupModelOverride ?? ""

    enum KeyStatus { case missing, stored, validating, valid, invalid, saveFailed, savedOffline }

    private var hasStoredDgKey: Bool { dgKeyStatus == .stored || dgKeyStatus == .valid || dgKeyStatus == .savedOffline }
    private var hasStoredKey: Bool { keyStatus == .stored || keyStatus == .valid || keyStatus == .savedOffline }

    private var endpointLooksBroken: Bool {
        let trimmed = endpoint.trimmingCharacters(in: .whitespacesAndNewlines)
        return !trimmed.isEmpty && SettingsStore.usableEndpointURL(trimmed) == nil
    }
    @State private var legacyEndpoint = SettingsStore().usesLegacyTranscribeEndpoint

    var body: some View {
        Form {
            Section {
                HStack {
                    SecureField("Deepgram API key", text: $dgApiKey,
                                prompt: Text(hasStoredDgKey ? "••••••••  (stored in Keychain)" : "Paste your Deepgram API key"))
                        .font(JotUI.TypeScale.code)
                    badge(for: dgKeyStatus)
                }
                if dgKeyStatus == .invalid {
                    Text("Deepgram rejected that key — double-check it in the Deepgram Console.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if dgKeyStatus == .saveFailed {
                    Text("Validated, but couldn't save to Keychain — try again.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if dgKeyStatus == .savedOffline {
                    Text("You look offline — Deepgram key saved and will be used on your next dictation.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(.secondary)
                }
                HStack {
                    Button("Save & Validate") { saveAndValidateDeepgram() }
                        .disabled(dgApiKey.trimmingCharacters(in: .whitespaces).isEmpty)
                    if hasStoredDgKey {
                        Button("Remove Key…", role: .destructive) { removeDeepgramKey() }
                    }
                    Spacer()
                    Link("Get a free $200 credit key at Deepgram Console", destination: JotLinks.deepgramConsole)
                        .font(JotUI.TypeScale.labelSmall())
                }
                TextField("Custom Deepgram endpoint (optional)", text: $dgEndpoint,
                          prompt: Text("https://api.deepgram.com"))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: dgEndpoint) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setDeepgramEndpointOverride(trimmed.isEmpty ? nil : trimmed)
                    }
            } header: {
                Text("Deepgram API key (Default for Nova-3 / Russian / 40+ langs)")
            } footer: {
                Text("Stored securely in your Mac's Keychain and sent only to Deepgram.")
            }

            Section {
                HStack {
                    SecureField("Gemini API key", text: $apiKey,
                                prompt: Text(hasStoredKey ? "••••••••  (stored in Keychain)" : "Paste your Gemini key (optional)"))
                        .font(JotUI.TypeScale.code)
                    badge(for: keyStatus)
                }
                if keyStatus == .invalid, KeychainStore.loadAPIKey() != nil {
                    Text("That key didn't work — your saved key is unchanged.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if keyStatus == .saveFailed {
                    Text("The key validated but couldn't be saved to your Keychain — try again.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if keyStatus == .savedOffline {
                    Text("You look offline — key saved; it'll be checked on your first dictation.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(.secondary)
                }
                HStack {
                    Button("Save & Validate") { saveAndValidate() }
                        .disabled(apiKey.trimmingCharacters(in: .whitespaces).isEmpty)
                    if hasStoredKey {
                        Button("Remove Key…", role: .destructive) { removeKey() }
                    }
                    Spacer()
                    Link("Get a key in Google AI Studio", destination: URL(string: "https://aistudio.google.com/apikey")!)
                        .font(JotUI.TypeScale.labelSmall())
                }
            } header: {
                Text("Gemini API key (Optional alternative engine)")
            } footer: {
                Text("Stored in your Mac's Keychain and only ever sent to Google when Gemini is selected in Dictation.")
            }

            Section {
                TextField("Endpoint", text: $endpoint,
                          prompt: Text(Self.defaultConfig.endpoint.absoluteString))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: endpoint) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setEndpointOverride(trimmed.isEmpty ? nil : trimmed)
                    }
                if endpointLooksBroken {
                    Text("Not a valid http(s) URL — the default endpoint is being used.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                TextField("Transcription model", text: $transcribeModel,
                          prompt: Text(Self.defaultConfig.transcribeModel))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: transcribeModel) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setTranscribeModelOverride(trimmed.isEmpty ? nil : trimmed)
                    }
                TextField("Formatting model", text: $cleanupModel,
                          prompt: Text(Self.defaultConfig.cleanupModel))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: cleanupModel) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setCleanupModelOverride(trimmed.isEmpty ? nil : trimmed)
                    }
            } header: {
                Text("Gemini model overrides")
            } footer: {
                Text("Leave blank for defaults — every edit saves as you type.")
            }

            Section {
                Toggle("Use the previous Gemini transcription endpoint", isOn: $legacyEndpoint)
                    .onChange(of: legacyEndpoint) { _, enabled in
                        settings.setLegacyTranscribeEndpoint(enabled)
                    }
            } footer: {
                Text("Only applies when Google Gemini is selected as the speech engine.")
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: .gtSettingDidChange).receive(on: RunLoop.main)) { note in
            if note.object as? String == "apiKey", keyStatus == .missing || keyStatus == .stored {
                keyStatus = KeychainStore.loadAPIKey() == nil ? .missing : .stored
            }
            if note.object as? String == "deepgramApiKey", dgKeyStatus == .missing || dgKeyStatus == .stored {
                dgKeyStatus = KeychainStore.loadDeepgramAPIKey() == nil ? .missing : .stored
            }
        }
    }

    @ViewBuilder
    private func badge(for status: KeyStatus) -> some View {
        switch status {
        case .missing:
            Image(systemName: "key.slash").foregroundStyle(.secondary)
        case .stored, .savedOffline:
            Image(systemName: "checkmark.circle").foregroundStyle(.secondary)
        case .validating:
            ProgressView().controlSize(.small)
        case .valid:
            Image(systemName: "checkmark.circle.fill").foregroundStyle(JotUI.Colors.success)
        case .invalid, .saveFailed:
            Image(systemName: "xmark.circle.fill").foregroundStyle(JotUI.Colors.error)
        }
    }

    private func saveAndValidateDeepgram() {
        let key = dgApiKey.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return }
        dgKeyStatus = .validating
        Task {
            let client = DeepgramClient(apiKey: { key })
            let check = await client.validateKey(endpoint: settings.deepgramConfig.endpoint)
            switch check {
            case .valid, .unreachable:
                if KeychainStore.saveDeepgramAPIKey(key) {
                    dgApiKey = ""
                    dgKeyStatus = check == .valid ? .valid : .savedOffline
                } else {
                    dgKeyStatus = .saveFailed
                }
            case .rejected:
                dgKeyStatus = .invalid
            }
        }
    }

    private func removeDeepgramKey() {
        KeychainStore.deleteDeepgramAPIKey(notify: true)
        dgApiKey = ""
        dgKeyStatus = .missing
    }

    private func saveAndValidate() {
        let key = apiKey.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return }
        keyStatus = .validating
        Task {
            let client = GeminiClient(apiKey: { key })
            let check = await client.validateKey(endpoint: settings.geminiConfig.endpoint)
            switch check {
            case .valid, .unreachable:
                if KeychainStore.saveAPIKey(key) {
                    apiKey = ""
                    keyStatus = check == .valid ? .valid : .savedOffline
                } else {
                    keyStatus = .saveFailed
                }
            case .rejected:
                keyStatus = .invalid
            }
        }
    }

    private func removeKey() {
        KeychainStore.deleteAPIKey(notify: true)
        apiKey = ""
        keyStatus = .missing
    }
}

// MARK: - About

struct AboutPane: View {
    static let appIcon: NSImage? = Bundle.main
        .url(forResource: "Jot", withExtension: "icns")
        .flatMap(NSImage.init(contentsOf:))

    private var version: String {
        let short = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
        return "Version \(short) (\(Bundle.main.buildNumber))"
    }

    var body: some View {
        VStack(spacing: JotUI.Spacing.m) {
            Spacer()
            if let icon = AboutPane.appIcon {
                Image(nsImage: icon)
                    .resizable()
                    .frame(width: 96, height: 96)
                    .accessibilityHidden(true)
            }
            VStack(spacing: 4) {
                Text("Jot AI Mouse")
                    .font(JotUI.TypeScale.display())
                    .foregroundStyle(JotUI.Colors.onSurface)
                Text("Deepgram Nova-3 & Bluetooth AI Mouse Edition")
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                Text(version)
                    .font(JotUI.TypeScale.labelSmall())
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
            }
            HStack(spacing: 4) {
                Text("Fork of")
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                Link("Jot", destination: JotLinks.upstream)
                Text("by")
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                Link("Ammaar Reshi", destination: JotLinks.author)
            }
            .font(JotUI.TypeScale.body())

            HStack(spacing: JotUI.Spacing.m) {
                Link("Fork Repository", destination: JotLinks.repository)
                Link("Privacy", destination: JotLinks.privacy)
                Link("Report a bug", destination: JotLinks.issues)
            }
            .font(JotUI.TypeScale.body())

            Text("Built for VenFish / MicLink / AiMouse M108L owners speaking Russian & 40+ languages.\nOpen source under the Apache License 2.0.")
                .font(JotUI.TypeScale.labelSmall())
                .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                .multilineTextAlignment(.center)
                .padding(.top, JotUI.Spacing.xs)
            Spacer()
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

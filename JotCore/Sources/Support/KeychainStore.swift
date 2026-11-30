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

import Foundation
import Security

/// API-key storage per TN3137: SecItem + data-protection keychain when the build
/// carries the keychain-access-groups entitlement (provisioned/notarized builds),
/// with a graceful fallback to the login keychain for dev and fork builds that
/// lack it (errSecMissingEntitlement, -34018). Never UserDefaults/JSON
/// (Superwhisper's documented failure).
public enum KeychainStore {
    private static let service = "com.ammaar.jot"
    private static let account = "gemini-api-key"
    private static let deepgramAccount = "deepgram-api-key"

    private static func baseQuery(account: String = account, dataProtection: Bool) -> [String: Any] {
        var query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
        ]
        if dataProtection {
            query[kSecUseDataProtectionKeychain as String] = true
        }
        return query
    }

    public static func loadAPIKey() -> String? {
        loadSecret(account: account)
    }

    public static func loadDeepgramAPIKey() -> String? {
        loadSecret(account: deepgramAccount)
    }

    /// True if the currently active transcription provider has a key stored.
    public static func hasActiveProviderKey(settings: SettingsStore = SettingsStore()) -> Bool {
        switch settings.transcriptionProvider {
        case .deepgram:
            return !(loadDeepgramAPIKey() ?? "").isEmpty
        case .gemini:
            return !(loadAPIKey() ?? "").isEmpty
        }
    }

    private static func loadSecret(account: String) -> String? {
        for dataProtection in [true, false] {
            var query = baseQuery(account: account, dataProtection: dataProtection)
            query[kSecReturnData as String] = true
            query[kSecMatchLimit as String] = kSecMatchLimitOne
            var item: CFTypeRef?
            let status = SecItemCopyMatching(query as CFDictionary, &item)
            if status == errSecSuccess, let data = item as? Data {
                return String(data: data, encoding: .utf8)
            }
        }
        return nil
    }

    @discardableResult
    public static func saveAPIKey(_ key: String) -> Bool {
        saveSecret(key, account: account, label: "Jot — Gemini API key", notificationKey: "apiKey")
    }

    @discardableResult
    public static func saveDeepgramAPIKey(_ key: String) -> Bool {
        saveSecret(key, account: deepgramAccount, label: "Jot — Deepgram API key", notificationKey: "deepgramApiKey")
    }

    private static func saveSecret(_ key: String, account: String, label: String, notificationKey: String) -> Bool {
        _ = deleteSecret(account: account, notificationKey: notificationKey, notify: false)
        for dataProtection in [true, false] {
            var attributes = baseQuery(account: account, dataProtection: dataProtection)
            attributes[kSecAttrLabel as String] = label
            attributes[kSecValueData as String] = Data(key.utf8)
            if dataProtection {
                attributes[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
            }
            let status = SecItemAdd(attributes as CFDictionary, nil)
            if status == errSecSuccess {
                Log.permissions.info("KeychainStore: \(notificationKey, privacy: .public) saved (\(dataProtection ? "data-protection" : "login", privacy: .public) keychain)")
                NotificationCenter.default.post(name: .gtSettingDidChange, object: notificationKey)
                return true
            }
            if status != errSecMissingEntitlement {
                Log.permissions.error("KeychainStore: save failed (\(status))")
                return false
            }
            // -34018: unprovisioned build — fall through to the login keychain.
        }
        return false
    }

    @discardableResult
    public static func deleteAPIKey(notify: Bool = false) -> Bool {
        deleteSecret(account: account, notificationKey: "apiKey", notify: notify)
    }

    @discardableResult
    public static func deleteDeepgramAPIKey(notify: Bool = false) -> Bool {
        deleteSecret(account: deepgramAccount, notificationKey: "deepgramApiKey", notify: notify)
    }

    private static func deleteSecret(account: String, notificationKey: String, notify: Bool) -> Bool {
        var deleted = false
        for dataProtection in [true, false] {
            let status = SecItemDelete(baseQuery(account: account, dataProtection: dataProtection) as CFDictionary)
            deleted = deleted || status == errSecSuccess
        }
        if deleted, notify {
            NotificationCenter.default.post(name: .gtSettingDidChange, object: notificationKey)
        }
        return deleted
    }

    /// Dev bootstrap: if ~/.config/jot/apikey.dev or ~/.config/jot/deepgram.dev
    /// exists, migrate its contents into the Keychain and DELETE the file.
    public static func migrateDevKeyFileIfPresent() {
        let configDir = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".config/jot")
        let geminiURL = configDir.appendingPathComponent("apikey.dev")
        if let raw = try? String(contentsOf: geminiURL, encoding: .utf8) {
            let key = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if !key.isEmpty, saveAPIKey(key) {
                try? FileManager.default.removeItem(at: geminiURL)
                Log.permissions.info("KeychainStore: migrated Gemini dev key file into Keychain (file deleted)")
            }
        }
        let deepgramURL = configDir.appendingPathComponent("deepgram.dev")
        if let raw = try? String(contentsOf: deepgramURL, encoding: .utf8) {
            let key = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if !key.isEmpty, saveDeepgramAPIKey(key) {
                try? FileManager.default.removeItem(at: deepgramURL)
                Log.permissions.info("KeychainStore: migrated Deepgram dev key file into Keychain (file deleted)")
            }
        }
    }
}

// swift-tools-version: 5.10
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

import PackageDescription

/// Root SwiftPM package enabling pure CommandLineTools builds (`./scripts/build-spm.sh`)
/// without requiring a full Xcode.app installation, while keeping `project.yml` intact.
let package = Package(
    name: "JotAiMouse",
    platforms: [.macOS(.v14)],
    products: [
        .executable(name: "JotAiMouse", targets: ["JotAiMouse"]),
    ],
    dependencies: [
        .package(path: "JotCore"),
    ],
    targets: [
        .executableTarget(
            name: "JotAiMouse",
            dependencies: [
                .product(name: "JotCore", package: "JotCore"),
            ],
            path: "App/Sources"
        ),
    ]
)

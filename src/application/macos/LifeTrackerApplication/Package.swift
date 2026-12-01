// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LifeTrackerApplicationPackage",
    platforms: [.macOS("26.0")],
    products: [
        .library(name: "LifeTrackerClient", targets: ["LifeTrackerClient"])
    ],
    dependencies: [
        .package(name: "LifeTrackerDomainPackage", path: "../../../domain/macos/LifeTrackerDomain")
    ],
    targets: [
        .target(
            name: "LifeTrackerClient",
            dependencies: [.product(name: "LifeTrackerDomain", package: "LifeTrackerDomainPackage")])
    ]
)

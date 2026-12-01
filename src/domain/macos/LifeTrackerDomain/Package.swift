// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LifeTrackerDomainPackage",
    platforms: [.macOS("26.0")],
    products: [
        .library(name: "LifeTrackerDomain", targets: ["LifeTrackerDomain"])
    ],
    dependencies: [],
    targets: [
        .target(name: "LifeTrackerDomain", dependencies: [])
    ]
)

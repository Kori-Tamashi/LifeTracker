// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LifeTrackerInfrastructurePackage",
    platforms: [.macOS("26.0")],
    products: [
        .library(name: "LifeTrackerInfrastructure", targets: ["LifeTrackerInfrastructure"])
    ],
    dependencies: [
        .package(name: "LifeTrackerDomainPackage", path: "../../../domain/macos/LifeTrackerDomain"),
        .package(name: "LifeTrackerApplicationPackage", path: "../../../application/macos/LifeTrackerApplication"),
    ],
    targets: [
        .target(
            name: "LifeTrackerInfrastructure",
            dependencies: [
                .product(name: "LifeTrackerDomain", package: "LifeTrackerDomainPackage"),
                .product(name: "LifeTrackerClient", package: "LifeTrackerApplicationPackage"),
            ])
    ]
)

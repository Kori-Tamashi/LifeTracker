// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LifeTrackerPresentationPackage",
    platforms: [.macOS("26.0")],
    products: [
        .library(name: "LifeTrackerPresentation", targets: ["LifeTrackerPresentation"]),
        .library(name: "LifeTrackerUI", targets: ["LifeTrackerUI"]),
    ],
    dependencies: [
        .package(name: "LifeTrackerDomainPackage", path: "../../../domain/macos/LifeTrackerDomain"),
        .package(name: "LifeTrackerApplicationPackage", path: "../../../application/macos/LifeTrackerApplication"),
    ],
    targets: [
        .target(
            name: "LifeTrackerPresentation",
            dependencies: [
                .product(name: "LifeTrackerDomain", package: "LifeTrackerDomainPackage"),
                .product(name: "LifeTrackerClient", package: "LifeTrackerApplicationPackage"),
            ]),
        .target(
            name: "LifeTrackerUI",
            dependencies: [
                .product(name: "LifeTrackerDomain", package: "LifeTrackerDomainPackage"),
                .product(name: "LifeTrackerClient", package: "LifeTrackerApplicationPackage"),
                "LifeTrackerPresentation",
            ]),
    ]
)

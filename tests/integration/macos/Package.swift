// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LifeTrackerIntegrationTestsPackage",
    platforms: [.macOS("26.0")],
    dependencies: [
        .package(name: "LifeTrackerDomainPackage", path: "../../../src/domain/macos/LifeTrackerDomain"),
        .package(name: "LifeTrackerApplicationPackage", path: "../../../src/application/macos/LifeTrackerApplication"),
        .package(
            name: "LifeTrackerPresentationPackage", path: "../../../src/presentation/macos/LifeTrackerPresentation"),
        .package(
            name: "LifeTrackerInfrastructurePackage",
            path: "../../../src/infrastructure/macos/LifeTrackerInfrastructure"),
    ],
    targets: [
        .testTarget(
            name: "LifeTrackerIntegrationTests",
            dependencies: [
                .product(name: "LifeTrackerDomain", package: "LifeTrackerDomainPackage"),
                .product(name: "LifeTrackerClient", package: "LifeTrackerApplicationPackage"),
                .product(name: "LifeTrackerPresentation", package: "LifeTrackerPresentationPackage"),
                .product(name: "LifeTrackerInfrastructure", package: "LifeTrackerInfrastructurePackage"),
            ])
    ]
)

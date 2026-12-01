// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LifeTrackerUnitTestsPackage",
    platforms: [.macOS("26.0")],
    dependencies: [
        .package(name: "LifeTrackerDomainPackage", path: "../../../src/domain/macos/LifeTrackerDomain"),
        .package(name: "LifeTrackerApplicationPackage", path: "../../../src/application/macos/LifeTrackerApplication"),
        .package(
            name: "LifeTrackerPresentationPackage", path: "../../../src/presentation/macos/LifeTrackerPresentation"),
    ],
    targets: [
        .testTarget(
            name: "LifeTrackerUnitTests",
            dependencies: [
                .product(name: "LifeTrackerDomain", package: "LifeTrackerDomainPackage"),
                .product(name: "LifeTrackerClient", package: "LifeTrackerApplicationPackage"),
                .product(name: "LifeTrackerPresentation", package: "LifeTrackerPresentationPackage"),
            ])
    ]
)

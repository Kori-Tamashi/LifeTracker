// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "LifeTrackerBootstrapPackage",
    platforms: [.macOS("26.0")],
    products: [
        .executable(name: "LifeTrackerDesktop", targets: ["LifeTrackerDesktop"])
    ],
    dependencies: [
        .package(name: "LifeTrackerDomainPackage", path: "../../../domain/macos/LifeTrackerDomain"),
        .package(name: "LifeTrackerApplicationPackage", path: "../../../application/macos/LifeTrackerApplication"),
        .package(
            name: "LifeTrackerInfrastructurePackage", path: "../../../infrastructure/macos/LifeTrackerInfrastructure"),
        .package(name: "LifeTrackerPresentationPackage", path: "../../../presentation/macos/LifeTrackerPresentation"),
    ],
    targets: [
        .executableTarget(
            name: "LifeTrackerDesktop",
            dependencies: [
                .product(name: "LifeTrackerDomain", package: "LifeTrackerDomainPackage"),
                .product(name: "LifeTrackerClient", package: "LifeTrackerApplicationPackage"),
                .product(name: "LifeTrackerInfrastructure", package: "LifeTrackerInfrastructurePackage"),
                .product(name: "LifeTrackerPresentation", package: "LifeTrackerPresentationPackage"),
                .product(name: "LifeTrackerUI", package: "LifeTrackerPresentationPackage"),
            ])
    ]
)

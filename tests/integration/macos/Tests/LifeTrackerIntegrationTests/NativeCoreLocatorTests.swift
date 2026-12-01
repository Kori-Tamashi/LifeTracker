import Foundation
import Testing

@testable import LifeTrackerInfrastructure

struct NativeCoreLocatorTests {
    @Test func bundledCoreNeedsNoExternalDotnetAndDeveloperOverrideRemainsExplicit() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let core = root.appendingPathComponent("Core")
        try FileManager.default.createDirectory(at: core, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let executable = core.appendingPathComponent("LifeTracker.Host")
        try Data("synthetic executable fixture".utf8).write(to: executable)
        try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: executable.path)
        let bundled = NativeCoreLocator.command(resources: root, environment: [:], home: root)
        #expect(bundled.executable == executable && bundled.hostArguments.isEmpty)
        let override = NativeCoreLocator.command(
            resources: root,
            environment: ["LIFETRACKER_HOST_DLL": "/synthetic/Core.dll", "LIFETRACKER_DOTNET": executable.path],
            home: root)
        #expect(override.executable == executable && override.hostArguments == ["/synthetic/Core.dll"])
        try FileManager.default.removeItem(at: executable)
        let legacy = NativeCoreLocator.command(resources: root, environment: [:], home: root)
        #expect(legacy.hostArguments == [core.appendingPathComponent("LifeTracker.Host.dll").path])
        #expect(legacy.executable.lastPathComponent == "dotnet")
    }
}

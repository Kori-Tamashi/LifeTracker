import Foundation

/// Prefer the packaged runtime. Explicit developer overrides retain the framework-dependent launch path.
public enum NativeCoreLocator {
    public static func command(resources: URL, environment: [String: String], home: URL) -> OfflineProfileMaintenance {
        let bundled = resources.appendingPathComponent("Core/LifeTracker.Host")
        if environment["LIFETRACKER_HOST_DLL"] == nil && environment["LIFETRACKER_DOTNET"] == nil,
            FileManager.default.isExecutableFile(atPath: bundled.path)
        {
            return OfflineProfileMaintenance(executable: bundled, hostArguments: [])
        }
        let candidates = [
            environment["LIFETRACKER_DOTNET"], "/usr/local/share/dotnet/dotnet", "/opt/homebrew/bin/dotnet",
            home.appendingPathComponent(".dotnet/dotnet").path,
        ].compactMap { $0 }
        let dotnet = candidates.first { FileManager.default.isExecutableFile(atPath: $0) } ?? candidates[0]
        let host =
            environment["LIFETRACKER_HOST_DLL"].map { URL(fileURLWithPath: $0) }
            ?? resources.appendingPathComponent("Core/LifeTracker.Host.dll")
        return OfflineProfileMaintenance(executable: URL(fileURLWithPath: dotnet), hostArguments: [host.path])
    }
}

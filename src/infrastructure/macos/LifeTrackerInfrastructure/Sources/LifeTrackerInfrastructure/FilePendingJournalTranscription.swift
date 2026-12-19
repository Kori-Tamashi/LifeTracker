import Foundation
import LifeTrackerClient

@MainActor
public struct FilePendingJournalTranscription: PendingJournalTranscriptionStore {
    private let file: URL

    public init(runtimeRoot: URL) {
        file = runtimeRoot.appendingPathComponent("desktop-pending-transcription.json")
    }

    public func load() throws -> UUID? {
        do {
            return try JSONDecoder().decode(UUID.self, from: Data(contentsOf: file))
        } catch CocoaError.fileReadNoSuchFile {
            return nil
        }
    }

    public func store(_ id: UUID?) throws {
        if let id {
            try JSONEncoder().encode(id).write(to: file, options: .atomic)
        } else {
            do {
                try FileManager.default.removeItem(at: file)
            } catch CocoaError.fileNoSuchFile {
                return
            }
        }
    }
}

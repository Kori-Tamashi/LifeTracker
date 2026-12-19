import AVFoundation
import Foundation

@MainActor
final class JournalAudioRecorder {
    private let recorder: AVAudioRecorder
    private let url: URL

    init() throws {
        url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".wav")
        recorder = try AVAudioRecorder(
            url: url,
            settings: [
                AVFormatIDKey: kAudioFormatLinearPCM,
                AVSampleRateKey: 16000,
                AVNumberOfChannelsKey: 1,
                AVLinearPCMBitDepthKey: 16,
                AVLinearPCMIsFloatKey: false,
                AVLinearPCMIsBigEndianKey: false,
            ])
        guard recorder.record(forDuration: 300) else {
            try? FileManager.default.removeItem(at: url)
            throw CocoaError(.fileWriteUnknown)
        }
    }

    func discard() {
        recorder.stop()
        try? FileManager.default.removeItem(at: url)
    }

    func finish() throws -> Data {
        recorder.stop()
        defer { try? FileManager.default.removeItem(at: url) }
        return try Data(contentsOf: url)
    }
}

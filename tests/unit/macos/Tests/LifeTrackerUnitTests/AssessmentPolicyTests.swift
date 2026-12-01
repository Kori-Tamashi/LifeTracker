import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerPresentation

private actor AssessmentServiceStub: AssessmentServicing {
    var commands: [AssessmentCommand] = []
    func submit(_ command: AssessmentCommand) async throws -> AssessmentReceipt {
        commands.append(command)
        return AssessmentReceipt(commandId: command.id, status: "completed")
    }
    func history(cursor: String?) async throws -> AssessmentPage { AssessmentPage(items: [], nextCursor: nil) }
}
@MainActor private final class FailingJournal: PendingAssessmentJournal {
    func load() throws -> AssessmentCommand? { nil }
    func store(_ command: AssessmentCommand) throws { throw ClientFailure.unavailable }
    func clear() throws {}
}
struct AssessmentPolicyTests {
    private func command() throws -> AssessmentCommand {
        try .record(
            observedAt: Date(timeIntervalSince1970: 1_800_000_000),
            values: [.init(metric: .mood, score: 7.5)], comment: "")
    }
    @Test func validationRejectsEmptyDuplicateAndOffStepValues() {
        for values: [AssessmentValue] in [
            [], [.init(metric: .mood, score: 7.2)], [.init(metric: .mood, score: .nan)],
            [.init(metric: .energy, score: 8), .init(metric: .energy, score: 8)],
        ] {
            #expect(throws: ClientFailure.self) {
                try AssessmentCommand.record(observedAt: .now, values: values, comment: "")
            }
        }
    }

    @Test @MainActor func diskFailurePreventsDelivery() async throws {
        let service = AssessmentServiceStub()
        let workspace = try AssessmentWorkspace(service: service, journal: FailingJournal())
        await workspace.save(try command())
        #expect(await service.commands.isEmpty)
        #expect(workspace.saveError != nil)
    }

}

import Foundation
import LifeTrackerClient
import LifeTrackerDomain

extension LocalAPIClient: AssessmentServicing {
    func mutationRequest(_ command: AssessmentCommand) -> URLRequest {
        var request = authorizedRequest(path: command.path)
        request.httpMethod = command.method
        request.httpBody = command.body
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue(command.id.uuidString, forHTTPHeaderField: "Idempotency-Key")
        request.setValue(command.id.uuidString, forHTTPHeaderField: "X-Command-ID")
        return request
    }

    public func submit(_ command: AssessmentCommand) async throws -> AssessmentReceipt {
        try command.validateDelivery()
        let data = try await send(mutationRequest(command))
        let receipt = try StateJSON.decoder().decode(AssessmentReceipt.self, from: data)
        guard receipt.commandId == command.id, receipt.status == "completed" else {
            throw ClientFailure.invalidResponse
        }
        return receipt
    }

    func historyRequest(cursor: String?) -> URLRequest {
        var request = authorizedRequest(path: "assessments")
        var components = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)!
        components.queryItems = [URLQueryItem(name: "limit", value: "50")]
        if let cursor { components.queryItems!.append(URLQueryItem(name: "cursor", value: cursor)) }
        request.url = components.url
        return request
    }

    public func history(cursor: String? = nil) async throws -> AssessmentPage {
        try StateJSON.decoder().decode(AssessmentPage.self, from: await send(historyRequest(cursor: cursor)))
    }
}

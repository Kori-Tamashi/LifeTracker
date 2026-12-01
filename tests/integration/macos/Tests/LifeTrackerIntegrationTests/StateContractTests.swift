import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerDomain
@testable import LifeTrackerInfrastructure
@testable import LifeTrackerPresentation

struct StateContractTests {
    private func payload(
        balance: String = "null", level: String = "undefined", score: String = "null", source: String = "unknown",
        fresh: Bool = false
    ) -> Data {
        let metrics = ["energy", "mood", "anxiety", "physical_wellbeing"].map {
            """
            {"metric":"\($0)","score":\(score),"source_kind":"\(source)","observed_at":null,"revision_id":null,"fresh":\(fresh)}
            """
        }.joined(separator: ",")
        return Data(
            """
            {"metrics":[\(metrics)],"balance":\(balance),"level":"\(level)","computed_at":"2026-01-15T12:00:00.1234567Z","valid_until":null,"rule_version":"state-v1"}
            """.utf8)
    }

    @Test func localRequestUsesContractRouteAndInjectedCredential() throws {
        let client = try LocalAPIClient(
            baseURL: URL(string: "http://127.0.0.1:17841/api/v1")!, ownerToken: "synthetic-test-token")
        let request = client.currentStateRequest()
        #expect(request.url?.absoluteString == "http://127.0.0.1:17841/api/v1/state/current")
        #expect(request.httpMethod == "GET")
        #expect(request.value(forHTTPHeaderField: "Authorization") == "Bearer synthetic-test-token")
    }

    @Test func rejectsRemoteEndpointAndEmptyCredential() {
        #expect(throws: ClientFailure.self) {
            try LocalAPIClient(baseURL: URL(string: "https://example.invalid/api/v1")!, ownerToken: "synthetic")
        }
        #expect(throws: ClientFailure.self) {
            try LocalAPIClient(baseURL: URL(string: "http://127.0.0.1:17841/api/v1")!, ownerToken: "")
        }
    }
}

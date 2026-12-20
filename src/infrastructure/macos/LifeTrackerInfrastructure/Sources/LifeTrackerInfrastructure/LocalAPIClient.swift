import Foundation
import LifeTrackerClient
import LifeTrackerDomain

public struct LocalAPIClient: Sendable {
    private let baseURL: URL
    private let ownerToken: String
    private let session: URLSession

    public init(baseURL: URL, ownerToken: String, session: URLSession = .shared) throws {
        guard baseURL.scheme == "http", baseURL.host == "127.0.0.1",
            baseURL.user == nil, baseURL.password == nil,
            baseURL.query == nil, baseURL.fragment == nil
        else {
            throw ClientFailure.invalidLocalEndpoint
        }
        guard !ownerToken.isEmpty, !ownerToken.contains(where: { $0.isWhitespace || $0.isNewline }) else {
            throw ClientFailure.missingCredential
        }
        self.baseURL = baseURL
        self.ownerToken = ownerToken
        self.session = session
    }

    // Internal so transport contract can be verified without a running server.
    func currentStateRequest() -> URLRequest {
        authorizedRequest(path: "state/current")
    }

    func authorizedRequest(path: String) -> URLRequest {
        var request = URLRequest(url: baseURL.appendingPathComponent(path))
        request.httpMethod = "GET"
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("Bearer \(ownerToken)", forHTTPHeaderField: "Authorization")
        return request
    }

    public func currentState() async throws -> CurrentState {
        try CurrentState.decode(await send(currentStateRequest()))
    }

    func send(_ request: URLRequest, expectedStatus: Int = 200) async throws -> Data {
        let (data, response) = try await session.data(for: request)
        guard let response = response as? HTTPURLResponse else { throw ClientFailure.invalidResponse }
        guard response.statusCode == expectedStatus else {
            struct Failure: Decodable { let code: String }
            let code = (try? JSONDecoder().decode(Failure.self, from: data).code) ?? "UNKNOWN"
            throw Self.failure(status: response.statusCode, code: code)
        }
        return data
    }
}

extension LocalAPIClient: CurrentStateLoading {}

extension LocalAPIClient {
    /// Only semantic input rejections may discard a durable command; authentication and service failures retain it.
    static func failure(status: Int, code: String) -> ClientFailure {
        guard [400, 409, 413, 422].contains(status) else { return .unavailable }
        return .rejected(code == "REVISION_CONFLICT" ? .revisionConflict : .invalidInput)
    }
}

using LifeTracker.Journal.Application;
using LifeTracker.Journal.Domain;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    private ExtractionCandidate ActionClaim(ClaimModality modality) => new(Guid.NewGuid(), ExtractionKind.Event,
        "Synthetic walk", ClaimSubject.Owner, ClaimPolarity.Affirmed,
        new(profile, conversation, messageId, 1, OwnerText, 0, OwnerText.Length), modality);

    [Fact]
    public async Task ModalitySurvivesRestartAndParticipatesInReviewReplayIdentity()
    {
        var p = Proposal();
        await repository.SaveProposalAsync(p, Ct);
        var intention = ActionClaim(ClaimModality.Intention);
        var command = Review(p, decision: ExtractionDecision.Edit) with { EditedCandidates = [intention] };
        var receipt = await Decide(command);
        await Restart();
        var current = (await repository.FindAsync(profile, p.Id, Ct))!;
        Assert.Equal(ClaimModality.Intention, current.Candidates[0].Modality);
        Assert.Equal(OwnerActionDisposition.NotAnOccurrence, OwnerActionPolicy.Evaluate(current, intention.Id));
        Assert.Equal(receipt, await Decide(command with { CommandId = Guid.NewGuid() }));
        var changed = new ExtractionCandidate(intention.Id, intention.Kind, intention.Content,
            intention.Subject, intention.Polarity, intention.Evidence, ClaimModality.ReportedOccurrence);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Decide(command with { EditedCandidates = [changed] }));
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, p.Id, Ct)).Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task LegacyMissingModalityRemainsUnknownAndProposalReplayDoesNotPromoteIt(int format)
    {
        var claim = ActionClaim(ClaimModality.Unspecified);
        var p = Proposal(claim, auto: true);
        await repository.SaveProposalAsync(p, Ct);
        await using (var sql = store.Connection.CreateCommand())
        {
            sql.CommandText = "UPDATE revisions SET body_json=json_remove(json_set(body_json,'$.Format',$format),'$.Candidates[0].Modality') WHERE entity_id=$id;";
            sql.Parameters.AddWithValue("$format", format);
            sql.Parameters.AddWithValue("$id", p.Id.ToString("D"));
            await sql.ExecuteNonQueryAsync(Ct);
        }
        await Restart();
        var legacy = (await repository.FindAsync(profile, p.Id, Ct))!;
        Assert.Equal(OwnerActionDisposition.UnknownModality, OwnerActionPolicy.Evaluate(legacy, claim.Id));
        await repository.SaveProposalAsync(p, Ct);
        await Correct(Correction());
        var stale = (await repository.FindAsync(profile, p.Id, Ct))!;
        Assert.Equal(ClaimModality.Unspecified, stale.Candidates[0].Modality);
        Assert.Equal(OwnerActionDisposition.StaleSource, OwnerActionPolicy.Evaluate(stale, claim.Id));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task LegacyEnvelopeCannotSmuggleExplicitOccurrence(int format)
    {
        var p = Proposal(ActionClaim(ClaimModality.ReportedOccurrence));
        await repository.SaveProposalAsync(p, Ct);
        await using var sql = store.Connection.CreateCommand();
        sql.CommandText = "UPDATE revisions SET body_json=json_set(body_json,'$.Format',$format) WHERE entity_id=$id;";
        sql.Parameters.AddWithValue("$format", format);
        sql.Parameters.AddWithValue("$id", p.Id.ToString("D"));
        await sql.ExecuteNonQueryAsync(Ct);
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.FindAsync(profile, p.Id, Ct));
    }

    [Fact]
    public async Task FormatThreeRequiresExplicitModalityAndProposalIdentityIncludesIt()
    {
        var claim = ActionClaim(ClaimModality.ReportedOccurrence);
        var p = Proposal(claim, auto: true);
        await repository.SaveProposalAsync(p, Ct);
        var changed = new ExtractionCandidate(claim.Id, claim.Kind, claim.Content, claim.Subject,
            claim.Polarity, claim.Evidence, ClaimModality.Intention);
        var conflicting = ExtractionRevision.Propose(p.ProfileId, p.Id, p.ConversationId, p.SourceEventId,
            p.ModelManifestId, [changed], p.RecordedAt, true);
        await Restart();
        Assert.Equal(OwnerActionDisposition.MaySupportReportedAction,
            OwnerActionPolicy.Evaluate((await repository.FindAsync(profile, p.Id, Ct))!, claim.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveProposalAsync(conflicting, Ct));
        await using var sql = store.Connection.CreateCommand();
        sql.CommandText = "UPDATE revisions SET body_json=json_remove(body_json,'$.Candidates[0].Modality') WHERE entity_id=$id;";
        sql.Parameters.AddWithValue("$id", p.Id.ToString("D"));
        await sql.ExecuteNonQueryAsync(Ct);
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.FindAsync(profile, p.Id, Ct));
    }
}

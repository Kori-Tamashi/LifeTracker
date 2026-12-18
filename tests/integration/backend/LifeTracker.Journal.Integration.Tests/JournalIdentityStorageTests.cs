using LifeTracker.Journal.Domain;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Fact]
    public async Task IdentityLinksSurviveRestartAndStaleEvidenceLeavesMemory()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);

        var original = Assert.Single(proposal.Candidates);
        var personId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        var linked = new ExtractionCandidate(original.Id, original.Kind, original.Content,
            original.Subject, original.Polarity, original.Evidence, original.Modality, personId, episodeId);
        var command = Review(proposal, decision: ExtractionDecision.Edit) with { EditedCandidates = [linked] };
        var receipt = await Decide(command);
        await Restart();

        var accepted = Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
        var candidate = Assert.Single(accepted.Candidates);
        Assert.Equal(personId, candidate.PersonId);
        Assert.Equal(episodeId, candidate.EpisodeId);
        var history = await repository.ReadHistoryAsync(profile, proposal.Id, Ct);
        var legacy = Assert.Single(Assert.Single(history, revision => revision.Revision == 1).Candidates);
        Assert.Null(legacy.PersonId);
        Assert.Null(legacy.EpisodeId);

        Assert.Equal(receipt, await Decide(command with { CommandId = Guid.NewGuid() }));
        var changed = new ExtractionCandidate(linked.Id, linked.Kind, linked.Content,
            linked.Subject, linked.Polarity, linked.Evidence, linked.Modality, personId, Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Decide(command with { EditedCandidates = [changed] }));

        await Correct(Correction());
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
        history = await repository.ReadHistoryAsync(profile, proposal.Id, Ct);
        var historical = Assert.Single(Assert.Single(history, revision => revision.Revision == accepted.Revision).Candidates);
        Assert.Equal(personId, historical.PersonId);
        Assert.Equal(episodeId, historical.EpisodeId);
    }
}

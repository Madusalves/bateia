using Bateia.Core.Distribution;
using Bateia.Core.Documents;

namespace Bateia.Core.Tests.Distribution;

public class DistributionCursorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(-3));
    private static readonly Cnpj TestCnpj = Cnpj.Parse("11222333000181"); // fictitious
    private static readonly CursorPolicy Policy = new(
        caughtUpPause: TimeSpan.FromHours(1),
        consumptionBlockedPause: TimeSpan.FromHours(2),
        rejectedPause: TimeSpan.FromHours(3),
        failurePause: TimeSpan.FromMinutes(30));

    [Fact]
    public void A_new_cursor_starts_where_asked_and_is_due()
    {
        var cursor = new DistributionCursor(TestCnpj, DocumentSource.NFeNational, startAfter: new Nsu(10));

        cursor.LastNsu.Should().Be(new Nsu(10));
        cursor.MaxNsu.Should().Be(new Nsu(10));
        cursor.PausedUntil.Should().BeNull();
        cursor.LastSuccessAt.Should().BeNull();
        cursor.IsDue(Now).Should().BeTrue();
    }

    [Fact]
    public void Documents_found_with_more_pending_advances_and_keeps_going()
    {
        var cursor = NewCursor();

        cursor.Apply(Result(DistributionStatus.DocumentsFound, last: 50, max: 120), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(50));
        cursor.MaxNsu.Should().Be(new Nsu(120));
        cursor.PausedUntil.Should().BeNull();
        cursor.LastSuccessAt.Should().Be(Now);
        cursor.IsDue(Now).Should().BeTrue();
    }

    [Fact]
    public void Documents_found_that_reach_max_nsu_pause_for_the_caught_up_period()
    {
        var cursor = NewCursor();

        cursor.Apply(Result(DistributionStatus.DocumentsFound, last: 120, max: 120), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(120));
        cursor.PausedUntil.Should().Be(Now + Policy.CaughtUpPause);
        cursor.IsDue(Now).Should().BeFalse();
    }

    [Fact]
    public void No_documents_pauses_for_the_caught_up_period()
    {
        var cursor = NewCursor(startAfter: 120);

        cursor.Apply(Result(DistributionStatus.NoDocuments, last: 120, max: 120), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(120));
        cursor.PausedUntil.Should().Be(Now + Policy.CaughtUpPause);
        cursor.LastSuccessAt.Should().Be(Now);
    }

    [Fact]
    public void Consumption_blocked_pauses_without_moving_the_nsu()
    {
        var cursor = NewCursor(startAfter: 40);

        cursor.Apply(Result(DistributionStatus.ConsumptionBlocked, last: 0, max: 0), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(40));
        cursor.PausedUntil.Should().Be(Now + Policy.ConsumptionBlockedPause);
        cursor.LastSuccessAt.Should().BeNull();
    }

    [Fact]
    public void Rejection_pauses_without_moving_the_nsu()
    {
        var cursor = NewCursor(startAfter: 40);

        cursor.Apply(Result(DistributionStatus.Rejected, last: 0, max: 0), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(40));
        cursor.PausedUntil.Should().Be(Now + Policy.RejectedPause);
        cursor.LastSuccessAt.Should().BeNull();
    }

    [Fact]
    public void Failure_without_answer_pauses_without_moving_the_nsu()
    {
        var cursor = NewCursor(startAfter: 40);

        cursor.RegisterFailure(Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(40));
        cursor.PausedUntil.Should().Be(Now + Policy.FailurePause);
    }

    [Fact]
    public void Never_moves_backwards_even_if_the_authority_answers_an_older_nsu()
    {
        var cursor = NewCursor(startAfter: 100);

        cursor.Apply(Result(DistributionStatus.DocumentsFound, last: 50, max: 80), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(100));
        cursor.MaxNsu.Should().Be(new Nsu(100));
        cursor.PausedUntil.Should().Be(Now + Policy.CaughtUpPause);
    }

    [Fact]
    public void Becomes_due_exactly_when_the_pause_ends_and_resumes_on_new_documents()
    {
        var cursor = NewCursor();
        cursor.Apply(Result(DistributionStatus.NoDocuments, last: 0, max: 0), Now, Policy);
        var resumeAt = Now + Policy.CaughtUpPause;

        cursor.IsDue(resumeAt - TimeSpan.FromSeconds(1)).Should().BeFalse();
        cursor.IsDue(resumeAt).Should().BeTrue();

        cursor.Apply(Result(DistributionStatus.DocumentsFound, last: 50, max: 70), resumeAt, Policy);

        cursor.PausedUntil.Should().BeNull();
        cursor.LastSuccessAt.Should().Be(resumeAt);
    }

    private static DistributionCursor NewCursor(long startAfter = 0) =>
        new(TestCnpj, DocumentSource.NFeNational, new Nsu(startAfter));

    private static DistributionResult Result(DistributionStatus status, long last, long max) =>
        new(status, StatusCode: 0, Message: "test", new Nsu(last), new Nsu(max), Documents: []);
}

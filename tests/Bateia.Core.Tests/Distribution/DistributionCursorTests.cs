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
    public void Consumption_blocked_with_a_newer_nsu_resumes_from_it_and_records_the_gap()
    {
        // Documents 41 to 90 were delivered, but the process died before storing them.
        var cursor = NewCursor(startAfter: 40);

        cursor.Apply(Result(DistributionStatus.ConsumptionBlocked, last: 90, max: 120), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(90));
        cursor.MaxNsu.Should().Be(new Nsu(120));
        cursor.Gaps.Should().Equal(new NsuGap(new Nsu(41), new Nsu(90)));
        cursor.PausedUntil.Should().Be(Now + Policy.ConsumptionBlockedPause);
        cursor.LastSuccessAt.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(39)]
    [InlineData(40)]
    public void Consumption_blocked_without_a_newer_nsu_records_no_gap(long last)
    {
        var cursor = NewCursor(startAfter: 40);

        cursor.Apply(Result(DistributionStatus.ConsumptionBlocked, last, max: 0), Now, Policy);

        cursor.LastNsu.Should().Be(new Nsu(40));
        cursor.MaxNsu.Should().Be(new Nsu(40));
        cursor.Gaps.Should().BeEmpty();
    }

    [Fact]
    public void Normal_capture_keeps_earlier_gaps()
    {
        var cursor = NewCursor(startAfter: 40);
        cursor.Apply(Result(DistributionStatus.ConsumptionBlocked, last: 90, max: 120), Now, Policy);

        cursor.Apply(Result(DistributionStatus.DocumentsFound, last: 120, max: 120), Now + Policy.ConsumptionBlockedPause, Policy);

        cursor.LastNsu.Should().Be(new Nsu(120));
        cursor.Gaps.Should().Equal(new NsuGap(new Nsu(41), new Nsu(90)));
    }

    [Fact]
    public void An_answer_that_does_not_move_the_nsu_pauses_instead_of_looping()
    {
        var cursor = NewCursor(startAfter: 100);

        cursor.Apply(Result(DistributionStatus.DocumentsFound, last: 100, max: 200), Now, Policy);

        cursor.PausedUntil.Should().Be(Now + Policy.CaughtUpPause);
    }

    [Fact]
    public void A_block_also_holds_point_queries()
    {
        var cursor = CursorWithGap(first: 41, last: 43);

        cursor.NextMissingNsu(Now, includeLargeGaps: true).Should().BeNull();
        cursor.NextMissingNsu(AfterBlock, includeLargeGaps: true).Should().Be(new Nsu(43));
    }

    [Fact]
    public void A_gap_closes_from_the_newest_nsu_at_the_allowed_pace()
    {
        var cursor = CursorWithGap(first: 41, last: 43);
        var now = AfterBlock;

        cursor.ApplyMissing(new Nsu(43), Found(43), now, Policy);
        cursor.Gaps.Should().Equal(new NsuGap(new Nsu(41), new Nsu(42)));
        cursor.NextMissingNsu(now + CursorPolicy.PointQueryInterval - TimeSpan.FromSeconds(1), includeLargeGaps: false).Should().BeNull();

        now += CursorPolicy.PointQueryInterval;
        cursor.NextMissingNsu(now, includeLargeGaps: false).Should().Be(new Nsu(42));
        cursor.ApplyMissing(new Nsu(42), Result(DistributionStatus.NoDocuments, last: 0, max: 0), now, Policy);

        now += CursorPolicy.PointQueryInterval;
        cursor.ApplyMissing(new Nsu(41), Found(41), now, Policy);

        cursor.Gaps.Should().BeEmpty();
        cursor.NextMissingNsu(now + TimeSpan.FromDays(1), includeLargeGaps: true).Should().BeNull();
        cursor.LastNsu.Should().Be(new Nsu(43));
    }

    [Fact]
    public void The_point_query_pace_stays_under_the_limit_of_20_per_hour()
    {
        (TimeSpan.FromHours(1) / CursorPolicy.PointQueryInterval).Should().BeLessThan(20);
    }

    [Theory]
    [InlineData(NsuGap.AutomaticLimit, true)]
    [InlineData(NsuGap.AutomaticLimit + 1, false)]
    public void Only_gaps_up_to_the_limit_close_without_confirmation(long size, bool automatic)
    {
        var cursor = CursorWithGap(first: 41, last: 40 + size);

        cursor.NextMissingNsu(AfterBlock, includeLargeGaps: false).HasValue.Should().Be(automatic);
        cursor.NextMissingNsu(AfterBlock, includeLargeGaps: true).Should().Be(new Nsu(40 + size));
    }

    [Fact]
    public void A_block_caused_by_a_point_query_holds_the_sequential_query_too()
    {
        var cursor = CursorWithGap(first: 41, last: 43);

        cursor.ApplyMissing(new Nsu(43), Result(DistributionStatus.ConsumptionBlocked, last: 0, max: 0), AfterBlock, Policy);

        cursor.PausedUntil.Should().Be(AfterBlock + Policy.ConsumptionBlockedPause);
        cursor.PointQueriesPausedUntil.Should().Be(AfterBlock + Policy.ConsumptionBlockedPause);
        cursor.Gaps.Should().Equal(new NsuGap(new Nsu(41), new Nsu(43)));
    }

    [Fact]
    public void A_rejected_point_query_waits_without_closing_the_nsu()
    {
        var cursor = CursorWithGap(first: 41, last: 43);

        cursor.ApplyMissing(new Nsu(43), Result(DistributionStatus.Rejected, last: 0, max: 0), AfterBlock, Policy);

        cursor.IsDue(AfterBlock).Should().BeTrue("the sequential query is not affected");
        cursor.PointQueriesPausedUntil.Should().Be(AfterBlock + Policy.RejectedPause);
        cursor.Gaps.Should().Equal(new NsuGap(new Nsu(41), new Nsu(43)));
    }

    [Fact]
    public void An_answer_without_the_requested_document_does_not_close_the_nsu()
    {
        var cursor = CursorWithGap(first: 41, last: 43);

        var act = () => cursor.ApplyMissing(new Nsu(43), Found(7), AfterBlock, Policy);

        act.Should().Throw<ArgumentException>();
        cursor.Gaps.Should().Equal(new NsuGap(new Nsu(41), new Nsu(43)));
    }

    [Fact]
    public void A_failed_point_query_does_not_shorten_the_wait_after_catching_up()
    {
        var cursor = CursorWithGap(first: 41, last: 43);
        cursor.Apply(Result(DistributionStatus.NoDocuments, last: 43, max: 43), AfterBlock, Policy);

        cursor.RegisterFailure(AfterBlock, Policy);

        cursor.PausedUntil.Should().Be(AfterBlock + Policy.CaughtUpPause, "the failure pause is shorter");
        cursor.PointQueriesPausedUntil.Should().Be(AfterBlock + Policy.FailurePause);
    }

    [Fact]
    public void A_gap_cannot_end_before_it_starts()
    {
        var act = () => new NsuGap(new Nsu(2), new Nsu(1));

        act.Should().Throw<ArgumentException>();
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

    private static DateTimeOffset AfterBlock => Now + Policy.ConsumptionBlockedPause;

    private static DistributionCursor CursorWithGap(long first, long last)
    {
        var cursor = NewCursor(startAfter: first - 1);
        cursor.Apply(Result(DistributionStatus.ConsumptionBlocked, last, max: last), Now, Policy);
        return cursor;
    }

    private static DistributionResult Found(long nsu) =>
        new(DistributionStatus.DocumentsFound, 138, "test", new Nsu(nsu), new Nsu(nsu), [new DistributedDocument(new Nsu(nsu), "test", "<test/>")]);

    private static DistributionCursor NewCursor(long startAfter = 0) =>
        new(TestCnpj, DocumentSource.NFeNational, new Nsu(startAfter));

    private static DistributionResult Result(DistributionStatus status, long last, long max) =>
        new(status, StatusCode: 0, Message: "test", new Nsu(last), new Nsu(max), Documents: []);
}

using Laplacehub.Core;
using Laplacehub.Data;

namespace Laplacehub.Tests;

public class OfficialScheduleTests
{
    [Fact]
    public void EventIdsAndPoolLinksMatchStaticTables()
    {
        foreach (var period in OfficialSchedule.All)
        {
            Assert.True(period.Start < period.End);
            foreach (var pool in period.Pools)
                Assert.Contains(GachaCatalog.Of(pool)!.EventId, period.Events);
            foreach (var id in period.Events)
                Assert.False(string.IsNullOrWhiteSpace(EventResources.Code(id)));
        }
        Assert.Null(OfficialSchedule.Event(40131));
        Assert.Null(OfficialSchedule.Pool(2001));
    }

    [Fact]
    public void RecruitUsesBeijingBoundaries()
    {
        var recruit = OfficialSchedule.Pool(10101)!;
        var start = DateTimeOffset.Parse("2026-12-31T23:00:00+08:00");
        var end = DateTimeOffset.Parse("2027-01-22T04:00:00+08:00");
        Assert.False(recruit.Live(start.AddTicks(-1)));
        Assert.True(recruit.Live(start));
        Assert.True(recruit.Live(end.AddTicks(-1)));
        Assert.False(recruit.Live(end));
        Assert.Same(recruit, OfficialSchedule.Cover(start));
    }

    [Fact]
    public void TurnoverDoesNotChooseLargestId()
    {
        var story = DateTimeOffset.Parse("2027-01-07T04:00:00+08:00");
        Assert.Contains("第二章", OfficialSchedule.Cover(story)!.Title);
        Assert.Contains(10101, OfficialSchedule.Cover(story.AddSeconds(-1))!.Pools);
        Assert.Contains(250001, OfficialSchedule.Cover(story.AddDays(16))!.Events);
        Assert.Null(OfficialSchedule.Cover(story.AddDays(21)));
    }
}

namespace ServiceLib.Tests.Handler;

public class SailaAutoSwitchPlanTests
{
    [Test]
    public async Task Candidates_StartAfterTheCurrentServer_AndWrapAround()
    {
        var c = SailaAutoSwitchPlan.Candidates(["a", "b", "c", "d"], "c");

        await c.Should().BeEquivalentTo(["d", "a", "b"]);
        await c[0].Should().BeEqualTo("d");
    }

    [Test]
    public async Task Candidates_CurrentNotInTheList_TakesThemAllInOrder()
    {
        await SailaAutoSwitchPlan.Candidates(["a", "b"], "x")[0].Should().BeEqualTo("a");
        await SailaAutoSwitchPlan.Candidates(["a", "b"], "x").Count.Should().BeEqualTo(2);
    }

    [Test]
    public async Task Candidates_AreCapped()
    {
        var ids = Enumerable.Range(0, 40).Select(i => $"s{i}").ToList();

        await SailaAutoSwitchPlan.Candidates(ids, "s0").Count.Should().BeEqualTo(SailaAutoSwitchPlan.MaxCandidates);
    }

    [Test]
    public async Task PickBest_TakesTheLowestWorkingPing()
    {
        var delays = new Dictionary<string, int> { ["a"] = -1, ["b"] = 420, ["c"] = 180, ["d"] = 0 };

        await SailaAutoSwitchPlan.PickBest(delays).Should().BeEqualTo("c");
    }

    [Test]
    public async Task PickBest_NothingWorks_StaysPut()
    {
        await SailaAutoSwitchPlan.PickBest(new Dictionary<string, int> { ["a"] = -1 }).Should().BeNull();
        await SailaAutoSwitchPlan.PickBest(new Dictionary<string, int>()).Should().BeNull();
    }
}

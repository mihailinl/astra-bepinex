// SPDX-License-Identifier: MIT
using Astra.Bridge;
using Xunit;

public class GatherLawTests
{
    static GatherAsk Ask(string json, int ms = 0) => GatherAsk.From(JsonReader.ReadValue(json), ms);

    [Fact]
    public void a_message_names_a_place_or_none()
    {
        var at = Ask("{\"t\":\"gather\",\"pos\":[1.5,2,-3]}").At.Value;
        Assert.Equal((1.5f, 2f, -3f), (at.X, at.Y, at.Z));
        var over = Ask("{\"t\":\"gather\",\"pos\":null}");
        Assert.NotNull(over);
        Assert.Null(over.At);
        foreach (var broken in new[] { "{\"t\":\"gather\"}", "{\"t\":\"gather\",\"pos\":[1,2]}", "{\"t\":\"gather\",\"pos\":[1,\"2\",3]}",
                     "{\"t\":\"gather\",\"pos\":[1,1e300,3]}", "{\"t\":\"gather\",\"pos\":5}" })
            Assert.Null(Ask(broken));
    }

    [Fact]
    public void she_is_put_once_and_stays_until_she_is_whole()
    {
        var law = new GatherLaw();
        Assert.Equal(GatherLaw.Say.Free, law.Step(null, 0, 0.02f));
        var ask = Ask("{\"t\":\"gather\",\"pos\":[0,1,0]}", 1000);
        Assert.Equal(GatherLaw.Say.Put, law.Step(ask, 1010, 0.02f));
        for (int i = 0; i < 60; i++) Assert.Equal(GatherLaw.Say.Stay, law.Step(ask, 1030 + 20 * i, 0.02f));
        var over = Ask("{\"t\":\"gather\",\"pos\":null}", 2300);
        Assert.Equal(GatherLaw.Say.Free, law.Step(over, 2310, 0.02f));
        Assert.Equal(GatherLaw.Say.Free, law.Step(over, 2330, 0.02f));
        // The player ran on and stopped again: asked anew, put anew.
        Assert.Equal(GatherLaw.Say.Put, law.Step(Ask("{\"t\":\"gather\",\"pos\":[9,1,0]}", 5000), 5010, 0.02f));
    }

    [Fact]
    public void an_engine_that_never_says_she_is_whole_does_not_keep_her_standing()
    {
        var law = new GatherLaw();
        var ask = Ask("{\"t\":\"gather\",\"pos\":[0,1,0]}");
        Assert.Equal(GatherLaw.Say.Put, law.Step(ask, 0, 0.02f));
        int stayed = 0;
        while (law.Step(ask, 0, 0.02f) == GatherLaw.Say.Stay) Assert.True(++stayed < 200);
        Assert.InRange(stayed * 0.02f, 2.9f, 3.1f);
        // ...nor does a link that dropped.
        law.Step(Ask("{\"t\":\"gather\",\"pos\":[0,1,0]}"), 0, 0.02f);
        Assert.Equal(GatherLaw.Say.Free, law.Step(null, 0, 0.02f));
    }

    [Fact]
    public void asked_too_long_ago_or_with_nowhere_to_stand_she_goes_about_as_ever()
    {
        var law = new GatherLaw();
        // A climb had her meanwhile: the stream has gone to her body already.
        Assert.Equal(GatherLaw.Say.Free, law.Step(Ask("{\"t\":\"gather\",\"pos\":[0,1,0]}", 1000), 1600, 0.02f));
        // The clock's wrap (it does so every 25 days) is no long time.
        var ask = Ask("{\"t\":\"gather\",\"pos\":[0,1,0]}", int.MaxValue - 5);
        Assert.Equal(GatherLaw.Say.Put, law.Step(ask, int.MinValue + 5, 0.02f));
        law.Refuse();
        Assert.Equal(GatherLaw.Say.Free, law.Step(ask, int.MinValue + 25, 0.02f));
    }

    [Fact]
    public void near_her_stream_but_never_the_edge_of_a_drop_for_it()
    {
        float C(float side, bool firm = true, bool level = true) => GatherLaw.Cost(side, firm, level);
        Assert.True(C(20) < C(0, level: false)); // off a table, a step round
        Assert.True(C(0, level: false) < C(60)); // on a slope, not far round for a level spot
        Assert.True(C(60, level: false) < C(0, firm: false));
        // The nearest first: looking on can stop at the first that cannot be better.
        for (int i = 1; i < GatherLaw.Sides.Length; i++) Assert.True(C(GatherLaw.Sides[i]) >= C(GatherLaw.Sides[i - 1]));
    }

    [Theory]
    [InlineData(0.92f, 1.6f, 3.5f, 1.6f)] // beside the player from behind: out of their personal space
    [InlineData(1.79f, 1.6f, 3.5f, 1.79f)] // ahead of a first-person player: where it flies
    [InlineData(12f, 1.6f, 3.5f, 3.5f)] // still on its way to them
    [InlineData(float.NaN, 1.6f, 3.5f, 1.6f)]
    [InlineData(12f, 2f, 1f, 2f)] // a game that set them the wrong way round
    public void she_stands_as_far_off_as_her_stream_flies_within_reason(float flies, float keep, float start, float at) =>
        Assert.Equal(at, GatherLaw.Distance(flies, keep, start));
}

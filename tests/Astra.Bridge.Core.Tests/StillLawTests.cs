// SPDX-License-Identifier: MIT
using Astra.Bridge;
using Xunit;

public class StillLawTests
{
    const float Dt = 1f / 100;

    [Fact]
    public void She_walks_while_pictures_come_and_stands_once_none_has_for_a_second()
    {
        var law = new StillLaw();
        int picture = 0;
        for (int i = 0; i < 500; i++) Assert.False(law.Step(true, i % 4 == 0 ? ++picture : picture, Dt));
        Assert.InRange(StillFrom(law, picture), 0.95f, 1.05f);
        Assert.False(law.Step(true, ++picture, Dt)); // the first new picture: she goes on
    }

    [Fact]
    public void Longer_than_her_last_picture_is_shown_she_goes_on_unseen()
    {
        var law = new StillLaw();
        law.Step(true, 1, Dt);
        int stood = 0;
        for (int i = 0; i < 2000; i++) if (law.Step(true, 1, Dt)) stood++;
        Assert.InRange(stood * Dt, StillLaw.For - StillLaw.After - 0.05f, StillLaw.For - StillLaw.After + 0.05f);
        Assert.False(law.Step(true, 1, Dt));
    }

    [Fact]
    public void Hidden_or_with_no_picture_of_her_yet_nothing_holds_her()
    {
        var law = new StillLaw();
        for (int i = 0; i < 500; i++) Assert.False(law.Step(false, 7, Dt));
        Assert.InRange(StillFrom(law, 7), 0.95f, 1.05f); // counted from when she is shown, not from before
    }

    [Fact]
    public void One_long_frame_of_the_game_is_not_Astra_standing_still()
    {
        var law = new StillLaw();
        law.Step(true, 1, Dt);
        Assert.False(law.Step(true, 1, 6f));
    }

    static float StillFrom(StillLaw law, int picture)
    {
        float t = 0;
        while (t < 5 && !law.Step(true, picture, Dt)) t += Dt;
        return t;
    }
}

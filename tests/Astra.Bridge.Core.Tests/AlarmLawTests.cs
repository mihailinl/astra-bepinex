// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using Xunit;

public class AlarmLawTests
{
    const float Dt = 0.25f;

    readonly AlarmLaw law = new AlarmLaw();
    float t;

    static AlarmSight At(int id, float metres, bool seen = true) => new AlarmSight { Id = id, Metres = metres, Seen = seen };

    /// <summary>Looks for <paramref name="seconds"/> at the same monsters; when she warned, and of which.</summary>
    List<(float at, int id)> Look(float seconds, params AlarmSight[] monsters)
    {
        var warned = new List<(float, int)>();
        for (float end = t + seconds - Dt / 2; t < end;)
        {
            t += Dt;
            if (law.Step(monsters, Dt)) warned.Add((t, law.Id));
        }
        return warned;
    }

    [Fact]
    public void Warns_once_of_a_monster_near_her_in_her_sight_and_goes_back_when_it_is_gone()
    {
        var warned = Look(10, At(7, 6));
        Assert.Single(warned);
        Assert.Equal(7, warned[0].id);
        Assert.InRange(warned[0].at, AlarmLaw.Sure, 1f);
        Assert.True(law.On);
        Look(AlarmLaw.Calm - 0.5f);
        Assert.True(law.On);
        Look(1);
        Assert.False(law.On);
    }

    [Fact]
    public void Says_nothing_of_a_monster_behind_a_wall_or_far_off()
    {
        Assert.Empty(Look(30, At(1, 2, seen: false), At(2, AlarmLaw.Near + 1)));
        Assert.False(law.On);
    }

    [Fact]
    public void Tells_nothing_of_a_monster_by_her_while_you_are_far_off()
    {
        var far = At(1, 5);
        far.FromYou = AlarmLaw.Tell + 1;
        Assert.Empty(Look(10, far));
        Assert.True(law.On); // she still comes to you
    }

    [Fact]
    public void Alarmed_she_comes_to_you_and_stands_until_you_walk_off()
    {
        Assert.False(AlarmLaw.Beside(8, false, 1.6f, 3.5f));
        Assert.False(AlarmLaw.Beside(3.4f, false, 1.6f, 3.5f));
        Assert.True(AlarmLaw.Beside(2, false, 1.6f, 3.5f));
        Assert.True(AlarmLaw.Beside(3.8f, true, 1.6f, 3.5f));
        Assert.False(AlarmLaw.Beside(4.1f, true, 1.6f, 3.5f));
    }

    [Fact]
    public void A_glimpse_is_no_alarm()
    {
        Assert.Empty(Look(Dt, At(1, 5)));
        Assert.Empty(Look(10));
        Assert.Empty(Look(Dt, At(1, 5)));
        Assert.False(law.On);
    }

    [Fact]
    public void At_the_edge_she_does_not_go_to_and_fro()
    {
        Look(2, At(1, AlarmLaw.Near - 0.5f));
        for (int i = 0; i < 20; i++)
        {
            Look(0.5f, At(1, AlarmLaw.Near + (i % 2 == 0 ? 0.5f : -0.5f)));
            Assert.True(law.On);
        }
        Look(AlarmLaw.Calm + 1, At(1, AlarmLaw.Gone + 1));
        Assert.False(law.On);
    }

    [Fact]
    public void Another_monster_waits_for_the_pause_and_the_same_one_for_longer()
    {
        var warned = Look(2, At(1, 5));
        warned.AddRange(Look(6, At(1, 5), At(2, 3)));
        Assert.Single(warned);
        warned.AddRange(Look(20, At(2, 3)));
        Assert.Equal(2, warned.Count);
        Assert.Equal(2, warned[1].id);
        Assert.True(warned[1].at - warned[0].at >= AlarmLaw.Pause);
        // The first one comes back within its minute: she is alarmed, and says nothing.
        Look(AlarmLaw.Calm + 1);
        Assert.Empty(Look(3, At(1, 5)));
        Assert.True(law.On);
    }

    [Fact]
    public void A_crowd_is_not_a_warning_each()
    {
        var all = new AlarmSight[8];
        for (int i = 0; i < all.Length; i++) all[i] = At(i + 1, 3 + i);
        var warned = Look(60, all);
        for (int i = 1; i < warned.Count; i++) Assert.True(warned[i].at - warned[i - 1].at >= AlarmLaw.Pause);
        Assert.InRange(warned.Count, 1, 3);
    }

    [Fact]
    public void A_monster_that_stays_lets_her_back_to_her_work_and_alarms_her_again_once_it_was_gone()
    {
        Look(AlarmLaw.Patience + 2, At(1, 5));
        Assert.False(law.On);
        Look(60, At(1, 5));
        Assert.False(law.On);
        Look(AlarmLaw.Forget + 1);
        Assert.Single(Look(2, At(1, 5)));
        Assert.True(law.On);
    }

    /// <summary>One alarm handed from monster to monster: she does not start for her work between them.</summary>
    [Fact]
    public void Patience_with_one_monster_does_not_send_her_back_past_another()
    {
        var two = new[] { At(1, 4), At(2, 6) };
        Look(1, two);
        bool was = false;
        for (float s = 0; s < AlarmLaw.Patience * 2 - 3; s += Dt)
        {
            Look(Dt, two);
            Assert.True(law.On);
            was |= law.Id == 2;
        }
        Assert.True(was);
        Look(6, two);
        Assert.False(law.On);
    }

    [Fact]
    public void A_new_level_forgets_the_monsters_and_keeps_the_pause()
    {
        Assert.Single(Look(2, At(1, 5)));
        law.Reset();
        Assert.False(law.On);
        Assert.Empty(Look(2, At(1, 5)));
        Assert.True(law.On);
    }

    [Theory]
    [InlineData(10, 0, 5, 0, true)]   // between her and you
    [InlineData(10, 0, -5, 0, false)] // behind her
    [InlineData(10, 0, 0, 5, false)]  // at her side
    [InlineData(3, 0, 5, 0, false)]   // beyond you
    public void Going_to_you_past_the_monster_is_no_way(float youX, float youZ, float itX, float itZ, bool inTheWay) =>
        Assert.Equal(inTheWay, AlarmLaw.InTheWay(0, 0, youX, youZ, itX, itZ));

    [Fact]
    public void Says_where_it_is_as_you_look()
    {
        // Looking along +z, +x is on the right (Unity's axes).
        Assert.Equal(AlarmLines.Side.Ahead, AlarmLines.Of(0, 1, 1, 5));
        Assert.Equal(AlarmLines.Side.Right, AlarmLines.Of(0, 1, 5, 1));
        Assert.Equal(AlarmLines.Side.Left, AlarmLines.Of(0, 1, -5, 1));
        Assert.Equal(AlarmLines.Side.Behind, AlarmLines.Of(0, 1, 1, -5));
        Assert.Equal(AlarmLines.Side.Left, AlarmLines.Of(1, 0, 0, 5));
    }

    [Fact]
    public void Never_the_same_words_twice_running()
    {
        foreach (bool russian in new[] { false, true })
            foreach (AlarmLines.Side side in Enum.GetValues(typeof(AlarmLines.Side)))
            {
                string last = null;
                for (int i = 0; i < 6; i++)
                {
                    string said = AlarmLines.Say(side, russian, last);
                    Assert.NotEqual(last, said);
                    Assert.InRange(said.Length, 5, 45);
                    last = said;
                }
            }
    }

    [Fact]
    public void The_bubble_stays_on_the_screen()
    {
        BubbleLaw.Place(0.4f, 0.6f, 3, 0.1f, 0.05f, out float x, out float y);
        Assert.Equal((0.4f, 0.6f), (x, y));
        BubbleLaw.Place(1.8f, -2, 3, 0.1f, 0.05f, out x, out y);
        Assert.Equal((0.9f, 0.05f), (x, y));
        // Behind you on your left: the camera's own numbers say right.
        BubbleLaw.Place(0.8f, 0.5f, -2, 0.1f, 0.05f, out x, out y);
        Assert.Equal(0.1f, x);
        BubbleLaw.Place(float.NaN, float.NaN, 1, 0.1f, 0.05f, out x, out y);
        Assert.Equal((0.5f, 0.5f), (x, y));
    }
}

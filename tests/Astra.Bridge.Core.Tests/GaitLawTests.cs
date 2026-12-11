// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="GaitLaw"/>: her gait sets off gently, stops quicker, turns at speed in an arc and never
/// runs past the speed she wants (the owner, 2026-12-06: she went from a stand to MaxSpeed in 0.7 s).
/// </summary>
public class GaitLawTests
{
    const float Dt = 1f / 60;

    struct Walker
    {
        public float Heading, Speed, Change;
        public void Step(float wantX, float wantZ) => GaitLaw.Step(ref Heading, ref Speed, ref Change, wantX, wantZ, Dt);
    }

    [Fact]
    public void From_a_stand_she_picks_up_speed_gently_and_never_past_the_speed_she_wants()
    {
        var w = new Walker();
        float most = 0, at07 = -1;
        for (int i = 1; i <= 6 * 60; i++)
        {
            w.Step(4, 0);
            most = Math.Max(most, w.Speed);
            if (i == 42) at07 = w.Speed; // 0.7 s
        }
        Assert.InRange(at07, 0.5f, 2f); // the old law was at 4 by now
        Assert.True(most <= 4 + 1e-4f, $"ran past the speed she wants: {most}");
        Assert.True(w.Speed >= 3.9f, $"never got there: {w.Speed}");
        Assert.Equal(0, w.Heading, 4);
    }

    [Fact]
    public void A_walk_picks_up_more_gently_than_a_sprint()
    {
        var walk = new Walker();
        var sprint = new Walker();
        for (int i = 0; i < 30; i++)
        {
            walk.Step(1.4f, 0);
            sprint.Step(6, 0);
        }
        Assert.True(sprint.Speed > walk.Speed, $"walk {walk.Speed}, sprint {sprint.Speed}");
    }

    [Fact]
    public void She_stops_quicker_than_she_sets_off_and_comes_to_a_real_halt()
    {
        var w = new Walker { Speed = 4 };
        float below1 = -1, halt = -1, last = w.Speed;
        for (int i = 1; i <= 6 * 60; i++)
        {
            w.Step(0, 0);
            Assert.True(w.Speed >= 0);
            Assert.True(last - w.Speed <= GaitLaw.Brake * Dt + 1e-4f, $"braked harder than a person: {(last - w.Speed) / Dt}");
            last = w.Speed;
            if (below1 < 0 && w.Speed < 1) below1 = i * Dt;
            if (halt < 0 && w.Speed == 0) halt = i * Dt;
        }
        Assert.InRange(below1, 0.5f, 1.5f);
        Assert.InRange(halt, 0.5f, 5f);
        Assert.Equal(0f, w.Change);
    }

    [Fact]
    public void At_speed_she_turns_in_an_arc_and_slows_into_a_sharp_turn()
    {
        var w = new Walker { Speed = 4 };
        for (int i = 0; i < 30; i++)
        {
            float before = w.Heading, rate = Math.Min(GaitLaw.TurnMax, GaitLaw.Lateral / w.Speed);
            w.Step(0, 4); // a quarter turn to her left
            Assert.True(w.Heading - before <= rate * Dt + 1e-5f, $"turned on the spot at {w.Speed}");
            Assert.True(w.Heading >= before);
        }
        Assert.True(w.Speed < 3.5f, $"took the corner at full speed: {w.Speed}");
        for (int i = 0; i < 3 * 60; i++) w.Step(0, 4);
        Assert.Equal(Math.PI / 2, w.Heading, 2);
    }

    [Fact]
    public void She_turns_the_shorter_way_across_the_half_turn()
    {
        var w = new Walker { Heading = 3f };
        w.Step((float)Math.Cos(-3), (float)Math.Sin(-3)); // 0.28 rad on, across ±π
        Assert.True(w.Heading > 3f, $"went the long way round: {w.Heading}");
        Assert.Equal(-Math.PI / 2, GaitLaw.Wrap((float)(1.5 * Math.PI)), 4);
        Assert.Equal(Math.PI / 2, GaitLaw.Wrap((float)(-1.5 * Math.PI)), 4);
    }

    [Fact]
    public void She_slows_into_a_stop_her_own_lag_early()
    {
        Assert.Equal(Math.Sqrt(6), GaitLaw.ArriveSpeed(0, 2), 4);
        Assert.Equal(0f, GaitLaw.ArriveSpeed(1, 0.5f)); // 0.6 s of her lag covers the 0.5 left
    }
}

// SPDX-License-Identifier: MIT
using Astra.Bridge;
using Xunit;

/// <summary>Where she appears when there is little room (ArriveLaw), played through as the follower asks it.</summary>
public class ArriveLawTests
{
    const float Keep = 1.6f, Distance = 3f;

    /// <summary>She is wanted at once; the player stands with <paramref name="front"/> free before them and
    /// <paramref name="back"/> behind, until the doors open at <paramref name="opens"/>. When she came, how far off
    /// (0 = at their feet) and whether behind them.</summary>
    static (float at, float distance, bool behind) Come(float wider, float front, float back, float opens, bool again = false)
    {
        for (float waited = 0; waited < 60; waited += ArriveLaw.AskEvery)
        {
            float free = waited >= opens ? 50 : front;
            foreach (var t in ArriveLaw.Tries(Distance * wider, Keep * wider, wider, waited, again))
            {
                if (!t.Behind && t.Distance <= free) return (waited, t.Distance, false);
                if (t.Distance <= back) return (waited, t.Distance, true);
            }
            if (ArriveLaw.Feet(waited, again)) return (waited, 0, false);
        }
        return (float.PositiveInfinity, 0, false);
    }

    [Fact]
    public void With_room_she_comes_at_once_as_far_off_as_ever()
    {
        Assert.Equal((0f, Distance, false), Come(1, 10, 10, 0));
        Assert.Equal((0f, Distance * 2, false), Come(2, 10, 10, 0));
    }

    [Fact]
    public void In_a_small_room_she_comes_at_once_to_the_edge_of_her_personal_space() =>
        Assert.Equal((0f, Keep, false), Come(1, 2, 2, 60));

    [Fact]
    public void In_a_closed_lift_she_waits_for_its_doors_never_at_your_feet()
    {
        Assert.Equal((13f, Distance, false), Come(1, 1.1f, 1.1f, 13));
        // Twice her size, in a lift she would fit in at 100 %: not before your eyes, her legs across the view.
        Assert.Equal((13f, Distance * 2, false), Come(2, 2, 2, 13));
    }

    [Fact]
    public void Big_in_a_small_room_she_comes_nearer_only_after_a_wait_and_behind_you()
    {
        var came = Come(2, 2, 2, 60);
        Assert.Equal((ArriveLaw.WaitsFor, Keep, true), came);
    }

    [Fact]
    public void With_no_place_at_all_she_still_comes_in_the_end()
    {
        Assert.Equal((ArriveLaw.FeetAfter, 0f, false), Come(1, 0, 0, 60));
        Assert.Equal((ArriveLaw.FeetAfter, 0f, false), Come(2, 0, 0, 60));
    }

    [Fact]
    public void Coming_back_to_you_she_never_waits()
    {
        Assert.Equal((0f, Keep, false), Come(2, 2, 2, 60, again: true));
        Assert.Equal((0f, 0f, false), Come(1, 0, 0, 60, again: true));
    }
}

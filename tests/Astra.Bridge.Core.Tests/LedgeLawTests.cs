// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="LedgeLaw"/>: where the ground ends beside the player she walks nearer, behind them, or on their other
/// side. The ground here is how far it goes on each side of a player who walks along z.
/// </summary>
public class LedgeLawTests
{
    const float Dt = 1 / 60f, Full = 2.4f, Close = 1.84f;

    sealed class Walk
    {
        internal readonly LedgeLaw Law = new();
        internal readonly List<LedgeLaw.Place> Places = new() { LedgeLaw.Place.Beside };
        internal int Side = 1, SideChanges, Looks, OtherAsked;
        internal float Behind; // how long she has been behind them
        internal bool SideChangedBesideThem;

        /// <summary>Walks for <paramref name="seconds"/>; <paramref name="ground"/>(time, side): how far the ground
        /// goes on there. She is in their tracks half a second after she makes for them.</summary>
        internal void For(float seconds, Func<float, int, float> ground, Func<float, bool> grounded = null)
        {
            for (float t = 0; t < seconds; t += Dt)
            {
                Behind = Law.At == LedgeLaw.Place.Behind ? Behind + Dt : 0;
                if (!Law.Due(Dt, grounded == null || grounded(t))) continue;
                Looks++;
                bool tucked = Behind > 0.5f;
                bool changed = Law.Look((other, near) =>
                {
                    if (other) OtherAsked++;
                    return ground(t, other ? -Side : Side) >= (near ? Close : Full);
                }, tucked);
                if (changed)
                {
                    Side = -Side;
                    SideChanges++;
                    SideChangedBesideThem |= !tucked;
                }
                if (Places[^1] != Law.At) Places.Add(Law.At);
            }
        }
    }

    [Fact]
    public void With_ground_at_her_place_nothing_changes_and_nothing_else_is_asked()
    {
        var w = new Walk();
        w.For(60, (_, _) => Full);
        Assert.Equal(new[] { LedgeLaw.Place.Beside }, w.Places);
        Assert.Equal(0, w.SideChanges);
        Assert.Equal(0, w.OtherAsked);
        Assert.InRange(w.Looks, 60 / LedgeLaw.LookEvery * 0.9f, 60 / LedgeLaw.LookEvery * 1.01f); // not every frame
    }

    [Fact]
    public void On_a_path_too_narrow_for_her_place_she_walks_nearer_at_once()
    {
        var w = new Walk();
        w.For(LedgeLaw.LookEvery + 2 * Dt, (_, _) => 2);
        Assert.Equal(LedgeLaw.Place.Near, w.Law.At);
        Assert.Equal(0, w.SideChanges);
    }

    [Fact]
    public void On_a_ridge_she_walks_behind_and_stays_there()
    {
        var w = new Walk();
        w.For(60, (_, _) => 0.5f);
        Assert.Equal(new[] { LedgeLaw.Place.Beside, LedgeLaw.Place.Behind }, w.Places);
        Assert.Equal(0, w.SideChanges);
    }

    [Fact]
    public void A_cliff_on_her_side_she_goes_behind_first_and_then_to_the_other_side_once()
    {
        var w = new Walk();
        w.For(60, (_, side) => side > 0 ? 0.5f : 9);
        Assert.Equal(new[] { LedgeLaw.Place.Beside, LedgeLaw.Place.Behind, LedgeLaw.Place.Beside }, w.Places);
        Assert.Equal(1, w.SideChanges);
        Assert.Equal(-1, w.Side);
        Assert.False(w.SideChangedBesideThem);
    }

    [Fact]
    public void Never_behind_them_she_never_changes_sides()
    {
        var law = new LedgeLaw();
        for (float t = 0; t < 30; t += Dt)
            if (law.Due(Dt, true)) Assert.False(law.Look((other, _) => other, tucked: false));
        Assert.Equal(LedgeLaw.Place.Behind, law.At);
    }

    [Fact]
    public void Back_on_wide_ground_she_comes_beside_them_again_after_a_moment()
    {
        var w = new Walk();
        w.For(5, (_, _) => 0.5f);
        w.For(LedgeLaw.BackAfter * 0.8f, (_, _) => Full);
        Assert.Equal(LedgeLaw.Place.Behind, w.Law.At);
        w.For(LedgeLaw.BackAfter * 0.6f, (_, _) => Full);
        Assert.Equal(LedgeLaw.Place.Beside, w.Law.At);
    }

    /// <summary>An edge that comes and goes under her place faster than <see cref="LedgeLaw.BackAfter"/>.</summary>
    [Fact]
    public void Along_a_ragged_edge_she_does_not_step_in_and_out()
    {
        var w = new Walk();
        w.For(60, (t, _) => t % 1.2f < 0.6f ? 0.5f : Full);
        Assert.Equal(new[] { LedgeLaw.Place.Beside, LedgeLaw.Place.Behind }, w.Places);
    }

    /// <summary>The drop is now on one side, now on the other (a path that crosses a slope back and forth).</summary>
    [Fact]
    public void She_does_not_change_sides_again_and_again()
    {
        var w = new Walk();
        w.For(60, (t, side) => (int)(t / 2) % 2 == 0 == side > 0 ? 0.5f : 9);
        Assert.InRange(w.SideChanges, 0, (int)(60 / LedgeLaw.SideAfter) + 1);
        Assert.False(w.SideChangedBesideThem);
    }

    [Fact]
    public void A_jump_of_theirs_changes_nothing_and_a_long_one_does_not_count_as_ground()
    {
        var w = new Walk();
        w.For(3, (_, _) => 0.5f, _ => false);
        Assert.Equal(0, w.Looks);
        Assert.Equal(LedgeLaw.Place.Beside, w.Law.At);
        w.For(1, (_, _) => 0.5f);
        Assert.Equal(LedgeLaw.Place.Behind, w.Law.At);
        w.For(3, (_, _) => Full, _ => false);
        w.For(LedgeLaw.LookEvery, (_, _) => Full);
        Assert.Equal(LedgeLaw.Place.Behind, w.Law.At);
    }

    [Fact]
    public void Setting_off_anew_she_starts_beside_them()
    {
        var w = new Walk();
        w.For(5, (_, _) => 0.5f);
        w.Law.Reset();
        Assert.Equal(LedgeLaw.Place.Beside, w.Law.At);
    }

    [Theory]
    [InlineData(2.4f, 1.6f, 1.84f)] // the nearest she walks beside them
    [InlineData(4.8f, 3.2f, 3.68f)] // twice as big, her personal space twice as wide
    [InlineData(1.2f, 0.5f, 1f)]
    [InlineData(0.9f, 1.6f, 0.9f)] // never farther than her place is
    public void Her_nearer_place_is_just_outside_her_personal_space(float trip, float keep, float near) =>
        Assert.Equal(near, LedgeLaw.Nearest(trip, keep), 4);

    /// <summary>In her personal space no step of hers goes toward the player: a place there she would not get to.</summary>
    [Fact]
    public void Her_nearer_place_is_never_in_her_personal_space_unless_her_place_is()
    {
        for (float keep = 0.2f; keep < 5; keep += 0.1f)
            for (float trip = keep; trip < 10; trip += 0.1f)
                Assert.InRange(LedgeLaw.Nearest(trip, keep), keep, trip);
    }

    [Fact]
    public void Behind_them_is_on_the_way_they_walked()
    {
        var trail = new Trail();
        for (float x = 0; x <= 6; x += 0.1f) trail.Note(x, 0, 0);
        for (float z = 0.1f; z <= 2.01f; z += 0.1f) trail.Note(6, 0, z);
        Assert.True(trail.Back(6, 2, 1, out float bx, out float bz, out float dx, out float dz));
        Assert.Equal(6f, bx, 1);
        Assert.Equal(1f, bz, 1);
        Assert.True(dz > 0.95f);
        // Round the corner: on the first leg, not across it.
        Assert.True(trail.Back(6, 2, 5, out bx, out bz, out dx, out dz));
        Assert.InRange(bx, 2.7f, 3.5f);
        Assert.Equal(0f, bz, 1);
        Assert.True(dx > 0.95f);
        Assert.False(trail.Back(6, 2, 50, out _, out _, out _, out _));
        trail.Clear();
        Assert.False(trail.Back(6, 2, 1, out _, out _, out _, out _));
    }
}

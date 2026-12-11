// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="PathLaw"/> and <see cref="PathCursor"/>: a straight path changes nothing, a bent one turns
/// her want toward its next corner at the same pace and slows her into a sharp turn, corners are passed
/// in order, and a jump on the way is no way (ea's notes for the path hint, 2026-12-11).
/// </summary>
public class PathLawTests
{
    static PathCursor Path(params float[] xyz)
    {
        var p = new PathCursor();
        for (int i = 0; i < xyz.Length; i += 3) p.Add(xyz[i], xyz[i + 1], xyz[i + 2]);
        return p;
    }

    [Fact]
    public void A_straight_path_leaves_her_want_as_it_is()
    {
        // From her place (the first corner) to the goal: one leg.
        var p = Path(0, 0, 0, 5, 0, 1);
        p.Advance(0, 0);
        Assert.True(p.Straight);
        PathLaw.Steer(p, 0, 0, 1.2f, 0.7f, -1.3f, out var x, out var z);
        Assert.Equal(0.7f, x);
        Assert.Equal(-1.3f, z);
    }

    [Fact]
    public void A_bent_path_turns_her_want_toward_the_next_corner_at_the_same_pace()
    {
        // Round a corner at (4, 0): the goal is at (4, 4), she wants to go straight at it.
        var p = Path(0, 0, 0, 4, 0, 0, 4, 0, 4);
        p.Advance(0, 0);
        Assert.False(p.Straight);
        Assert.Equal(1, p.Index);
        PathLaw.Steer(p, 0, 0, 1f, 1f, 1f, out var x, out var z);
        float mag = (float)Math.Sqrt(x * x + z * z);
        Assert.InRange(z, -1e-4f, 1e-4f);
        Assert.True(x > 0);
        Assert.Equal((float)Math.Sqrt(2), mag, 3); // far from the corner: no slower than she wanted
    }

    [Fact]
    public void Near_a_sharp_corner_she_slows_to_about_a_walk()
    {
        var p = Path(0, 0, 0, 4, 0, 0, 4, 0, 4);
        p.Advance(0, 0); // asked where she stood
        p.Advance(3.5f, 0);
        Assert.Equal(1, p.Index);
        PathLaw.Steer(p, 3.5f, 0, 3f, 3f, 0, out var x, out var z);
        float mag = (float)Math.Sqrt(x * x + z * z);
        Assert.True(mag < 1.6f, $"took a right angle at {mag}");
        Assert.True(mag >= PathLaw.CornerSpeed((float)(Math.PI / 2)) - 1e-3f);
        // A slight bend she takes at speed.
        Assert.True(PathLaw.CornerSpeed(0.2f) > 2.5f);
        Assert.True(PathLaw.CornerSpeed((float)Math.PI) <= PathLaw.CornerLeast + 1e-4f);
    }

    [Fact]
    public void Corners_are_passed_in_order_once_she_is_near_each()
    {
        var p = Path(0, 0, 0, 4, 0, 0, 4, 0, 4, 8, 0, 4);
        p.Advance(0, 0);
        Assert.Equal(1, p.Index);
        p.Advance(3.8f, 0.1f); // within Pass of (4, 0)
        Assert.Equal(2, p.Index);
        p.Advance(3.9f, 1f); // not yet near (4, 4)
        Assert.Equal(2, p.Index);
        p.Advance(4f, 3.7f);
        Assert.Equal(3, p.Index);
        Assert.True(p.Straight);
        // The goal itself is never passed: she walks up to it as she would without a path.
        p.Advance(8f, 4f);
        Assert.Equal(3, p.Index);
        Assert.False(p.Done);
    }

    [Fact]
    public void What_is_left_is_measured_along_the_path_not_through_the_wall()
    {
        var p = Path(0, 0, 0, 4, 0, 0, 4, 0, 4);
        p.Advance(0, 0);
        Assert.Equal(8f, p.Remaining(0, 0), 3);
        Assert.True(p.Remaining(0, 0) > Math.Sqrt(32));
    }

    [Fact]
    public void A_jump_on_the_way_is_no_way_but_stairs_are()
    {
        // A ledge: 1.5 up over half a metre.
        var jump = Path(0, 0, 0, 0.5f, 1.5f, 0, 3, 1.5f, 0);
        jump.Advance(0, 0);
        Assert.False(jump.Passable(0, 0, 0));
        // Stairs: 1.5 up over 2.5 (a 31° flight).
        var stairs = Path(0, 0, 0, 2.5f, 1.5f, 0, 4, 1.5f, 0);
        stairs.Advance(0, 0);
        Assert.True(stairs.Passable(0, 0, 0));
        // A kerb within a step.
        var kerb = Path(0, 0, 0, 0.3f, 0.3f, 0, 3, 0.3f, 0);
        Assert.True(kerb.Passable(0, 0, 0));
    }

    [Fact]
    public void The_path_is_asked_again_when_old_moved_or_used_up_never_every_frame()
    {
        Assert.False(PathLaw.Ask(0.1f, 0.2f, corners: true));
        Assert.True(PathLaw.Ask(PathLaw.AskEvery, 0, corners: true));
        Assert.True(PathLaw.Ask(0.1f, PathLaw.AskMoved + 0.1f, corners: true));
        Assert.True(PathLaw.Ask(0.1f, 0, corners: false));
    }
}

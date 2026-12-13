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
    public void Coming_at_a_right_angle_she_is_already_slower_two_metres_before_it()
    {
        float right = (float)(Math.PI / 2);
        float a = GaitLaw.ArriveSpeed(2.5f, 2f), c = PathLaw.CornerSpeed(right);
        float cap = PathLaw.CornerCap(2.5f, 2f, right);
        Assert.True(cap < a + c - 0.5f, $"{cap} at 2 m, as fast as {a + c}");
        Assert.Equal((float)Math.Sqrt(a * a + c * c), cap, 4);
        // At the corner itself, the corner's own speed.
        Assert.Equal(c, PathLaw.CornerCap(2.5f, 0, right), 4);
    }

    [Fact]
    public void A_corner_she_swung_past_on_her_arc_is_passed_not_walked_back_to()
    {
        var p = Path(0, 0, 0, 4, 0, 0, 4, 0, 4);
        p.Advance(0, 0);
        Assert.Equal(1, p.Index);
        // 0.6 m off (4, 0), but already up along the leg to (4, 4).
        p.Advance(4.5f, 0.35f);
        Assert.Equal(2, p.Index);
        // Swung wide on the outside: beyond it along the way in, though not yet up the leg out.
        var w = Path(0, 0, 0, 4, 0, 0, 4, 0, 4);
        w.Advance(0, 0);
        w.Advance(4.1f, -0.6f);
        Assert.Equal(2, w.Index);
        // Short of it: still heading for it.
        var q = Path(0, 0, 0, 4, 0, 0, 4, 0, 4);
        q.Advance(0, 0);
        q.Advance(3.3f, -0.2f);
        Assert.Equal(1, q.Index);
        // 0.9 m short of a doorway's corner and 0.2 m inside the turn: not passed — she would cut
        // across into the jamb (ea's review of #20).
        var d = Path(0, 0, 0, 4, 0, 0, 4, 0, 4);
        d.Advance(0, 0);
        d.Advance(3.1f, 0.2f);
        Assert.Equal(1, d.Index);
    }

    [Fact]
    public void Standing_near_you_she_comes_round_a_wall_but_not_round_a_chair()
    {
        // 2 m through a thin wall, 7 m round by the door.
        Assert.True(PathLaw.GoRound(7f, 2f, 3.5f));
        // 2 m with a chair between: 2.6 m round it.
        Assert.False(PathLaw.GoRound(2.6f, 2f, 3.5f));
        // Already as far as she would set off from, nearly straight: the follower's own rule, not this.
        Assert.False(PathLaw.GoRound(3.4f, 3f, 3.5f));
    }

    [Fact]
    public void Into_a_tent_she_walks_from_the_nearest_edge_she_sees_it_from()
    {
        // The doorway 2 m from where you stand, the tent's floor a few centimetres up: she walks in.
        Assert.True(PathLaw.EdgeFits(2f, 0.05f));
        // 5 m straight on: too far to walk off the mesh.
        Assert.False(PathLaw.EdgeFits(5f, 0f));
        // You on a crate a metre up: a jump, not a step.
        Assert.False(PathLaw.EdgeFits(1f, 1f));
        // Of two edges, the shorter straight leg wins, even by a slightly longer way.
        Assert.True(PathLaw.EdgeScore(9f, 1f) < PathLaw.EdgeScore(7f, 2.5f));
    }

    [Fact]
    public void A_stroll_round_a_wall_ends_but_one_round_a_chair_does_not()
    {
        // 5 m across a wall, 60 m round the level.
        Assert.True(PathLaw.StrollTooFarRound(60f, 5f));
        // 4 m away, 5 m round a table.
        Assert.False(PathLaw.StrollTooFarRound(5f, 4f));
        // Close by, a short way round still walked.
        Assert.False(PathLaw.StrollTooFarRound(2.5f, 0.8f));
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
    public void A_stroll_goes_only_where_a_whole_way_she_walks_leads()
    {
        // No way at all.
        Assert.Equal(StrollWay.NoWay, PathLaw.JudgeStroll(new PathCursor(), 0, 0, 0, 3, 0));
        // Straight there; and ending by a wall a little short of the spot, the last bit hers.
        Assert.Equal(StrollWay.Go, PathLaw.JudgeStroll(Path(0, 0, 0, 3, 0, 0), 0, 0, 0, 3, 0));
        Assert.Equal(StrollWay.Go, PathLaw.JudgeStroll(Path(0, 0, 0, 2.6f, 0, 0), 0, 0, 0, 3, 0));
        // The mesh's walkable spot nearest it is two metres off (behind a counter): not that spot.
        Assert.Equal(StrollWay.ShortOfIt, PathLaw.JudgeStroll(Path(0, 0, 0, 3, 0, 2), 0, 0, 0, 3, 0));
        // Down a ledge to it.
        Assert.Equal(StrollWay.Jump, PathLaw.JudgeStroll(Path(0, 0, 0, 0.5f, -1.5f, 0, 3, -1.5f, 0), 0, 0, 0, 3, 0));
        // Round a chair: a little longer, she goes; round a wall, three times as far: not for a stroll.
        Assert.Equal(StrollWay.Go, PathLaw.JudgeStroll(Path(0, 0, 0, 1.5f, 0, 1, 3, 0, 0), 0, 0, 0, 3, 0));
        Assert.Equal(StrollWay.TooFarRound, PathLaw.JudgeStroll(Path(0, 0, 0, 0, 0, 4, 3, 0, 4, 3, 0, 0), 0, 0, 0, 3, 0));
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

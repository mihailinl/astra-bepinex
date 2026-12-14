// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="RoundLaw"/>: a leg to her next corner that meets a body the physics moves goes round the body's
/// box by the shorter side, every leg of the way clear of the box grown by her body, its corners some room off
/// it; one corner past an end, two across a long side; she keeps the side she went round by unless the other is
/// much shorter; from inside the box there is no way round. <see cref="PathCursor"/> walks such corners first
/// and takes them out again.
/// </summary>
public class RoundLawTests
{
    // A cart seen from above: 1.5 m long along x, 0.8 m wide; her body 0.25.
    static readonly BodyBox Cart = new BodyBox(0, 0, 1, 0, 0.75f, 0.4f);
    const float Body = 0.25f;

    static void AssertWalkable(RoundWay w, float ax, float az, float bx, float bz, in BodyBox box)
    {
        Assert.InRange(w.Count, 1, 3);
        float px = ax, pz = az;
        for (int i = 0; i < w.Count; i++)
        {
            Assert.False(RoundLaw.Crosses(px, pz, w.X[i], w.Z[i], box, Body), $"leg {i} into the box");
            Assert.False(RoundLaw.Inside(w.X[i], w.Z[i], box, Body + RoundLaw.Room - 0.01f), $"corner {i} not off the box");
            px = w.X[i];
            pz = w.Z[i];
        }
        Assert.False(RoundLaw.Crosses(px, pz, bx, bz, box, Body), "last leg into the box");
        float straight = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        Assert.True(w.Length > straight, "round is longer than straight");
    }

    [Fact]
    public void A_leg_that_passes_the_body_is_clear()
    {
        var a = new RoundWay();
        var b = new RoundWay();
        Assert.Equal(Round.Clear, RoundLaw.Ways(-3, 2, 3, 2, Cart, Body, RoundLaw.Room, 0, a, b));
        Assert.Equal(0, a.Count);
        // Her body grazing it counts: a leg 0.2 off its long side is into her body's reach.
        Assert.Equal(Round.Ways, RoundLaw.Ways(-3, 0.6f, 3, 0.6f, Cart, Body, RoundLaw.Room, 0, a, b));
    }

    [Fact]
    public void Across_its_long_side_she_goes_round_the_nearer_end_by_two_corners()
    {
        var a = new RoundWay();
        var b = new RoundWay();
        // From behind its long side to beyond it, the end a little to +x.
        Assert.Equal(Round.Ways, RoundLaw.Ways(0, -3, 0.3f, 3, Cart, Body, RoundLaw.Room, 0, a, b));
        Assert.Equal(2, a.Count);
        AssertWalkable(a, 0, -3, 0.3f, 3, Cart);
        Assert.True(a.X[0] > 0 && a.X[1] > 0, "round the +x end, the nearer");
        // Walking north (+z), the +x end is on her right.
        Assert.Equal(-1, a.Side);
        // The other way round is there too, and longer.
        Assert.Equal(2, b.Count);
        AssertWalkable(b, 0, -3, 0.3f, 3, Cart);
        Assert.Equal(1, b.Side);
        Assert.True(b.Length > a.Length);

        // The end to -x: the other side.
        RoundLaw.Ways(0, -3, -0.3f, 3, Cart, Body, RoundLaw.Room, 0, a, b);
        Assert.True(a.X[0] < 0);
        Assert.Equal(1, a.Side);
    }

    [Fact]
    public void Past_its_corner_one_corner_does()
    {
        var a = new RoundWay();
        var b = new RoundWay();
        Assert.Equal(Round.Ways, RoundLaw.Ways(0.6f, -2, 1.4f, 2, Cart, Body, RoundLaw.Room, 0, a, b));
        Assert.Equal(1, a.Count);
        AssertWalkable(a, 0.6f, -2, 1.4f, 2, Cart);
    }

    [Fact]
    public void She_keeps_the_side_she_goes_round_by_unless_the_other_is_much_shorter()
    {
        var a = new RoundWay();
        var b = new RoundWay();
        // Nearly through its middle: the +x end (her right) is a little shorter.
        RoundLaw.Ways(0, -3, 0.1f, 3, Cart, Body, RoundLaw.Room, 0, a, b);
        Assert.Equal(-1, a.Side);
        Assert.True(b.Length - a.Length < RoundLaw.Stick);
        // Going round by her left already (the cart moved a little): she stays on her left.
        RoundLaw.Ways(0, -3, 0.1f, 3, Cart, Body, RoundLaw.Room, keep: 1, a, b);
        Assert.Equal(1, a.Side);
        AssertWalkable(a, 0, -3, 0.1f, 3, Cart);

        // The end well to +x: her left is far longer, and she goes by her right.
        RoundLaw.Ways(0, -3, 2.5f, 3, Cart, Body, RoundLaw.Room, keep: 1, a, b);
        Assert.Equal(-1, a.Side);
        Assert.True(b.Count == 0 || b.Length - a.Length > RoundLaw.Stick);
    }

    [Fact]
    public void From_inside_its_box_there_is_no_way_round()
    {
        var a = new RoundWay();
        var b = new RoundWay();
        // She stands against it (her body in its box): a step aside is what helps (Detour).
        Assert.Equal(Round.Inside, RoundLaw.Ways(0.9f, 0, 0.9f, 4, Cart, Body, RoundLaw.Room, 0, a, b));
        // The leg's end in it: the same.
        Assert.Equal(Round.Inside, RoundLaw.Ways(0, -3, 0, 0.5f, Cart, Body, RoundLaw.Room, 0, a, b));
        Assert.Equal(0, a.Count);
    }

    [Fact]
    public void A_turned_box_is_gone_round_in_its_own_frame()
    {
        // The cart turned 30 degrees, off the origin; legs from all round it, through it.
        float t = (float)(Math.PI / 6);
        var box = new BodyBox(2, -1, (float)Math.Cos(t), (float)Math.Sin(t), 0.75f, 0.4f);
        var a = new RoundWay();
        var b = new RoundWay();
        int ways = 0;
        for (int k = 0; k < 16; k++)
        {
            double ang = k * Math.PI / 8;
            float ax = 2 + 3 * (float)Math.Cos(ang), az = -1 + 3 * (float)Math.Sin(ang);
            float bx = 2 - 3 * (float)Math.Cos(ang + 0.2), bz = -1 - 3 * (float)Math.Sin(ang + 0.2);
            var r = RoundLaw.Ways(ax, az, bx, bz, box, Body, RoundLaw.Room, 0, a, b);
            if (r != Round.Ways) continue;
            ways++;
            AssertWalkable(a, ax, az, bx, bz, box);
            if (b.Count > 0)
            {
                AssertWalkable(b, ax, az, bx, bz, box);
                Assert.Equal(-a.Side, b.Side);
                Assert.True(b.Length >= a.Length);
            }
        }
        Assert.True(ways >= 12, $"legs through it gone round: {ways}");
    }

    [Fact]
    public void No_way_round_is_said_once_while_she_stands_behind_the_cart()
    {
        var n = new RoundNotes();
        // Behind a cart in a truck's aisle: no free way, then against its box, again and again.
        Assert.Equal(RoundNotes.Say.NoWay, n.Next(found: false, noFreeWay: true, body: true));
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(RoundNotes.Say.Nothing, n.Next(found: false, noFreeWay: false, body: true));
            Assert.Equal(RoundNotes.Say.Nothing, n.Next(found: false, noFreeWay: true, body: true));
        }
        // A way round turns up: said once, then the way is clear and that is said.
        Assert.Equal(RoundNotes.Say.Round, n.Next(found: true, noFreeWay: false, body: true));
        Assert.Equal(RoundNotes.Say.Nothing, n.Next(found: true, noFreeWay: false, body: true));
        Assert.Equal(RoundNotes.Say.Clear, n.Next(found: false, noFreeWay: false, body: false));
        Assert.Equal(RoundNotes.Say.Nothing, n.Next(found: false, noFreeWay: false, body: false));
        // Held up again after it: said again.
        Assert.Equal(RoundNotes.Say.NoWay, n.Next(found: false, noFreeWay: true, body: true));
        // A new way (she stepped aside, set off anew): may be said again at once.
        n.Reset();
        Assert.Equal(RoundNotes.Say.NoWay, n.Next(found: false, noFreeWay: true, body: true));
    }

    [Fact]
    public void Corners_put_in_ahead_are_walked_first_and_taken_out_again()
    {
        var p = new PathCursor();
        p.Add(0, 0, 0);
        p.Add(0, 0, 5);
        p.Add(5, 0, 5);
        p.Advance(0, 0);
        Assert.True(p.Next(out _, out _, out float z0));
        Assert.Equal(5f, z0);

        // A cart on the leg: two corners round it, in order.
        p.Ahead(1, 0, 2);
        p.Ahead(1, 0, 3);
        Assert.True(p.Rounding);
        Assert.Equal(5, p.Count);
        p.Next(out float x, out _, out float z);
        Assert.Equal((1f, 2f), (x, z));
        Assert.False(p.Straight);

        // She reaches the first: the second is next.
        p.Advance(1, 2);
        p.Next(out x, out _, out z);
        Assert.Equal((1f, 3f), (x, z));

        // Looked at again (the cart moved): the corners go, passed and ahead; the path's own corner is next.
        p.Unround();
        Assert.False(p.Rounding);
        Assert.Equal(3, p.Count);
        p.Next(out x, out _, out z);
        Assert.Equal((0f, 5f), (x, z));
        // The way left is the path's own.
        Assert.Equal(5f + 5f, p.Remaining(0, 0), 3);
    }
}

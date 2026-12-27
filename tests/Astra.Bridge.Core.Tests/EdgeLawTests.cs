// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using Xunit;

/// <summary><see cref="EdgeLaw"/>: her picture reaches past the screen's edge, so that a camera stepping back or
/// turning finds her there, and costs no sharpness while the camera stands.</summary>
public class EdgeLawTests
{
    const int RingW = 1980, RingH = 1114;
    static readonly double TanY = Math.Tan(35 * Math.PI / 180), TanX = TanY * 16 / 9;

    static (double tx, double ty, int w, int h) Ask(int w, int h, int ringW, int ringH, double margin = EdgeLaw.Margin, double needed = 1)
    {
        double ty = TanY, tx = TanY * w / h;
        EdgeLaw.Widen(ref tx, ref ty, ref w, ref h, ringW, ringH, margin, needed);
        return (tx, ty, w, h);
    }

    [Fact]
    public void the_ring_asked_for_holds_the_margin()
    {
        Assert.Equal(RingW, EdgeLaw.Want(EdgeLaw.PlainWidth, EdgeLaw.Margin));
        Assert.Equal(RingH, EdgeLaw.Want(EdgeLaw.PlainHeight, EdgeLaw.Margin));
    }

    /// <summary>As many pixels to a degree as before, and whole pixels added on either side: at rest every pixel of
    /// hers is still a pixel of the screen.</summary>
    [Theory]
    [InlineData(1920, 1080, RingW, RingH)]
    [InlineData(1280, 720, RingW, RingH)]
    [InlineData(1600, 1200, RingW, RingH)]
    [InlineData(1920, 1080, 2560, 1440)]
    public void she_is_as_sharp_as_before(int w, int h, int ringW, int ringH)
    {
        var a = Ask(w, h, ringW, ringH);
        double fit = Math.Min(1, Math.Min(Math.Max(1920, ringW / (1 + EdgeLaw.Margin)) / w, Math.Max(1080, ringH / (1 + EdgeLaw.Margin)) / h));
        int bw = (int)Math.Round(w * fit), bh = (int)Math.Round(h * fit);
        Assert.Equal(0, (a.w - bw) % 2);
        Assert.Equal(0, (a.h - bh) % 2);
        Assert.InRange(a.w, bw * 1.028, ringW);
        Assert.InRange(a.h, bh * 1.028, ringH);
        Assert.Equal(TanY * w / h / bw, a.tx / a.w, 9);
        Assert.Equal(TanY / bh, a.ty / a.h, 9);
    }

    /// <summary>The engine draws her at w/h: the lens must have that very shape, or she is stretched.</summary>
    [Theory]
    [InlineData(1920, 1080, 1.0)]
    [InlineData(1366, 768, 1.0)]
    [InlineData(2580, 1080, 1.2)]
    [InlineData(608, 1080, 1.3)]
    public void the_lens_has_the_shape_of_the_picture(int w, int h, double needed)
    {
        var a = Ask(w, h, RingW, RingH, needed: needed);
        Assert.InRange(a.tx / a.ty / ((double)a.w / a.h), 0.998, 1.002);
        Assert.True(a.w <= RingW && a.h <= RingH);
    }

    /// <summary>Switched off, or no ring yet: the screen and nothing more, to the last digit.</summary>
    [Theory]
    [InlineData(0.0, RingW, 1.0)]
    [InlineData(0.0, RingW, 1.3)]
    [InlineData(-1.0, RingW, 1.3)]
    [InlineData(double.NaN, RingW, 1.3)]
    [InlineData(EdgeLaw.Margin, 0, 1.3)]
    public void off_is_off(double margin, int ringW, double needed)
    {
        var a = Ask(1920, 1080, ringW, RingH, margin, needed);
        Assert.Equal((TanY * 1920 / 1080, TanY, 1920, 1080), a);
    }

    /// <summary>An engine whose ring is no larger than before gives no margin at rest (she would lose sharpness
    /// for it), but still opens the lens while the camera moves.</summary>
    [Fact]
    public void an_engine_with_a_plain_ring_draws_as_before_until_the_camera_moves()
    {
        var still = Ask(1920, 1080, 1920, 1080);
        Assert.Equal((TanY * 1920 / 1080, TanY, 1920, 1080), still);
        var moving = Ask(1920, 1080, 1920, 1080, needed: 1.2);
        Assert.Equal((1920, 1080), (moving.w, moving.h));
        Assert.Equal(TanY * 1.2, moving.ty, 9);
    }

    [Fact]
    public void the_lens_opens_at_once_and_closes_slowly()
    {
        Assert.Equal(1.15, EdgeLaw.Needed(1, 1.1, 0.016), 9);
        Assert.Equal(EdgeLaw.Widest, EdgeLaw.Needed(1, 1.9, 0.016), 9);
        double n = EdgeLaw.Needed(1.2, 1, 0.1);
        Assert.InRange(n, 1.1, 1.19);
        for (int i = 0; i < 60; i++) n = EdgeLaw.Needed(n, 1, 0.016);
        Assert.Equal(1, n);
        // She sways, the head bobs: the lens stays, and her pixels are the screen's.
        Assert.Equal(1, EdgeLaw.Needed(1, 1.003, 0.016));
        // A camera that jumped, or one with no answer, opens nothing.
        Assert.Equal(1, EdgeLaw.Needed(1, 40, 0.016));
        Assert.Equal(1, EdgeLaw.Needed(1, double.PositiveInfinity, 0.016));
        Assert.Equal(1, EdgeLaw.Needed(1, double.NaN, 0.016));
    }

    /// <summary>The lens opens only for one who may be cut: near a side, or not in the picture yet.</summary>
    [Theory]
    [InlineData(900, 400, 300, 600, false)]
    [InlineData(900, 700, 300, 414, true)]
    [InlineData(0, 400, 300, 600, true)]
    [InlineData(1720, 400, 260, 600, true)]
    [InlineData(900, 10, 300, 600, true)]
    [InlineData(0, 0, 0, 0, true)]
    public void she_is_at_the_edge(int x, int y, int w, int h, bool at) => Assert.Equal(at, EdgeLaw.AtEdge(x, y, w, h, RingW, RingH));

    static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    static Reprojection.View Camera(double back, double yaw) => new Reprojection.View(new Vec3(0, 0, -back),
        new Vec3(Math.Cos(yaw), 0, -Math.Sin(yaw)), new Vec3(0, 1, 0), new Vec3(Math.Sin(yaw), 0, Math.Cos(yaw)));

    /// <summary>A camera moves for 0.6 s at 60 frames a second, and every frame is shown the picture of the
    /// camera <paramref name="late"/> frames earlier. By how much of the half screen the worst one, from frame <paramref name="from"/> on, fell short.</summary>
    static double Short(Func<double, double> back, Func<double, double> yaw, int late, double margin, int from = 0)
    {
        double needed = 1, worst = 0;
        var sent = new List<(Reprojection.View cam, double tx, double ty)>();
        for (int i = 0; i < 46; i++)
        {
            double t = Math.Max(0, (i - 10) / 60.0);
            var now = Camera(back(t), yaw(t));
            double tx = TanX, ty = TanY;
            int w = 1920, h = 1080;
            if (i > late)
            {
                // The picture on the screen is the one shown last frame.
                var last = sent[i - 1 - late].cam;
                bool rows = Reprojection.Rows(last, Vec3.Zero, now, Vec3.Zero, out var a0, out var a1, out var a2, out _);
                needed = EdgeLaw.Needed(needed, rows ? EdgeLaw.Reach(a0, a1, a2, -TanX, TanX, -TanY, TanY, TanX, TanY) : 1, 1 / 60.0);
            }
            EdgeLaw.Widen(ref tx, ref ty, ref w, ref h, RingW, RingH, margin, needed);
            sent.Add((now, tx, ty));
            if (i < late) continue;
            var then = sent[i - late];
            // Behind the camera by now: not drawn.
            if (!Reprojection.Rows(then.cam, Vec3.Zero, now, Vec3.Zero, out var r0, out var r1, out var r2, out _)) break;
            if (i >= from) worst = Math.Max(worst, EdgeLaw.Reach(r0, r1, r2, -TanX, TanX, -TanY, TanY, then.tx, then.ty) - 1);
        }
        return worst;
    }

    /// <summary>The player steps back from her, close by, gathering speed as a player does (0.1 s to a walk): her
    /// lower part was cut off by a straight line. Now not at all, a frame late; two frames late, less than a third of it,
    /// at the start.</summary>
    [Theory]
    [InlineData(1, 0.0)]
    [InlineData(2, 0.3)]
    public void a_step_back_from_her_hardly_cuts_her(int late, double left)
    {
        Func<double, double> back = t => 0.7 + (t < 0.1 ? 15 * t * t : 0.15 + 3 * (t - 0.1));
        double before = Short(back, _ => 0, late, 0);
        Assert.True(before > 0.04);
        Assert.True(Short(back, _ => 0, late, EdgeLaw.Margin) < 0.002 + left * before);
    }

    /// <summary>A brisk turn (120° a second, reached in 0.1 s): not cut a frame late, and for a few frames of its
    /// start, by less than a third of what it was, two frames late.</summary>
    [Theory]
    [InlineData(1, 0.0)]
    [InlineData(2, 0.3)]
    public void a_brisk_turn_hardly_cuts_her(int late, double left)
    {
        double full = 120 * Math.PI / 180;
        Func<double, double> yaw = t => t < 0.1 ? full * t * t * 5 : full * (t - 0.05);
        double before = Short(_ => 2, yaw, late, 0);
        Assert.True(before > 0.04);
        Assert.True(Short(_ => 2, yaw, late, EdgeLaw.Margin) < 0.002 + left * before);
    }

    /// <summary>A fast turn (250° a second) is past the margin on its first frames; once the lens has opened, it
    /// cuts nothing.</summary>
    [Fact]
    public void a_fast_turn_is_cut_on_its_first_frames_only()
    {
        Func<double, double> yaw = t => 250 * Math.PI / 180 * t;
        Assert.True(Short(_ => 2, yaw, 2, 0, from: 15) > 0.3);
        Assert.True(Short(_ => 2, yaw, 2, EdgeLaw.Margin, from: 15) < 0.002);
    }

    /// <summary>A screen whose projection is off its middle (a camera shift): the far edge is what counts.</summary>
    [Fact]
    public void the_reach_is_the_farthest_corners()
    {
        Vec3 x = new Vec3(1, 0, 0), y = new Vec3(0, 1, 0), z = new Vec3(0, 0, 1);
        Assert.Equal(1, EdgeLaw.Reach(x, y, z, -2, 2, -1, 1, 2, 1), 9);
        Assert.Equal(1.25, EdgeLaw.Reach(x, y, z, -1.5, 2.5, -1, 1, 2, 1), 9);
        Assert.Equal(double.PositiveInfinity, EdgeLaw.Reach(x, y, z * -1, -2, 2, -1, 1, 2, 1));
    }

    [Fact]
    public void the_hello_names_the_ring_only_when_one_is_wanted()
    {
        Assert.Equal("{\"t\":\"hello\",\"v\":1,\"client\":\"g\",\"want\":[2160,1216]}",
            Messages.Hello("g", null, null, null, null, null, false, null, null, null, 2160, 1216));
        Assert.Equal(Messages.Hello("g", null), Messages.Hello("g", null, null, null, null, null, false, null, null, null, 0, 1216));
    }
}

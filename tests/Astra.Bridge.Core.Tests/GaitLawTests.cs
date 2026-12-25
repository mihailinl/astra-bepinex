// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="GaitLaw"/>: her gait sets off gently, stops quicker, turns at speed in an arc and never
/// runs past the speed she wants (she went from a stand to MaxSpeed in 0.7 s).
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

    // Taken over: the stride a brain takes her in from another (she stopped dead and set off again).
    static bool Take(float lx, float lz, float bx, float bz, out float heading, out float speed,
        float top = 7, int frames = 1, float seconds = 1f / 60) =>
        GaitLaw.Taken(lx, lz, bx, bz, top, frames, seconds, out heading, out speed);

    [Fact]
    public void A_steady_walk_is_taken_over_as_it_goes()
    {
        Assert.True(Take(0, 3, 0, 3.05f, out float heading, out float speed));
        Assert.Equal(3f, speed, 4);
        Assert.Equal(Math.PI / 2, heading, 4);
    }

    [Fact]
    public void A_placement_in_one_frame_is_no_stride()
    {
        // A jump of 0.3 m in a frame (18 units/s) after a walk at 3: the walk's speed, never the jump's.
        Assert.True(Take(18, 0, 3, 0, out _, out float speed));
        Assert.Equal(3f, speed, 4);
        // ...and from standing: she stands.
        Assert.False(Take(18, 0, 0, 0, out _, out speed));
        Assert.Equal(0f, speed);
    }

    [Fact]
    public void Two_frames_that_part_are_no_stride()
    {
        Assert.False(Take(0, 3, 3, 0, out _, out _));             // a right angle between frames
        Assert.False(Take(-3, 0, 3, 0, out _, out _));            // straight back
        Assert.True(Take(3, 2.5f, 3, 0, out _, out _));           // 40°: a turn in her arc
    }

    [Fact]
    public void After_a_long_gap_she_stands()
    {
        // A menu, a pause, a load: the last move is old, whatever it was.
        Assert.False(Take(0, 3, 0, 3, out _, out _, frames: 4));
        Assert.False(Take(0, 3, 0, 3, out _, out _, seconds: 0.3f));
        Assert.False(Take(0, 3, 0, 3, out _, out _, frames: 0));
        Assert.False(Take(0, 3, 0, 3, out _, out _, seconds: float.NaN));
        Assert.True(Take(0, 3, 0, 3, out _, out _, frames: 3, seconds: 0.2f));
    }

    [Fact]
    public void A_stride_taken_over_is_never_past_her_top_nor_a_run_nor_anything_but_a_number()
    {
        Assert.True(Take(12, 0, 12, 0, out _, out float speed, top: 2));
        Assert.Equal(GaitLaw.TakeTop * 2, speed, 4);
        Assert.True(Take(12, 0, 12, 0, out _, out speed, top: 7));
        Assert.Equal(GaitLaw.Top, speed, 4);
        Assert.False(Take(float.NaN, 0, 3, 0, out _, out speed));
        Assert.False(Take(float.PositiveInfinity, 0, 3, 0, out _, out speed));
        Assert.False(Take(3, 0, 3, 0, out _, out speed, top: 0));
        Assert.False(Take(0.01f, 0, 0.01f, 0, out _, out speed)); // standing, give or take a jitter
        Assert.Equal(0f, speed);
    }

    // A brain's leap as PEAK flies her (MountainBrain.Fly): over the ground at a steady speed, in the air until
    // its last frame, then handed back (f.Default.Step). The log the driver keeps of it, and the stride taken
    // over the frame after.
    static bool TakeAfterLeap(float metres, bool logTheAir, out float speed)
    {
        float duration = Math.Clamp(0.45f + metres * 0.06f, 0.6f, 1.6f);
        var log = new StrideLog();
        int frame = 1000;
        float time = 100, t = 0, x = 0;
        while (t < 1)
        {
            frame++;
            time += Dt;
            t = Math.Min(1, t + Dt / duration);
            float nx = metres * t;
            log.Record(frame, time, nx - x, 0, Dt, cut: false, airborne: logTheAir && t < 1);
            x = nx;
        }
        return log.Take(top: 7, now: frame + 1, realNow: time + Dt, out _, out speed);
    }

    [Fact]
    public void A_leap_hands_her_back_standing_not_gliding_on()
    {
        // 14 m in 1.29 s (10.9 m/s over the ground): its frames are in the air, so there is no stride.
        Assert.False(TakeAfterLeap(14, logTheAir: true, out float speed));
        Assert.Equal(0f, speed);
        // Had the air counted, she took over at the cap and halted from it...
        Assert.True(TakeAfterLeap(14, logTheAir: false, out speed));
        Assert.Equal(GaitLaw.Top, speed, 4);
    }

    [Fact]
    public void From_the_fastest_stride_taken_over_she_halts_in_a_couple_of_units()
    {
        // The cap: a run. From it, a halt of about two units...
        Assert.True(Take(12, 0, 12, 0, out _, out float speed, top: 7));
        var run = Halt(speed);
        Assert.InRange(run.went, 1.2f, 2.5f);
        // ...where from 1.25 × PEAK's MaxSpeed 7 it went on for nearly ten, off the ledge she was to stand on.
        Assert.True(Halt(GaitLaw.TakeTop * 7).went > 8f);
        TestContext.Current.TestOutputHelper?.WriteLine($"halt from {speed}: {run.went:0.00} in {run.took:0.00} s; from {GaitLaw.TakeTop * 7}: {Halt(GaitLaw.TakeTop * 7).went:0.0}");
    }

    [Fact]
    public void The_log_keeps_no_stride_across_a_cut_a_missed_frame_or_the_air()
    {
        var log = new StrideLog();
        log.Record(10, 1.00f, 0.05f, 0, Dt, false, false);
        log.Record(11, 1.02f, 0.05f, 0, Dt, false, false);
        Assert.True(log.Take(7, 12, 1.03f, out float heading, out float speed));
        Assert.Equal(3f, speed, 3);
        Assert.Equal(0f, heading, 4);
        // A cut (a teleport, a carrier switched) the last frame: she stands.
        log.Record(12, 1.04f, 0.05f, 0, Dt, cut: true, airborne: false);
        Assert.False(log.Take(7, 13, 1.05f, out _, out _));
        // A frame the driver did not measure in between: the one before it is no part of her stride.
        log.Record(14, 1.08f, 0.05f, 0, Dt, false, false);
        log.Record(16, 1.12f, 0.05f, 0, Dt, false, false);
        Assert.False(log.Take(7, 17, 1.13f, out _, out _));
        // Landing from the air: the first frame on the ground is not yet a stride.
        log.Record(17, 1.14f, 0.05f, 0, Dt, false, airborne: true);
        log.Record(18, 1.16f, 0.05f, 0, Dt, false, false);
        Assert.False(log.Take(7, 19, 1.17f, out _, out _));
        log.Record(19, 1.18f, 0.05f, 0, Dt, false, false);
        Assert.True(log.Take(7, 20, 1.19f, out _, out _));
        // Not a number: no stride.
        log.Record(20, 1.20f, float.NaN, 0, Dt, false, false);
        Assert.False(log.Take(7, 21, 1.21f, out _, out _));
    }

    // A halt from a speed (and a starting change): how far she went, how long it took, the hardest brake.
    static (float went, float took, float hardest, float fastest) Halt(float speed, float change = 0)
    {
        float went = 0, hardest = 0, fastest = speed;
        int frames = 0;
        while (speed > 0 && frames < 600)
        {
            float was = speed;
            GaitLaw.Halt(ref speed, ref change, Dt);
            Assert.True(speed >= 0);
            hardest = Math.Max(hardest, (was - speed) / Dt);
            fastest = Math.Max(fastest, speed);
            went += speed * Dt;
            frames++;
        }
        return (went, frames * Dt, hardest, fastest);
    }

    [Fact]
    public void A_halt_is_a_person_stopping_not_a_dead_stop_nor_a_slide()
    {
        // From a jog taken over at 3: a step or three, under a second.
        Assert.True(Take(0, 3, 0, 3, out _, out float speed));
        var jog = Halt(speed);
        Assert.InRange(jog.went, 0.9f, 1.8f);
        Assert.InRange(jog.took, 0.5f, 1.1f);
        // From a walk: about a step.
        var walk = Halt(1.4f);
        Assert.InRange(walk.went, 0.2f, 0.6f);
        Assert.InRange(walk.took, 0.25f, 0.7f);
        // Never harder than her gait's brake (a dead stop is infinitely hard)...
        Assert.True(jog.hardest <= GaitLaw.Brake + 1e-3f, $"braked at {jog.hardest}");
        // ...and Step wanting to stand slid on for twice as far.
        var slide = new Walker { Speed = 3 };
        float slid = 0;
        for (int i = 0; i < 600 && slide.Speed > 0; i++)
        {
            slide.Step(0, 0);
            slid += slide.Speed * Dt;
        }
        Assert.True(slid > 1.4f * jog.went, $"halt {jog.went}, step's stop {slid}");
    }

    [Fact]
    public void A_halt_never_pushes_her_on_and_ends_standing()
    {
        // Taken over while speeding up: the push is dropped at once, she only slows.
        var h = Halt(2, change: 3);
        Assert.Equal(2f, h.fastest);
        // The brake comes in (no jolt in her first frame), as her stop in Step does.
        float speed = 2, change = 0;
        GaitLaw.Halt(ref speed, ref change, Dt);
        Assert.True(2 - speed < 0.5f * GaitLaw.Brake * Dt, $"first frame braked at {(2 - speed) / Dt}");
        speed = float.NaN;
        change = 0;
        GaitLaw.Halt(ref speed, ref change, Dt);
        Assert.Equal(0f, speed);
        Assert.Equal(0f, change);
    }

    /// <summary>
    /// She walks straight at a person who stands <paramref name="start"/> units off, at <paramref name="speed"/>
    /// to the last (a follower that slows late: the worst), and halts as the follower does (HaltBefore, then
    /// HaltShort); inside their personal space past SpaceGive her step toward them is taken off, as the follower
    /// takes it off. Where she stands, the hardest she braked (units/s²), and the speed a step was taken off at
    /// (0: none). <paramref name="brace"/> false: no halt before it, the floor at the edge (as it was).
    /// </summary>
    static (float stands, float hardest, float cut, float took) Approach(float start, float speed, float keep, bool brace = true)
    {
        float at = start, change = 0, hardest = 0, cut = 0;
        float floor = keep - (brace ? GaitLaw.SpaceGive : 0);
        bool bracing = false;
        int frames = 0;
        for (; frames < 1200 && speed > 0; frames++)
        {
            float room = at - keep, before = speed;
            if (brace && !bracing && GaitLaw.HaltBefore(speed, change, speed, room, Dt)) bracing = true;
            if (bracing) GaitLaw.HaltShort(ref speed, ref change, speed, room, Dt);
            if (at < floor && speed > 0)
            {
                cut = Math.Max(cut, speed);
                speed = 0;
            }
            // (the last frame's snap to a stand from under StopSnap + a frame's brake is no brake)
            if (speed > 0) hardest = Math.Max(hardest, (before - speed) / Dt);
            at -= speed * Dt;
        }
        return (at, hardest, cut, frames * Dt);
    }

    [Fact]
    public void Coming_up_to_you_fast_she_halts_in_time_to_stand_at_your_personal_space_never_stopped_dead_at_it()
    {
        const float keep = 1.6f;
        int played = 0;
        foreach (float speed in new[] { 1.5f, 2f, 2.5f, 3f, 3.5f, 4f })
        foreach (float start in new[] { 3f, 4f, 6f, 10f })
        {
            if (start < keep + GaitLaw.HaltDistance(speed, 0) + 0.05f) continue; // nearer: the next test
            played++;
            var a = Approach(start, speed, keep);
            Assert.True(a.cut == 0, $"from {speed} at {start}: a step taken off at {a.cut}");
            Assert.InRange(a.stands, keep - 0.05f, keep + 0.2f);
            Assert.True(a.hardest <= GaitLaw.Brake + 1e-3f, $"from {speed} at {start}: braked at {a.hardest}");
            // As it was: she walked on to its edge and was stopped dead there.
            var old = Approach(start, speed, keep, brace: false);
            Assert.True(old.cut >= speed - 1e-3f, $"from {speed} at {start}: the old stop cut {old.cut}");
        }
        Assert.True(played >= 16, $"{played} approaches");
    }

    [Fact]
    public void Halted_at_the_edge_of_your_personal_space_still_walking_she_stops_within_a_stride_not_in_a_frame()
    {
        // A brain hands her a halt 0.1 units outside it (R.E.P.O.'s truck: at 1.7 of 1.6, at 2.2 units/s).
        const float keep = 1.6f;
        foreach (float speed in new[] { 1.5f, 2.2f, 3f })
        {
            var a = Approach(keep + 0.1f, speed, keep);
            TestContext.Current.TestOutputHelper?.WriteLine($"from {speed}: stands {a.stands:0.00} in {a.took:0.00} s, braked at {a.hardest:0.0}, cut {a.cut:0.00}");
            Assert.True(a.hardest <= GaitLaw.HardBrake + 1e-3f, $"from {speed}: braked at {a.hardest}");
            Assert.True(a.took >= 0.15f, $"from {speed}: stood in {a.took} s");
            Assert.True(a.cut < 0.5f, $"from {speed}: a step taken off at {a.cut}");
            Assert.True(a.stands >= keep - GaitLaw.SpaceGive - 0.02f, $"from {speed}: stands {a.stands}");
        }
        // Not nearing (closing 0): a halt as ever.
        float s1 = 2, c1 = 0, s2 = 2, c2 = 0;
        GaitLaw.HaltShort(ref s1, ref c1, 0, 0.1f, Dt);
        GaitLaw.Halt(ref s2, ref c2, Dt);
        Assert.Equal(s2, s1);
        Assert.False(GaitLaw.HaltBefore(3, 0, 0, 0.1f, Dt));
        Assert.False(GaitLaw.HaltBefore(3, 0, float.NaN, 0.1f, Dt));
    }

    /// <summary>
    /// She runs at <paramref name="speed"/> along a line that passes <paramref name="miss"/> units from a person
    /// who stands, from <paramref name="start"/> units before its nearest point, and halts as the follower does:
    /// she braces when HaltBefore says so and keeps to it until she stands or no longer nears them, else runs
    /// on at her speed. <paramref name="line"/> false: what she nears taken as the part of her speed toward them
    /// (as it was). How many times she braced, whether a brace ended with her still going (she braked and went
    /// on), the nearest she came, where she stands (her distance when she stopped, or -1), a step taken off.
    /// </summary>
    static (int braced, bool wentOn, float nearest, float stands, float hardest, float cut) Pass(
        float start, float miss, float speed, float keep, bool line = true)
    {
        float x = -start, z = miss, change = 0, hardest = 0, cut = 0, nearest = float.MaxValue;
        bool bracing = false, wentOn = false;
        int braced = 0;
        for (int frame = 0; frame < 1200 && speed > 0 && x < start; frame++)
        {
            float d = (float)Math.Sqrt(x * x + z * z), closing, room;
            if (line) GaitLaw.Ahead(x, z, speed, 0, keep, out closing, out room);
            else
            {
                closing = speed * -x / d;
                room = d - keep;
            }
            if (bracing && closing <= 0.05f && closing < 0.5f * speed)
            {
                bracing = false;
                wentOn = true;
            }
            if (!bracing && GaitLaw.HaltBefore(speed, change, closing, room, Dt))
            {
                bracing = true;
                braced++;
            }
            float before = speed;
            if (bracing) GaitLaw.HaltShort(ref speed, ref change, Math.Max(0, closing), room, Dt);
            else change = 0;
            if (d < keep - GaitLaw.SpaceGive && -x > 0 && speed > 0)
            {
                cut = Math.Max(cut, speed);
                speed = 0;
            }
            if (speed > 0) hardest = Math.Max(hardest, (before - speed) / Dt);
            x += speed * Dt;
            nearest = Math.Min(nearest, (float)Math.Sqrt(x * x + z * z));
        }
        return (braced, wentOn, nearest, speed > 0 ? -1 : (float)Math.Sqrt(x * x + z * z), hardest, cut);
    }

    [Fact]
    public void Running_past_you_at_a_slant_she_brakes_only_when_her_line_goes_into_your_personal_space()
    {
        const float keep = 1.6f;
        int wentOnBefore = 0, played = 0;
        foreach (float speed in new[] { 1.5f, 2.2f, 3f, 3.5f, 4f })
        foreach (float start in new[] { 4f, 6f, 10f })
        {
            // Her line passes by outside it (she walked beside you, you stopped): no brake, she runs on.
            foreach (float miss in new[] { keep + 0.05f, 2f, 2.5f })
            {
                played++;
                var a = Pass(start, miss, speed, keep);
                Assert.True(a.braced == 0, $"from {speed} at {start}, {miss} by: braced {a.braced}");
                Assert.True(a.cut == 0 && a.stands < 0, $"from {speed} at {start}, {miss} by: stopped");
                if (Pass(start, miss, speed, keep, line: false).wentOn) wentOnBefore++;
            }
            // Her line goes into it: she halts once, to stand at its edge, and does not go on.
            foreach (float miss in new[] { 0.4f, 0.9f, 1.3f })
            {
                if (start < GaitLaw.HaltDistance(speed, 0) + keep + 0.05f) continue;
                played++;
                var a = Pass(start, miss, speed, keep);
                Assert.True(a.braced == 1 && !a.wentOn, $"from {speed} at {start}, {miss} by: braced {a.braced}, went on {a.wentOn}");
                Assert.True(a.cut == 0, $"from {speed} at {start}, {miss} by: a step taken off at {a.cut}");
                Assert.InRange(a.stands, keep - 0.05f, keep + 0.2f);
                Assert.True(a.hardest <= GaitLaw.Brake + 1e-3f, $"from {speed} at {start}, {miss} by: braked at {a.hardest}");
            }
        }
        // As it was: running past you she braked for it, and once by you went on.
        TestContext.Current.TestOutputHelper?.WriteLine($"{played} passes; braked and went on before: {wentOnBefore}");
        Assert.True(wentOnBefore >= 10, $"braked and went on before: {wentOnBefore}");
        // Head on it is as before: her whole speed, straight to its edge.
        GaitLaw.Ahead(-5, 0, 3, 0, keep, out float c, out float r);
        Assert.Equal(3f, c, 4);
        Assert.Equal(5 - keep, r, 4);
        // Inside it, the part toward you; going away, nothing.
        GaitLaw.Ahead(-1, 0.5f, 2, 0, keep, out c, out r);
        Assert.True(c > 0 && c < 2 && r < 0);
        GaitLaw.Ahead(-5, 0, -3, 0, keep, out c, out _);
        Assert.Equal(0f, c);
        GaitLaw.Ahead(float.NaN, 0, 3, 0, keep, out c, out _);
        Assert.Equal(0f, c);
    }

    [Fact]
    public void No_gait_goes_past_her_run_whatever_pace_a_brain_asks()
    {
        // A fight's pace (Valheim: 5), the game's MaxSpeed (7), a car's (10): she runs at her run at most.
        foreach (float pace in new[] { 5f, 7f, 10f })
        {
            float heading = 0, speed = 0, change = 0, top = 0;
            for (int i = 0; i < 600; i++)
            {
                GaitLaw.Step(ref heading, ref speed, ref change, pace, 0, Dt);
                top = Math.Max(top, speed);
            }
            Assert.True(top <= GaitLaw.Top + 1e-4f, $"asked {pace}: ran {top}");
            Assert.True(top >= GaitLaw.Top - 0.01f, $"asked {pace}: only {top}");
        }
        // Faster than it already (her size shrank under her): she eases down to it, never up.
        float h = 0, sp = 6.6f, c = 0, was = sp;
        for (int i = 0; i < 300; i++)
        {
            GaitLaw.Step(ref h, ref sp, ref c, 8, 0, Dt);
            Assert.True(sp <= was + 1e-4f, $"from 6.6: up to {sp}");
            was = sp;
        }
        Assert.True(sp <= GaitLaw.Top + 0.01f, $"from 6.6: {sp}");
        // Her run scales with her height, and the game's top is the top when it is lower.
        Assert.Equal(GaitLaw.RunTop, GaitLaw.TopFor(1, 7), 4);
        Assert.Equal(GaitLaw.RunTop * 1.042f, GaitLaw.TopFor(1.042f, 7), 4);
        Assert.Equal(3f, GaitLaw.TopFor(1.3f, 3), 4);
        Assert.Equal(GaitLaw.RunTop, GaitLaw.TopFor(float.NaN, 7), 4);
        Assert.Equal(GaitLaw.RunTop, GaitLaw.TopFor(0, 7), 4);
        Assert.Equal(GaitLaw.RunTop, GaitLaw.TopFor(float.PositiveInfinity, float.NaN), 4);
        Assert.Equal(GaitLaw.RunTop * 2, GaitLaw.TopFor(2, 0), 4);
    }

    [Fact]
    public void A_smaller_her_is_slower_and_a_bigger_one_steps_rarer()
    {
        // How often she steps goes as her speed over her size.
        Assert.Equal(1f, GaitLaw.PaceAt(1), 4);
        foreach (float size in new[] { 0.5f, 0.75f }) Assert.Equal(1f, GaitLaw.PaceAt(size) / size, 4);
        foreach (float size in new[] { 1.5f, 2f })
        {
            Assert.True(GaitLaw.PaceAt(size) > 1, $"at {size} no faster");
            Assert.True(GaitLaw.PaceAt(size) / size < 0.9f, $"at {size} steps as often");
        }
        foreach (float none in new[] { 0f, -1f, float.NaN, float.PositiveInfinity }) Assert.Equal(1f, GaitLaw.PaceAt(none), 4);
    }

    [Fact]
    public void After_a_sprinting_player_she_falls_behind_at_her_run_and_catches_up_at_it()
    {
        // You sprint off (R.E.P.O.: 5 units/s) for 6 s with her beside you, then stand. She goes at your pace and
        // a catch-up behind her place (the follower's: up to 0.6 + 25 % of your pace + 0.06 per unit past 3, 2 at
        // most), and once you stand walks up (1.2 + 0.35 per unit past 1, 3.8 at most) to 2.5 off.
        const float run = 5f, keep = 2.5f;
        float you = 0, her = 0, heading = 0, speed = 0, change = 0, top = 0, behindAtStop = 0, t = 0;
        float caughtUpIn = -1;
        for (int i = 0; i < 60 * 30; i++, t += Dt)
        {
            bool sprinting = t < 6;
            if (sprinting) you += run * Dt;
            float gap = you - her, want;
            if (sprinting)
            {
                float most = Math.Min(2f, 0.6f + 0.25f * run + 0.06f * Math.Max(0, gap - 3f));
                want = Math.Min(run + Math.Min(gap * 0.5f, most), GaitLaw.Top);
                // As it was: never faster than MaxSpeed 7, or a little faster than you: 6.3 behind you.
                if (gap > 3) Assert.True(Math.Max(7f, Math.Min(run + 1f, 8.75f)) >= 6.3f - 1e-3f
                    && run + Math.Min(gap * 0.5f, most) >= 6.3f - 1e-3f);
            }
            else
            {
                if (behindAtStop == 0) behindAtStop = gap;
                float left = gap - keep;
                if (left <= 0.05f && caughtUpIn < 0) caughtUpIn = t - 6;
                want = left <= 0 ? 0 : Math.Min(StandLaw.WalkUp(left, 1), GaitLaw.ArriveSpeed(speed, left) + 0.3f);
            }
            GaitLaw.Step(ref heading, ref speed, ref change, want, 0, Dt);
            her += speed * Dt;
            top = Math.Max(top, speed);
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"top {top:0.00}, {behindAtStop:0.0} behind when you stood, by you {caughtUpIn:0.0} s later");
        Assert.True(top <= GaitLaw.Top + 1e-4f, $"ran {top}");
        // She fell behind (a sprint is faster than her run)...
        Assert.True(behindAtStop >= 4f, $"{behindAtStop} behind");
        // ...and came up to you at a run's pace, not lost.
        Assert.InRange(caughtUpIn, 0.5f, 8f);
    }

    /// <summary>How long the follower takes to see you stand: a sample of your pace (its SampleEvery).</summary>
    const float React = 0.15f;

    [Fact]
    public void Beside_you_nothing_holds_her_back_and_behind_you_she_nears_you_only_as_fast_as_she_can_stop()
    {
        const float keep = 1.6f;
        // Her place beside you as you walk (the follower's: 50° to 105° off your heading, 1.15 of KeepDistance
        // off at least) at your pace: her line never goes into your personal space — nothing to hold back.
        foreach (float deg in new[] { 50f, 70f, 90f, 105f })
        foreach (float off in new[] { keep * 1.15f, 2.5f, 3.5f })
        foreach (float pace in new[] { 1f, 2f, 4f })
        {
            float a = deg * (float)Math.PI / 180;
            GaitLaw.Ahead(off * (float)Math.Cos(a), off * (float)Math.Sin(a), pace, 0, keep, out float closing, out _);
            Assert.True(closing == 0, $"beside you at {deg}°, {off} off: closing {closing}");
        }
        // Nearing you: from her top a halt seen React late stands her at your personal space's edge; the more
        // room, the faster; none at its edge or in it, nor from no number.
        float last = 0;
        for (float room = 0.05f; room <= 3f; room += 0.05f)
        {
            float top = GaitLaw.NearingTop(room, 0, 0, React);
            Assert.True(GaitLaw.HaltDistance(top, 0) + top * React <= room + 1e-3f, $"{room}: {top}");
            Assert.True(top >= last, $"{room}: {top} under {last}");
            last = top;
        }
        Assert.Equal(0, GaitLaw.NearingTop(0, 2, 2, React));
        Assert.Equal(0, GaitLaw.NearingTop(-1, 2, 3, React));
        Assert.Equal(0, GaitLaw.NearingTop(float.NaN, float.NaN, float.NaN, React));
        Assert.True(GaitLaw.NearingTop(float.PositiveInfinity, 2, 3, float.NaN) >= GaitLaw.Top);
    }

    /// <summary>
    /// You walk at <paramref name="pace"/> and she catches you up from straight behind, <paramref name="start"/>
    /// off at <paramref name="speed"/>, at the follower's catch-up (as in
    /// After_a_sprinting_player_she_falls_behind_at_her_run_and_catches_up_at_it), nearing you no faster than
    /// <see cref="GaitLaw.NearingTop"/> when <paramref name="governed"/>. You stand at once when she is
    /// <paramref name="standAt"/> behind, or after 12 s. Your pace as she sees it: a sample every 0.15 s, 0.6 of it
    /// taken in, eased over 0.35 s for her own pace; under 0.8 you stand for her, and she halts as the follower does
    /// (HaltBefore, HaltShort; standing about within 0.5 of her place 2 off, a halt too), her step into your personal
    /// space past SpaceGive taken off (cut).
    /// </summary>
    static (float nearest, float hardest, float cut, float gap, float slowest, float drift) Behind(
        float pace, float start, float speed, float standAt, bool governed)
    {
        const float keep = 1.6f, place = 2f;
        float you = start, her = 0, heading = 0, change = 0, t = 0;
        float sampleAt = you, sampleAge = 0, seen = pace, eased = pace;
        float nearest = float.MaxValue, hardest = 0, cut = 0, gap = 0, slowest = float.MaxValue, upWith = -1;
        float closest = float.MaxValue, drift = 0;
        bool standing = false, bracing = false;
        for (int i = 0; i < 60 * 30; i++, t += Dt)
        {
            if (!standing && (you - her <= standAt || t >= 12))
            {
                standing = true;
                gap = you - her;
            }
            if (!standing) you += pace * Dt;
            sampleAge += Dt;
            if (sampleAge >= 0.15f)
            {
                seen += ((you - sampleAt) / sampleAge - seen) * 0.6f;
                sampleAt = you;
                sampleAge = 0;
            }
            eased += (seen - eased) * (1 - (float)Math.Exp(-Dt / 0.35f));
            float apart = you - her, room = apart - keep, before = speed;
            if (seen >= 0.8f)
            {
                float most = Math.Min(2f, 0.6f + 0.25f * eased + 0.06f * Math.Max(0, apart - 3f));
                float want = Math.Max(0, eased + Math.Min(apart * 0.5f, most));
                // Straight behind you her line goes into your personal space: all of her speed nears you.
                if (governed) want = Math.Min(want, GaitLaw.NearingTop(room, eased, speed, React));
                GaitLaw.Step(ref heading, ref speed, ref change, Math.Min(want, GaitLaw.Top), 0, Dt);
                // Once up with you (at your pace), she never drops behind it while you walk on.
                if (!standing && upWith < 0 && speed >= pace) upWith = t;
                if (!standing && upWith >= 0 && t > upWith + 1) slowest = Math.Min(slowest, speed);
                // ...nor falls back from you: how much further off she got than she had been.
                if (!standing && upWith >= 0)
                {
                    closest = Math.Min(closest, apart);
                    drift = Math.Max(drift, apart - closest);
                }
            }
            else
            {
                if (!bracing && GaitLaw.HaltBefore(speed, change, speed, room, Dt)) bracing = true;
                if (bracing || apart <= place + 0.5f) GaitLaw.HaltShort(ref speed, ref change, speed, room, Dt);
                else
                {
                    float left = apart - place - 0.5f;
                    float want = Math.Min(StandLaw.WalkUp(left, 1), GaitLaw.ArriveSpeed(speed, left) + 0.3f);
                    GaitLaw.Step(ref heading, ref speed, ref change, want, 0, Dt);
                }
            }
            if (apart < keep - GaitLaw.SpaceGive && speed > 0)
            {
                cut = Math.Max(cut, speed);
                speed = 0;
            }
            if (speed > 0) hardest = Math.Max(hardest, (before - speed) / Dt);
            her += speed * Dt;
            if (standing) nearest = Math.Min(nearest, you - her);
        }
        return (nearest, hardest, cut, gap, slowest, drift);
    }

    [Fact]
    public void Catching_you_up_from_behind_as_you_walk_she_can_always_stop_short_of_you_when_you_stand()
    {
        // R.E.P.O.: you walked at 2, she came up behind you at 3.2 and was 2.3 off when you stood: from 3.2 to a
        // stand in half a second, at 1.2 off. Now she nears you no faster than she stops from at the edge of your
        // personal space: straight behind you she keeps the room to, at your pace.
        const float keep = 1.6f;
        int played = 0;
        var wrong = new System.Collections.Generic.List<string>();
        foreach (float pace in new[] { 1.4f, 2f, 2.6f })
        foreach (float standAt in new[] { 2.3f, 2.6f, 3f, 4f })
        foreach (float start in new[] { 6f, 9f })
        {
            played++;
            var b = Behind(pace, start, 3f, standAt, governed: true);
            string seen = $"you {pace}, from {start}, standing at {standAt}: she was {b.gap:0.00} off, stood {b.nearest:0.00} off, "
                + $"braked at {b.hardest:0.0} at most, walking with you at {b.slowest:0.00} at least, fell back {b.drift:0.00}";
            TestContext.Current.TestOutputHelper?.WriteLine(seen);
            if (b.cut > 0 || b.nearest < keep - GaitLaw.SpaceGive || b.hardest > GaitLaw.Brake + 1e-3f
                || b.slowest < pace - 0.05f || b.drift > 0.1f) wrong.Add(seen);
        }
        Assert.True(played >= 24);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        // As it was: at 3 behind you at 2.3 when you stood, she stopped hard, at the floor of your personal space.
        var old = Behind(2f, 6f, 3f, 2.3f, governed: false);
        TestContext.Current.TestOutputHelper?.WriteLine($"as it was: {old.gap:0.00} off, nearest {old.nearest:0.00}, hardest {old.hardest:0.0}, cut {old.cut:0.00}");
        Assert.True(old.hardest > GaitLaw.Brake + 1f || old.cut > 0 || old.nearest < keep - GaitLaw.SpaceGive + 0.05f,
            $"the old catch-up stood at {old.nearest}, braking at {old.hardest}");
    }
}

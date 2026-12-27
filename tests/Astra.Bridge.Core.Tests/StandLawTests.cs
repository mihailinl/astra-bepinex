// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="StandLaw"/>: standing about, she turns to you past a threshold and all the way round, and a stroll
/// due just after such a turn waits until she has looked at you a moment, so that the turn to you and the stroll
/// off are never one long spin.
/// </summary>
public class StandLawTests
{
    const float Dt = 1f / 60;
    const float Deg = (float)(Math.PI / 180);
    const float SetOff = 0.05f, StrollPace = 1.5f;

    /// <summary>Her stand played through frame by frame as the stock follower plays it (Follower.Step: its Idle,
    /// then her gait, then her facing): you stand <paramref name="youAt"/> radians off her facing; a stroll is due
    /// in <paramref name="strollDueIn"/> seconds toward <paramref name="strollTo"/>, waiting by StandLaw.StrollWait
    /// unless <paramref name="wait"/> is off (the follower before it); she sets off from the way she faces by her
    /// gait (GaitLaw.Step: on the spot first) and faces where it heads; standing, she turns to you by
    /// StandLaw.Turning, 3.5 rad/s near you and 4.7 farther. Each frame's turn of her facing, radians, signed.</summary>
    static (List<float> turns, float setOffAt, float heading) PlayStand(float youAt, bool near, float strollDueIn,
        float strollTo, float seconds = 4f, bool wait = true)
    {
        var turns = new List<float>();
        float facing = 0, heading = 0, speed = 0, change = 0, sinceTurned = 99, idleLeft = strollDueIn, setOffAt = -1;
        bool turning = false, strolling = false;
        for (int i = 1; i <= seconds / Dt; i++)
        {
            if (!strolling && (idleLeft -= Dt) <= 0)
            {
                float w = wait ? StandLaw.StrollWait(sinceTurned) : 0;
                if (w > 0) idleLeft = w;
                else
                {
                    strolling = true;
                    setOffAt = i * Dt;
                }
            }
            float wantX = strolling ? (float)Math.Cos(strollTo) * StrollPace : 0;
            float wantZ = strolling ? (float)Math.Sin(strollTo) * StrollPace : 0;
            float wantFlat = strolling ? StrollPace : 0;
            if (speed < 0.05f && wantFlat <= SetOff) heading = facing;
            GaitLaw.Step(ref heading, ref speed, ref change, wantX, wantZ, Dt);
            bool settingOff = speed <= 0.3f && wantFlat > SetOff;
            float face = speed > 0.3f || settingOff ? heading : youAt;
            float off = GaitLaw.Wrap(face - facing);
            if (speed > 0.3f || settingOff) turning = false;
            else turning = StandLaw.Turning(turning, Math.Abs(off) / Deg, near, lookingAround: false);
            sinceTurned = turning ? 0 : sinceTurned + Dt;
            float turn = 0;
            if (speed > 0.3f || settingOff || turning)
            {
                float rate = (near ? 3.5f : 4.7f) * Dt;
                turn = Math.Clamp(off, -rate, rate);
                facing += turn;
            }
            turns.Add(turn);
        }
        return (turns, setOffAt, heading);
    }

    /// <summary>Her longest turn one way round, degrees: frames turning the same way, a stand of under
    /// <paramref name="still"/> seconds within it (a turn to you and a stroll off the moment after are one spin to
    /// the eye).</summary>
    static float LongestOneWay(List<float> turns, float still = 0.5f)
    {
        float longest = 0, run = 0;
        int sign = 0, stood = 0;
        foreach (float t in turns)
        {
            if (Math.Abs(t) < 1e-6f)
            {
                if (++stood * Dt >= still) run = sign = 0;
                continue;
            }
            stood = 0;
            int s = Math.Sign(t);
            if (s != sign) run = 0;
            sign = s;
            run += Math.Abs(t);
            longest = Math.Max(longest, run);
        }
        return longest / Deg;
    }

    [Theory]
    [InlineData(100f, 250f, false)] // you to her right, a stroll behind her on the same side: 100° + 150°
    [InlineData(150f, 300f, false)] // 150° + 150°: the 300° the engine's port showed
    [InlineData(140f, 290f, true)] // near you, turning slower
    [InlineData(-120f, -280f, false)] // to her left
    public void A_stroll_due_just_after_she_turns_to_you_waits_so_the_two_are_no_one_long_spin(float you, float stroll, bool near)
    {
        // The follower before it: the stroll set off the same way round from where her turn to you left her.
        var before = PlayStand(you * Deg, near, strollDueIn: 0.6f, strollTo: stroll * Deg, wait: false);
        Assert.True(LongestOneWay(before.turns) > 220, $"no long spin to begin with: {LongestOneWay(before.turns):0}°");

        var now = PlayStand(you * Deg, near, strollDueIn: 0.6f, strollTo: stroll * Deg);
        float spin = LongestOneWay(now.turns);
        TestContext.Current.TestOutputHelper?.WriteLine($"you {you}°, stroll {stroll}°, near {near}: one way {LongestOneWay(before.turns):0}° before, {spin:0}° now; set off at {before.setOffAt:0.00} s before, {now.setOffAt:0.00} s now");
        Assert.True(spin <= 180, $"turned {spin:0}° one way without standing between");
        // ...and she still turned to you, and still strolled off the way she meant, later.
        Assert.InRange(LongestOneWay(now.turns.GetRange(0, (int)(0.6f / Dt))), 0.5f * Math.Abs(you), 180);
        Assert.True(now.setOffAt > before.setOffAt, "the stroll did not wait");
        Assert.True(Math.Abs(GaitLaw.Wrap(now.heading - stroll * Deg)) < 2 * Deg, $"strolled off {now.heading / Deg:0}°, meant {stroll}°");
    }

    [Fact]
    public void A_stroll_while_she_faces_you_goes_when_due()
    {
        // You within her threshold: she never turns to you, and the stroll waits for nothing.
        var stand = PlayStand(10f * Deg, near: false, strollDueIn: 0.8f, strollTo: -60f * Deg, seconds: 3f);
        Assert.InRange(stand.setOffAt, 0.8f - Dt, 0.8f + 2 * Dt); // a frame of float rounding
    }

    [Fact]
    public void She_turns_to_you_past_the_threshold_and_all_the_way_round()
    {
        Assert.True(StandLaw.Turning(false, 20, near: true, lookingAround: false));
        Assert.False(StandLaw.Turning(false, 20, near: false, lookingAround: false)); // farther off: a little off is no turn
        Assert.True(StandLaw.Turning(false, 40, near: false, lookingAround: false));
        Assert.False(StandLaw.Turning(false, 90, near: true, lookingAround: true)); // looking around after a stroll
        Assert.True(StandLaw.Turning(true, 5, near: true, lookingAround: false)); // all the way round...
        Assert.False(StandLaw.Turning(true, 2, near: true, lookingAround: false)); // ...to under 3°
        Assert.True(StandLaw.Turning(true, float.NaN, near: true, lookingAround: false)); // no number keeps what she does
        Assert.False(StandLaw.Turning(false, float.NaN, near: true, lookingAround: false));
    }

    [Fact]
    public void A_stroll_waits_only_just_after_a_turn_and_never_for_long()
    {
        Assert.Equal(0, StandLaw.StrollWait(99));
        Assert.Equal(0, StandLaw.StrollWait(StandLaw.LookBeforeStroll));
        Assert.Equal(StandLaw.LookBeforeStroll, StandLaw.StrollWait(0), 4);
        Assert.InRange(StandLaw.StrollWait(0.5f), 0.01f, StandLaw.LookBeforeStroll);
        Assert.Equal(0, StandLaw.StrollWait(float.NaN));
        Assert.Equal(0, StandLaw.StrollWait(-1));
    }

    [Fact]
    public void A_strolls_way_goes_round_your_personal_space_never_through_it()
    {
        const float keep = 1.6f;
        // You at the origin, she 2.5 off on one side, the spot 2.5 off on the other: straight through you.
        float through = StandLaw.Nearest(-2.5f, 0, 2.5f, 0.3f, 0, 0);
        Assert.True(through < 0.5f, $"{through}");
        Assert.False(StandLaw.StrollKeepsClear(through, 2.5f, keep));
        // Round you, by a corner off to your side.
        float round = Math.Min(StandLaw.Nearest(-2.6f, 0, 0, 2.6f, 0, 0), StandLaw.Nearest(0, 2.6f, 2.6f, 0, 0, 0));
        Assert.True(StandLaw.StrollKeepsClear(round, 2.6f, keep), $"{round}");
        // Standing inside that clearance (1.7 off): off away from you, yes; nearer you, no.
        Assert.True(StandLaw.StrollKeepsClear(StandLaw.Nearest(1.7f, 0, 4f, 1f, 0, 0), 1.7f, keep));
        Assert.False(StandLaw.StrollKeepsClear(StandLaw.Nearest(1.7f, 0, -1f, 3f, 0, 0), 1.7f, keep));
        Assert.False(StandLaw.StrollKeepsClear(float.NaN, 2.5f, keep));
    }

    [Fact]
    public void Filmed_from_behind_a_stroll_ends_in_the_picture()
    {
        // The camera 2.6 behind you, looking along +x; you at the origin.
        const float lx = -2.6f;
        Assert.True(StandLaw.StrollInPicture(lx, 0, 0, 0, 2f, 1.5f));    // ahead of you, a little aside
        Assert.True(StandLaw.StrollInPicture(lx, 0, 0, 0, 0, 1.7f));     // at your side
        Assert.False(StandLaw.StrollInPicture(lx, 0, 0, 0, 0, 3f));      // so far aside she is off the picture's edge
        Assert.False(StandLaw.StrollInPicture(lx, 0, 0, 0, -4.5f, 0.5f)); // behind the camera
        Assert.False(StandLaw.StrollInPicture(lx, 0, 0, 0, -1f, 0.3f));  // right before it: her head fills the picture
        Assert.False(StandLaw.StrollInPicture(lx, 0, 0, 0, 2.6f, 0.3f)); // past you, and you cover her
        Assert.False(StandLaw.StrollInPicture(lx, 0, 0, 0, 2.6f, -1.2f));
        Assert.True(StandLaw.StrollInPicture(lx, 0, 0, 0, 2.6f, -1.6f)); // past you, beside you in the picture
        Assert.False(StandLaw.StrollInPicture(lx, 0, 0, 0, float.NaN, 0));
        // Your own eyes, or a camera pressed to your back: anywhere, you turn your head.
        foreach (float own in new[] { 0f, 0.3f, -1f })
            Assert.True(StandLaw.StrollInPicture(own, 0, 0, 0, -4.5f, 0.5f));
    }

    [Fact]
    public void A_strolls_way_does_not_pass_the_camera()
    {
        // From behind the camera (at the origin) to the player's side: straight past it, or round it.
        Assert.False(StandLaw.StrollClearsLens(StandLaw.Nearest(-2f, 0.2f, 4f, 0.5f, 0, 0), 2f));
        Assert.True(StandLaw.StrollClearsLens(Math.Min(StandLaw.Nearest(-2f, 0, 0, 2f, 0, 0), StandLaw.Nearest(0, 2f, 4f, 1f, 0, 0)), 2f));
        // Standing at it already: off, yes; nearer, no.
        Assert.True(StandLaw.StrollClearsLens(StandLaw.Nearest(0.6f, 0, 4f, 0, 0, 0), 0.6f));
        Assert.False(StandLaw.StrollClearsLens(StandLaw.Nearest(0.6f, 0, -3f, 0.1f, 0, 0), 0.6f));
    }

    [Fact]
    public void Filmed_from_behind_she_rests_in_the_picture()
    {
        // Valheim: the camera 4 behind the player, she 2.7 ahead of him; she sat down 73 degrees off the camera's line.
        const float lx = -260.3f, lz = -56.8f, px = -256.8f, pz = -58.8f;
        Assert.False(StandLaw.RestInPicture(lx, lz, px, pz, -254.1f, -58f, -255.6f, -54.1f));
        Assert.True(StandLaw.RestInPicture(lx, lz, px, pz, -254.1f, -58f, -252.4f, -58.5f));
        // Where she stands, seen: there; behind the camera and off across its lens: not.
        Assert.True(StandLaw.RestInPicture(lx, lz, px, pz, -254.1f, -58f, -254.1f, -58f));
        Assert.False(StandLaw.RestInPicture(-4f, 0, 0, 0, -6f, 0.2f, 2f, -1.2f));
        // Your own eyes: anywhere.
        Assert.True(StandLaw.RestInPicture(0, 0, 0, 0, 2f, 0, -3f, 0));
        // Drawn as the follower draws them (80, all round you, 1.9 to 5 off): some of them always are.
        var rng = new Random(7919);
        for (int n = 0; n < 500; n++)
        {
            int seen = 0;
            for (int i = 0; i < 80; i++)
            {
                double a = rng.NextDouble() * 2 * Math.PI, d = 1.9 + 3.1 * rng.NextDouble();
                if (StandLaw.RestInPicture(-4f, 0, 0, 0, 2f, 1f, (float)(d * Math.Cos(a)), (float)(d * Math.Sin(a)))) seen++;
            }
            Assert.True(seen >= 4, $"{seen}");
        }
    }

    [Fact]
    public void Filmed_from_behind_there_is_nearly_always_a_spot_to_stroll_to()
    {
        // As the follower draws them: 60 spots 1.9 to 5 off you, 60 % of them within 75 degrees of where you look; whichever
        // way you look against the camera, a spot of them is in the picture.
        var rng = new Random(7919);
        foreach (float faces in new[] { 0f, 90f, 180f })
        {
            int none = 0;
            for (int n = 0; n < 500; n++)
            {
                bool found = false;
                for (int i = 0; i < 60 && !found; i++)
                {
                    double off = rng.NextDouble() < 0.6 ? rng.NextDouble() * 150 - 75 : rng.NextDouble() * 360 - 180;
                    double a = (faces + off) * Math.PI / 180, r = 1.9 + rng.NextDouble() * 3.1;
                    found = StandLaw.StrollInPicture(-2.6f, 0, 0, 0, (float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r));
                }
                if (!found) none++;
            }
            Assert.True(none <= 5, $"facing {faces}: no spot in {none} of 500 picks");
        }
    }

    [Fact]
    public void Her_paces_about_a_player_who_stands_go_by_her_size_alone()
    {
        // The pace a giant beside a giant had (2.26 of her own size: 2.0 to 2.5 units/s strolling, 1.2 to 3.8 walking
        // up) is every other size's too, of her own metres.
        const float giant = 2.26f;
        Assert.InRange(giant * StandLaw.StrollSlowest, 2.0f, 2.1f);
        Assert.InRange(giant * StandLaw.StrollFastest, 2.4f, 2.55f);
        // Standing is most of it: with strolls of about 5 s she walks for a third of the time at most.
        Assert.True(5 / (5 + StandLaw.PauseShortest) < 0.34f);
        Assert.True(StandLaw.PauseLongest > StandLaw.PauseShortest);
        Assert.InRange(StandLaw.WalkUp(0.5f, giant), 1.1f, 1.3f);
        Assert.InRange(StandLaw.WalkUp(6 * giant, giant), 3.7f, 3.9f);
        // farther than that she jogs up, and walks the last six of her metres
        Assert.InRange(StandLaw.WalkUp(12, 1), 3.5f, 3.9f);
        Assert.InRange(StandLaw.WalkUp(6, 1), 1.6f, 1.8f);
        foreach (float size in new[] { 0.5f, 1f, 1.1f, 1.64f, giant })
            for (float left = 0; left < 12; left += 0.25f)
                Assert.Equal(StandLaw.WalkUp(left, 1), StandLaw.WalkUp(left * size, size) / size, 4);
        // Never slower for being further off.
        for (float left = 0; left < 12; left += 0.25f)
            Assert.True(StandLaw.WalkUp(left + 0.25f, 1) >= StandLaw.WalkUp(left, 1));
    }

    [Fact]
    public void ThroughYourOwnEyesSheKeepsToThePicture()
    {
        float half = StandLaw.Frame(60, 16f / 9);                              // 45.7 degrees to a side
        Assert.InRange(half, 36f, 37f);
        Assert.Equal(StandLaw.FramedLeast, StandLaw.Frame(8, 16f / 9));       // a scope
        Assert.Equal(StandLaw.FramedMost, StandLaw.Frame(90, 32f / 9));       // a very wide picture
        Assert.True(StandLaw.InFrame(0, 0, 0, 1, 1f, 3f, half));
        Assert.True(StandLaw.InFrame(5, 5, 2, 0, 8f, 4f, half));
        Assert.False(StandLaw.InFrame(0, 0, 0, 1, 3f, 1f, half));             // to your side
        Assert.False(StandLaw.InFrame(0, 0, 0, 1, 0.1f, -3f, half));          // behind you
        Assert.False(StandLaw.InFrame(0, 0, 0, 1, 0, 0, half));               // in your eyes: no way to look
    }

    [Fact]
    public void InSightSheDoesNotStrollBehindAWall()
    {
        Assert.False(StandLaw.GoesCovered(inPicture: true, clear: true));   // you see her: she stays
        Assert.True(StandLaw.GoesCovered(inPicture: true, clear: false));   // a wall covers her already
        Assert.True(StandLaw.GoesCovered(inPicture: false, clear: true));   // she is off the picture
    }

    [Fact]
    public void OutOfThePictureSheComesIntoItAndGivesUpBeforeAWall()
    {
        float half = StandLaw.Frame(60, 16f / 9), edge = StandLaw.Outside(half, 60, 16f / 9);
        Assert.InRange(edge, half + 2, 45.7f);                              // between her strolls' side and the picture's
        Assert.True(StandLaw.Outside(StandLaw.FramedMost, 60, 1) >= StandLaw.FramedMost + 2);
        var into = new StandLaw.Into();
        Assert.False(into.Step(watched: false, outside: false));            // you have only just stopped
        Assert.False(into.Step(watched: true, outside: false));             // she is where you see her
        for (int i = 0; i < StandLaw.Into.Tries; i++)
        {
            Assert.True(into.Step(watched: true, outside: true), $"try {i}");
            into.Tried();
        }
        for (int i = 0; i < 1000; i++) Assert.False(into.Step(watched: true, outside: true)); // no way: her usual pauses
        into.Step(watched: false, outside: false);                          // you looked elsewhere
        Assert.True(into.Step(watched: true, outside: true));
    }

    /// <summary>She stands behind you, you between her and every place in the picture: a step round you, then in.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(4f)]
    public void BehindYouSheComesRoundIntoThePicture(float back)
    {
        const float keep = 1.5f, roam = 5f;
        var rng = new Random(7);
        float half = back > 0 ? StandLaw.LensIn : StandLaw.Frame(60, 16f / 9);
        int came = 0, straight = 0;
        for (int run = 0; run < 300; run++)
        {
            float hx = (float)(rng.NextDouble() - 0.5) * 0.6f, hz = -2.4f; // you at (0, 0), looking along +z
            for (int stroll = 0; stroll < StandLaw.Into.Tries; stroll++)
            {
                bool gone = false;
                foreach (bool round in new[] { false, true })
                    for (int i = 0, looked = 0; i < 60 && looked < 12 && !gone; i++)
                    {
                        double a = (rng.NextDouble() - 0.5) * 2 * (back > 0 || round ? 180 : half) * Math.PI / 180;
                        double r = keep * 1.2 + rng.NextDouble() * (roam - keep * 1.2);
                        float x = (float)(Math.Sin(a) * r), z = (float)(Math.Cos(a) * r);
                        if ((x - hx) * (x - hx) + (z - hz) * (z - hz) < 2.25f) continue;
                        if (!(round ? StandLaw.ComesRound(0, -back, 0, 1, hx, hz, x, z)
                            : back > 0 ? StandLaw.StrollInPicture(0, -back, 0, 0, x, z) : StandLaw.InFrame(0, 0, 0, 1, x, z, half))) continue;
                        looked++;
                        if (!StandLaw.StrollKeepsClear(StandLaw.Nearest(hx, hz, x, z, 0, 0), (float)Math.Sqrt(hx * hx + hz * hz), keep)) continue;
                        if (!round && stroll == 0) straight++;
                        (hx, hz, gone) = (x, z, true);
                    }
                if (StandLaw.InFrame(0, -back, 0, 1, hx, hz, half + 0.01f) && hz > 0) { came++; break; }
            }
        }
        Assert.True(came >= 285, $"{came} of 300 came into it ({straight} straight away)");
    }
}

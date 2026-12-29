// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="Headway"/>: held up is a WINDOW of her steps getting nowhere along themselves — a wall, a
/// bush she shuffles in (PEAK: she stood in one until you were past the teleport distance) —
/// and never her setting off, turning, arriving, keeping pace beside you or being outrun.
/// She walks by <see cref="GaitLaw"/> and leans by <see cref="Headway.Lean"/>, as the stock follower does.
/// </summary>
public class HeadwayTests
{
    /// <summary>Her step this frame → where the world lets it take her.</summary>
    delegate void World(float t, float sx, float sz, out float mx, out float mz);

    sealed class Her
    {
        public float Heading, Speed, Change, T;
        public readonly Headway Headway = new Headway();

        public void Step(float wantX, float wantZ, float dt, World world)
        {
            GaitLaw.Step(ref Heading, ref Speed, ref Change, wantX, wantZ, dt);
            float sx = (float)Math.Cos(Heading) * Speed * dt, sz = (float)Math.Sin(Heading) * Speed * dt;
            world(T, sx, sz, out var mx, out var mz);
            Headway.Add(dt, Len(wantX, wantZ), sx, sz, mx, mz);
            Headway.Lean(ref Speed, ref Change, Len(sx, sz), Len(mx, mz), dt);
            T += dt;
        }

        /// <summary>True once she is held up in any of the windows the follower asks.</summary>
        public bool Held => Headway.HeldUp(Headway.TeleportAfter) || Headway.HeldUp(Headway.StrollEndsAfter)
            || Headway.HeldUp(Headway.NoWayAfter);
    }

    static float Len(float x, float z) => (float)Math.Sqrt(x * x + z * z);

    static void Open(float t, float sx, float sz, out float mx, out float mz)
    {
        mx = sx;
        mz = sz;
    }

    static void Wall(float t, float sx, float sz, out float mx, out float mz)
    {
        mx = mz = 0;
    }

    /// <summary>A long wall at x = const, facing −x: what goes into it slides along it.</summary>
    static void WallAhead(float t, float sx, float sz, out float mx, out float mz)
    {
        mx = Math.Min(sx, 0);
        mz = sz;
    }

    /// <summary>When she is first held up over TeleportAfter, or −1 within <paramref name="secs"/>.</summary>
    static float FirstHeld(Her her, float wantX, float wantZ, float dt, float secs, World world)
    {
        for (int i = 0; i < secs / dt; i++)
        {
            her.Step(wantX, wantZ, dt, world);
            if (her.Headway.HeldUp(Headway.TeleportAfter)) return her.T;
        }
        return -1;
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(240)]
    public void Pressed_into_a_wall_she_is_held_up_after_two_seconds_at_any_frame_rate(int fps)
    {
        var her = new Her();
        float at = FirstHeld(her, 4, 0, 1f / fps, 5, Wall);
        Assert.InRange(at, Headway.TeleportAfter - 0.01f, Headway.TeleportAfter + 0.15f);
        // ...and she leaned into it at a walk, building no speed
        Assert.True(her.Speed <= Headway.LeanSpeed + 0.05f, $"ran on the spot: {her.Speed}");
    }

    [Theory]
    [InlineData(0.06f, 60)]
    [InlineData(0.06f, 144)]
    [InlineData(0.3f, 60)]
    [InlineData(0.3f, 144)]
    [InlineData(1.0f, 60)]
    [InlineData(1.0f, 144)]
    public void Shuffling_sideways_in_a_bush_she_is_held_up_however_fast_she_shuffles(float shuffle, int fps)
    {
        float dt = 1f / fps;
        // The bush turns her step aside: left and right along its branches, a quarter of a second each.
        void Bush(float t, float sx, float sz, out float mx, out float mz)
        {
            float len = Len(sx, sz);
            float side = (int)(t / 0.25f) % 2 == 0 ? 1 : -1;
            if (len < 1e-6f) { mx = mz = 0; return; }
            mx = -sz / len * shuffle * dt * side;
            mz = sx / len * shuffle * dt * side;
        }
        float at = FirstHeld(new Her(), 4, 0, dt, 5, Bush);
        Assert.InRange(at, Headway.TeleportAfter - 0.01f, Headway.TeleportAfter + 0.15f);
    }

    [Fact]
    public void Beside_a_walking_player_and_behind_one_who_outruns_her_she_is_never_held_up()
    {
        const float dt = 1f / 60;
        var beside = new Her();
        var outrun = new Her();
        for (int i = 0; i < 20 * 60; i++)
        {
            float t = i * dt;
            // your pace and her drift ahead and back, across toward her place
            beside.Step(1.4f + 0.3f * (float)Math.Sin(t), 0.6f * (float)Math.Cos(0.7f * t), dt, Open);
            outrun.Step(6, 0, dt, Open); // the distance to you only grows
            Assert.False(beside.Held, $"beside you, held up at {t:0.00} s");
            Assert.False(outrun.Held, $"outrun, held up at {t:0.00} s");
        }
    }

    [Theory]
    [InlineData(4f)]
    [InlineData(1.2f)]
    public void Setting_off_from_a_stand_facing_away_she_is_not_held_up(float want)
    {
        const float dt = 1f / 60;
        var her = new Her { Heading = (float)Math.PI }; // facing away: she turns on the spot first
        for (int i = 0; i < 4 * 60; i++)
        {
            her.Step(want, 0, dt, Open);
            Assert.False(her.Held, $"held up setting off at {her.T:0.00} s (speed {her.Speed:0.00})");
        }
        Assert.True(her.Speed > want * 0.9f);
    }

    [Fact]
    public void A_turn_back_at_a_run_and_a_sharp_corner_at_a_crawl_are_not_held_up()
    {
        const float dt = 1f / 60;
        var back = new Her();
        for (int i = 0; i < 2 * 60; i++) back.Step(4, 0, dt, Open);
        for (int i = 0; i < 3 * 60; i++)
        {
            back.Step(-4, 0, dt, Open); // you turned round
            Assert.False(back.Held, $"turning back, held up at {back.T:0.00} s");
        }
        var corner = new Her();
        for (int i = 0; i < 60; i++) corner.Step(0.5f, 0, dt, Open);
        for (int i = 0; i < 3 * 60; i++)
        {
            corner.Step(0, 0.5f, dt, Open); // PathLaw's slowest corner, a right angle
            Assert.False(corner.Held, $"at the corner, held up at {corner.T:0.00} s");
        }
    }

    [Theory]
    [InlineData(30f, false)] // walking along a wall, a little into it: she keeps her headway
    [InlineData(80f, true)]  // nearly head-on: she slides at a crawl and is held up
    public void Into_a_wall_at_a_slant_she_keeps_headway_head_on_she_does_not(float intoWall, bool held)
    {
        const float dt = 1f / 60;
        var her = new Her();
        float a = intoWall * (float)Math.PI / 180;
        float at = FirstHeld(her, 4 * (float)Math.Sin(a), 4 * (float)Math.Cos(a), dt, 6, WallAhead);
        if (held) Assert.InRange(at, Headway.TeleportAfter - 0.01f, Headway.TeleportAfter + 0.15f);
        else Assert.Equal(-1, at);
    }

    [Fact]
    public void A_frame_she_did_not_mean_to_go_and_a_reset_start_the_count_again()
    {
        const float dt = 1f / 60;
        var her = new Her();
        for (int i = 0; i < 90; i++) her.Step(4, 0, dt, Wall);
        her.Step(0, 0, dt, Wall); // she stopped wanting to go: arrived, or you stopped
        for (int i = 0; i < 90; i++) her.Step(4, 0, dt, Wall);
        Assert.False(her.Headway.HeldUp(Headway.TeleportAfter), "1.5 s and 1.5 s were added up");
        Assert.True(FirstHeld(her, 4, 0, dt, 1, Wall) > 0, "never held up after the restart");

        her.Headway.Reset(); // a teleport, another brain's frame, a new errand
        Assert.False(her.Headway.HeldUp(Headway.NoWayAfter));
        for (int i = 0; i < 0.2f / dt; i++) her.Step(4, 0, dt, Wall);
        Assert.False(her.Headway.HeldUp(Headway.NoWayAfter), "held up before the window was there");
        for (int i = 0; i < 0.1f / dt; i++) her.Step(4, 0, dt, Wall);
        Assert.True(her.Headway.HeldUp(Headway.NoWayAfter));
    }

    [Fact]
    public void Walking_up_to_a_player_who_stands_she_is_not_held_up()
    {
        const float dt = 1f / 60;
        var her = new Her();
        float x = 0, stopAt = 6;
        for (int i = 0; i < 10 * 60; i++)
        {
            float left = stopAt - x;
            // FollowBrain's walk-up: brisk far off, slowing into where she stops, nothing once there
            float want = left > 0 ? Math.Min(StandLaw.WalkUp(left, 1), GaitLaw.ArriveSpeed(her.Speed, left) + 0.3f) : 0;
            her.Step(want, 0, dt, Open);
            x += (float)Math.Cos(her.Heading) * her.Speed * dt;
            Assert.False(her.Held, $"held up walking up at {her.T:0.00} s, {left:0.00} short");
        }
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(2.26f)]
    public void Her_slowest_stroll_into_a_wall_ends_whatever_her_size(float size)
    {
        const float dt = 1f / 60;
        var her = new Her();
        her.Headway.Metre = size;
        while (her.T < 5 && !her.Headway.HeldUp(Headway.StrollEndsAfter)) her.Step(size * StandLaw.StrollSlowest, 0, dt, Wall);
        Assert.InRange(her.T, Headway.StrollEndsAfter - 0.01f, 1.5f);
        // ...and the same stroll with nothing in its way is none
        her = new Her();
        her.Headway.Metre = size;
        while (her.T < 5)
        {
            her.Step(size * StandLaw.StrollSlowest, 0, dt, Open);
            Assert.False(her.Held, $"held up in the open at {her.T:0.00} s");
        }
    }

    [Fact]
    public void Wanting_to_go_with_her_stride_stopped_says_nothing()
    {
        // A fall at a level's start (R.E.P.O.): she means to come (3 m/s) but her
        // stride is all but stopped, millimetres a frame, and what little it does is pushed back. A share
        // of that is noise: neither held up nor worth a note ("held up: 0.0 of 0.0").
        const float dt = 1f / 60;
        var h = new Headway();
        for (int i = 0; i < 3 * 60; i++) h.Add(dt, 3f, 0.0005f, 0, -0.0001f, 0);
        Assert.False(h.HeldUp(Headway.TeleportAfter, out float during, out float stepped, out float got));
        Assert.True(got < 0.5f * stepped, "the case the note's own share would have reported");
        Assert.False(h.Stepping(stepped, during));
    }

    [Fact]
    public void While_a_carrier_moves_her_she_is_never_held_up_on_one_that_stands_still_she_is()
    {
        // A ship landing (Lethal Company): its walls move into her step every frame, and the
        // game moves their colliders later than her. Counted, that puffed her out of the ship.
        const float dt = 1f / 60;
        var moving = new Her();
        for (int i = 0; i < 6 * 60; i++)
        {
            moving.Headway.On(7, moving: true);
            moving.Step(4, 0, dt, Wall);
            Assert.False(moving.Held, $"carried, held up at {moving.T:0.00} s");
        }
        // ...and once it stands still, its room holds her up like the ground
        var parked = new Her();
        parked.Headway.On(7, moving: false);
        Assert.InRange(FirstHeld(parked, 4, 0, dt, 5, Wall), Headway.TeleportAfter - 0.01f, Headway.TeleportAfter + 0.15f);
    }

    [Fact]
    public void A_carrier_taken_or_left_starts_the_count_again()
    {
        const float dt = 1f / 60;
        var her = new Her();
        for (int i = 0; i < 1.9f / dt; i++) her.Step(4, 0, dt, Wall);
        her.Headway.On(7, moving: false); // she stepped onto the ship
        for (int i = 0; i < 0.3f / dt; i++) her.Step(4, 0, dt, Wall);
        Assert.False(her.Headway.HeldUp(Headway.TeleportAfter), "the ground's 1.9 s and the ship's 0.3 s were added up");
        for (int i = 0; i < 1.6f / dt; i++) her.Step(4, 0, dt, Wall);
        her.Headway.On(0, moving: false); // ...and off it again
        for (int i = 0; i < 0.3f / dt; i++) her.Step(4, 0, dt, Wall);
        Assert.False(her.Headway.HeldUp(Headway.TeleportAfter), "the ship's 1.9 s and the ground's 0.3 s were added up");
        // the same carrier frame after frame is no change
        her.Headway.On(0, moving: false);
        Assert.True(FirstHeld(her, 4, 0, dt, 2, Wall) > 0, "never held up on the ground again");
    }
}

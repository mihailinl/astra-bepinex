// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="FootingLaw"/>: she walks on the ground, steps up and down a stair at once, falls off a ledge
/// with gravity (airborne only once a fall is longer than a stair's) and lands once, and with nothing below
/// she either keeps a path's height or falls, as asked.
/// </summary>
public class FootingLawTests
{
    const float Dt = 1f / 60f;
    const float Up = FootingLaw.StepUp, Down = FootingLaw.StepDown;

    sealed class Body
    {
        public float Y, Fall, Air;
        public int Landings;
        public float AirborneFor;

        /// <summary>One frame over ground at <paramref name="ground"/> (NaN: none).</summary>
        public void Step(float ground, float path = 0, bool hold = false)
        {
            Y = FootingLaw.Step(Y, ground, path, hold, Up, Down, Dt, ref Fall, ref Air, out bool landed);
            if (landed) Landings++;
            if (FootingLaw.Airborne(Air)) AirborneFor += Dt;
        }
    }

    [Fact]
    public void Walking_on_flat_ground_she_stays_on_it_and_is_never_in_the_air()
    {
        var her = new Body { Y = 1f };
        for (int i = 0; i < 120; i++) her.Step(1f);
        Assert.Equal(1f, her.Y);
        Assert.Equal(0f, her.Air);
        Assert.Equal(0, her.Landings);
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(-0.5f)]
    public void A_stair_up_or_down_is_taken_at_once_without_a_fall(float stair)
    {
        var her = new Body { Y = 1f };
        her.Step(1f + stair);
        Assert.Equal(1f + stair, her.Y, 4);
        Assert.Equal(0f, her.Air);
        Assert.Equal(0, her.Landings);
    }

    [Fact]
    public void Off_a_two_metre_ledge_she_falls_with_gravity_is_airborne_and_lands_once()
    {
        var her = new Body { Y = 2f };
        int frames = 0;
        while (her.Y > 0f && frames < 600)
        {
            her.Step(0f);
            frames++;
        }
        Assert.Equal(0f, her.Y);
        Assert.Equal(1, her.Landings);
        Assert.Equal(0f, her.Air);
        Assert.Equal(0f, her.Fall);
        // sqrt(2h/g) = 0.64 s for 2 m; a frame's slack either way
        float took = frames * Dt;
        Assert.InRange(took, 0.6f, 0.7f);
        Assert.InRange(her.AirborneFor, 0.4f, took - FootingLaw.AirborneAfter + Dt);
        // and once down she stays down
        for (int i = 0; i < 30; i++) her.Step(0f);
        Assert.Equal(1, her.Landings);
    }

    [Fact]
    public void A_fall_ends_on_ground_that_rises_under_her()
    {
        var her = new Body { Y = 3f };
        for (int i = 0; i < 10; i++) her.Step(0f);
        float falling = her.Y;
        Assert.True(falling < 3f);
        // she is carried over a slope higher than she now is: she lands on it, never inside it
        her.Step(falling + 0.2f);
        Assert.Equal(falling + 0.2f, her.Y, 4);
        Assert.Equal(1, her.Landings);
    }

    [Fact]
    public void Ground_higher_than_a_step_is_a_wall_and_never_lifts_her()
    {
        var her = new Body { Y = 1f };
        her.Step(1f + Up + 0.3f, path: 1f, hold: true);
        Assert.Equal(1f, her.Y);
    }

    [Fact]
    public void Nothing_below_keeps_the_paths_height_when_asked_else_she_falls()
    {
        var held = new Body { Y = 5f };
        for (int i = 0; i < 60; i++) held.Step(float.NaN, path: 4.5f, hold: true);
        Assert.Equal(4.5f, held.Y);
        Assert.Equal(0f, held.Air);

        var falling = new Body { Y = 5f };
        // a second's fall is 4.9 m
        for (int i = 0; i < 60; i++) falling.Step(float.NaN);
        Assert.True(falling.Y < 0.5f);
        Assert.True(FootingLaw.Airborne(falling.Air));
        Assert.Equal(0, falling.Landings);
    }
}

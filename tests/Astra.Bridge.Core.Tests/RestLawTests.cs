// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="RestLaw"/>: she sits down or does something of her own only while the player is away, now and then,
/// and not two rests on end.
/// </summary>
public class RestLawTests
{
    static RestLaw Away(float seconds, float view = 90)
    {
        var r = new RestLaw();
        for (float t = 0; t < seconds; t += 0.1f) r.Step(0.1f, true, view);
        return r;
    }

    [Fact]
    public void Only_strolls_until_they_have_been_away_a_while()
    {
        var r = Away(RestLaw.After - 2);
        for (double roll = 0; roll < 1; roll += 0.05) Assert.Equal(Pastime.Stroll, r.Pick(roll));
        r = Away(RestLaw.After + 2);
        Assert.Equal(Pastime.Rest, r.Pick(0));
        Assert.Equal(Pastime.Stroll, r.Pick(RestLaw.RestChance + 0.01));
        r = Away(RestLaw.OwnAfter + 2);
        Assert.Equal(Pastime.Own, r.Pick(RestLaw.RestChance + 0.01));
        Assert.Equal(Pastime.Stroll, r.Pick(RestLaw.RestChance + RestLaw.OwnChance + 0.01));
    }

    [Fact]
    public void A_step_or_a_look_about_says_they_are_here()
    {
        var r = Away(RestLaw.After + 2);
        r.Step(0.1f, false, 90);
        Assert.Equal(Pastime.Stroll, r.Pick(0));
        r = Away(RestLaw.After + 2);
        r.Step(0.1f, true, 90 + RestLaw.Turned + 1);
        Assert.Equal(Pastime.Stroll, r.Pick(0));
        // Up or down as much as to a side.
        r = Away(RestLaw.After + 2);
        r.Step(0.1f, true, 90, -RestLaw.Turned - 1);
        Assert.Equal(Pastime.Stroll, r.Pick(0));
        // A step too slow to be a walk by its pace: it is measured from where they stood.
        r = Away(RestLaw.After + 2);
        for (int i = 0; i < 5; i++) r.Step(0.1f, true, 90, 0, i * RestLaw.Stepped / 5);
        Assert.Equal(Pastime.Rest, r.Pick(0));
        for (int i = 5; i < 8; i++) r.Step(0.1f, true, 90, 0, i * RestLaw.Stepped / 5);
        Assert.Equal(Pastime.Stroll, r.Pick(0));
        // A slow turn adds up: it is measured from where they last looked, not from frame to frame.
        r = new RestLaw();
        for (int i = 0; i < 2000; i++) r.Step(0.1f, true, i * 0.2f);
        Assert.Equal(Pastime.Stroll, r.Pick(0));
        // Across ±180 a hair's sway is none.
        r = new RestLaw();
        for (int i = 0; i < 600; i++) r.Step(0.1f, true, i % 2 == 0 ? 179.5f : -179.5f);
        Assert.Equal(Pastime.Rest, r.Pick(0));
    }

    [Fact]
    public void No_two_rests_on_end()
    {
        var r = Away(RestLaw.After + 2);
        r.Began();
        r.Step(0.1f, true, 90);
        Assert.Equal(Pastime.Stroll, r.Pick(0));
        for (float t = 0; t < RestLaw.Every; t += 0.1f) r.Step(0.1f, true, 90);
        Assert.Equal(Pastime.Rest, r.Pick(0));
    }

    [Fact]
    public void Something_of_her_own_is_rare_even_when_they_come_and_go()
    {
        var r = Away(RestLaw.OwnAfter + 2);
        r.BeganOwn();
        r.Step(0.1f, false, 90); // back for a moment
        for (float t = 0; t < RestLaw.OwnAfter + 2; t += 0.1f) r.Step(0.1f, true, 90);
        Assert.Equal(Pastime.Stroll, r.Pick(RestLaw.RestChance + 0.01));
        for (float t = 0; t < RestLaw.OwnEvery - RestLaw.OwnAfter; t += 0.1f) r.Step(0.1f, true, 90);
        Assert.Equal(Pastime.Own, r.Pick(RestLaw.RestChance + 0.01));
    }

    [Fact]
    public void A_visit_with_no_place_before_the_lens_waits_for_one_and_not_for_ever()
    {
        var r = Away(RestLaw.OwnAfter + 2);
        Assert.False(r.Visits(RestLaw.CameraChance + 0.01));
        Assert.True(r.Visits(0));
        // still one, whatever the next rolls say, and due at every stroll
        for (float t = 0; t < RestLaw.VisitWaits - 5; t += 0.1f) r.Step(0.1f, true, 90);
        Assert.Equal(Pastime.Own, r.Pick(RestLaw.RestChance + 0.01));
        Assert.True(r.Visits(0.99));
        for (float t = 0; t < 10; t += 0.1f) r.Step(0.1f, true, 90);
        Assert.False(r.Visits(0.99));
        // done, or they are back: the next one is thrown for again
        r.BeganOwn();
        Assert.False(r.Visits(0.99));
        r = Away(RestLaw.OwnAfter + 2);
        Assert.True(r.Visits(0));
        r.Step(0.1f, false, 90);
        r.Step(0.1f, true, 90);
        Assert.False(r.Visits(0.99));
    }

    [Fact]
    public void An_hour_away_is_mostly_strolls()
    {
        var rng = new Random(7);
        int rests = 0, own = 0;
        const int Hours = 40;
        for (int h = 0; h < Hours; h++)
        {
            var r = new RestLaw();
            // a stroll is due once she has stood her pause, after a stroll of about 5 s
            for (float t = 0; t < 3600;)
            {
                float next = 5 + StandLaw.PauseShortest + (StandLaw.PauseLongest - StandLaw.PauseShortest) * (float)rng.NextDouble();
                for (float j = 0; j < next; j++) r.Step(1f, true, 90);
                t += next;
                var p = r.Pick(rng.NextDouble());
                if (p == Pastime.Rest) { rests++; r.Began(); }
                if (p == Pastime.Own) { own++; r.BeganOwn(); }
            }
        }
        Assert.InRange(rests / (double)Hours, 10, 14); // one in 4 to 6 minutes, however long she stands between strolls
        Assert.InRange(own / (double)Hours, 3, 8);
    }

    [Theory]
    [InlineData(1.45f, 0f, 1f, 0.4f)]   // a player's eyes a little over hers, level
    [InlineData(1.62f, -30f, 1f, 0.4f)] // over her head, looking down
    [InlineData(1.62f, 0f, 1f, 0.63f)]  // over her head, level: from farther, or he sees nothing of her
    [InlineData(1.8f, 0f, 1f, 0f)]      // too high for that
    [InlineData(1.62f, -50f, 1f, 0f)]   // at the floor
    [InlineData(1.62f, 40f, 1f, 0f)]    // at the ceiling
    [InlineData(0.6f, 0f, 1f, 0f)]      // crouched
    [InlineData(3.0f, -20f, 1f, 0f)]    // a camera high up behind them
    [InlineData(2.6f, -5f, 1.7f, 0.68f)] // she and they are bigger
    [InlineData(1.62f, float.NaN, 1f, 0f)]
    public void Before_a_lens_she_stands_where_it_sees_her(float up, float pitch, float scale, float away) =>
        Assert.Equal(away, RestLaw.LensAway(up, pitch, scale), 0.01f);

    [Theory]
    [InlineData(1.64f, 0f, 1.25f, 30f, 0.5f)]     // eyes over hers: at the glass
    [InlineData(1.45f, 0f, 1f, 30f, 0.606f)]      // as near as her face is still in the picture
    [InlineData(1.6f, 0f, 1f, 26f, 1.025f)]       // over her head: as far as her face takes
    [InlineData(3.2f, 0f, 2f, 26f, 2.05f)]        // (bigger, and they with her)
    [InlineData(1.9f, -17f, 1f, 24f, 0.867f)]     // higher still: no farther than she knocks, her eyes in the picture
    [InlineData(1.9f, 0f, 1f, 24f, 0f)]           // there they are not
    [InlineData(1.62f, -50f, 1f, 30f, 0f)]
    [InlineData(1.62f, 40f, 1f, 30f, 0f)]
    [InlineData(1.1f, 26f, 1f, 33.7f, 0.4f)]      // a low lens looking up: near it, as over the level
    [InlineData(1.1f, 28f, 1f, 33.7f, 0.4f)]
    [InlineData(1.1f, 28f, 1f, 27f, 0.4f)]        // its lower edge over the level, her eyes over that
    [InlineData(1.1f, 34f, 1f, 20f, 0f)]          // and here they are not
    [InlineData(0.6f, 0f, 1f, 30f, 0f)]
    [InlineData(3.0f, -20f, 1f, 30f, 0f)]
    [InlineData(1.62f, 0f, 1f, float.NaN, 0.63f)] // a picture not known: by the top of her head
    public void Before_a_lens_whose_picture_is_known_her_face_is_in_it(float up, float pitch, float scale, float half, float away) =>
        Assert.Equal(away, RestLaw.LensAway(up, pitch, scale, half, RestLaw.LensOff), 0.02f);

    [Theory]
    [InlineData(1f / 30, 1)]
    [InlineData(1f / 400, 8)] // eight frames to a physics tick
    public void A_floor_that_has_stood_a_while_stands(float dt, int perTick)
    {
        var floor = new RestLaw.Underfoot();
        int frame = 0;
        void Go(float seconds, int id, float speed, float tremble = 0)
        {
            for (float t = 0; t < seconds; t += dt, frame++)
            {
                bool tick = frame % perTick == 0;
                floor.Step(dt, id, tick ? speed * dt * perTick : 0, tick ? (frame / perTick % 2 == 0 ? tremble : -tremble) : 0, 0);
            }
        }
        Go(RestLaw.FloorStands - 1, 7, 0);
        Assert.False(floor.Stands);
        Go(1.5f, 7, 0, tremble: 0.01f);
        Assert.True(floor.Stands);
        Go(1, 7, 0.5f);
        Assert.False(floor.Stands);
        Go(60, 7, 0.1f); // however slowly it goes
        Assert.False(floor.Stands);
        Go(RestLaw.FloorStands + 1, 7, 0);
        Assert.True(floor.Stands);
        Go(1, 8, 0); // another floor
        Assert.False(floor.Stands);
    }

    [Fact]
    public void Before_a_lens_with_little_room_she_stands_nearer()
    {
        float near = RestLaw.LensAway(1.35f, 0, 1, 30, RestLaw.LensOff);
        Assert.InRange(near, RestLaw.LensOff, RestLaw.LensFar - 0.1f);
    }

    [Fact]
    public void Any_fit_place_may_be_taken_a_near_one_more_often()
    {
        Assert.Equal(-1, RestLaw.Take(new float[0], 0.5));
        var took = new int[3];
        for (int i = 0; i < 1000; i++) took[RestLaw.Take(new[] { 8f, 1f, 4f }, i / 1000.0)]++;
        Assert.True(took[1] > took[2] && took[2] > took[0], string.Join(" ", took));
        Assert.True(took[0] > 100, "the far one is never taken");
        Assert.Equal(2, RestLaw.Take(new[] { 8f, 1f, 4f }, 1.0));
    }

    [Fact]
    public void A_place_farther_than_her_strolls_does_not_call_her_back()
    {
        Assert.True(RestLaw.Leash(6, true) > RestLaw.Far);
        Assert.Equal(6, RestLaw.Leash(6, false));
        Assert.Equal(20, RestLaw.Leash(20, true));
    }

    [Fact]
    public void SheWavesOnlyAtOneWhoIsBackAndStays()
    {
        Assert.True(RestLaw.WavesAt(RestLaw.Camera, away: false, goesOff: false, knows: true));
        Assert.False(RestLaw.WavesAt(RestLaw.Camera, away: true, goesOff: false, knows: true));   // her visit's time is over
        Assert.False(RestLaw.WavesAt(RestLaw.Camera, away: false, goesOff: true, knows: true));   // she follows at once
        Assert.False(RestLaw.WavesAt(RestLaw.Camera, away: false, goesOff: false, knows: false)); // an engine from before it
        Assert.False(RestLaw.WavesAt(RestLaw.Floor, away: false, goesOff: false, knows: true));
        Assert.True(RestLaw.Waves > RestLaw.LeaveLens);
    }
}

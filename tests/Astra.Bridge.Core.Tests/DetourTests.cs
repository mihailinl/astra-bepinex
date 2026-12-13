// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="Detour"/>: held up against a body that moves, she steps aside along it toward you first,
/// backing off it a little; a step ends by its time or its length; a hold-up has two steps, and a new one
/// gets them again only after she went freely for a while.
/// </summary>
public class DetourTests
{
    [Fact]
    public void The_first_way_aside_runs_along_the_face_toward_you_and_backs_off_it()
    {
        // The body's face looks along -x at her (she came from the left); you are ahead and to her +z.
        Assert.True(Detour.Sides(-1, 0, 1, 1, out var ax, out var az, out var bx, out var bz));
        Assert.True(az > 0.8f, $"toward you along the face: {az}");
        Assert.True(ax < 0, "and a little back off the body");
        Assert.Equal(1f, (float)Math.Sqrt(ax * ax + az * az), 3);
        // The other way is the mirror along the face, backing off the same.
        Assert.True(bz < -0.8f);
        Assert.Equal(ax, bx, 4);
        // You on the other side: the first way flips.
        Assert.True(Detour.Sides(-1, 0, 1, -1, out _, out var az2, out _, out _));
        Assert.True(az2 < -0.8f);
        // No normal: no way aside.
        Assert.False(Detour.Sides(0, 0, 1, 0, out _, out _, out _, out _));
    }

    [Fact]
    public void A_step_aside_ends_by_its_time_or_its_length()
    {
        var d = new Detour();
        Assert.True(d.Begin(0, 1));
        Assert.True(d.Active);
        // Walking freely: a metre in well under its time.
        bool ended = false;
        for (int i = 0; i < 100 && !ended; i++) ended = d.Tick(0.05f, Detour.Speed * 0.05f, heldUp: false);
        Assert.True(ended);
        Assert.False(d.Active);

        // Pressed into something: its time ends it.
        var e = new Detour();
        e.Begin(0, 1);
        float t = 0;
        while (e.Active && t < 5f)
        {
            e.Tick(0.05f, 0, heldUp: true);
            t += 0.05f;
        }
        Assert.InRange(t, Detour.StepFor - 0.06f, Detour.StepFor + 0.06f);
    }

    [Fact]
    public void A_hold_up_has_two_steps_aside_and_her_puff_after_them()
    {
        var d = new Detour();
        for (int i = 0; i < Detour.Tries; i++)
        {
            Assert.True(d.Begin(1, 0));
            while (d.Active) d.Tick(0.1f, 0, heldUp: true);
        }
        Assert.True(d.Spent);
        Assert.False(d.Begin(1, 0));
        // Still held up now and then: no new steps.
        for (int i = 0; i < 10; i++) d.Tick(0.1f, 0, heldUp: i % 3 == 0);
        Assert.True(d.Spent);
        // Going freely for a while: a new hold-up has its steps again.
        for (float t = 0; t <= Detour.Clear + 0.1f; t += 0.1f) d.Tick(0.1f, 0.1f, heldUp: false);
        Assert.False(d.Spent);
        Assert.True(d.Begin(1, 0));
    }
}

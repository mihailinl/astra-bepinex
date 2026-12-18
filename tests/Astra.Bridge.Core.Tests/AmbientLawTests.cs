// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="AmbientLaw"/>: a game's own ambient lights her only when it gives one. A game that gives none
/// leaves the scene's ambient read once, as before, and travelling exactly as it came.
/// </summary>
public class AmbientLawTests
{
    [Fact]
    public void A_game_with_no_ambient_of_its_own_leaves_the_scene_s_as_it_was()
    {
        var scene = new[] { 0.25, 0.5, 1.0 };
        int read = 0;
        var got = AmbientLaw.Pick<double[]>(null, () => { read++; return scene; }, out bool fromGame);
        Assert.Same(scene, got);
        Assert.False(fromGame);
        Assert.Equal(1, read);
    }

    [Fact]
    public void A_game_that_says_the_scene_s_now_gets_the_scene_s()
    {
        var scene = new[] { 0.25, 0.5, 1.0 };
        int asked = 0;
        var got = AmbientLaw.Pick(() => { asked++; return (double[])null; }, () => scene, out bool fromGame);
        Assert.Same(scene, got);
        Assert.False(fromGame);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void A_game_s_ambient_wins_and_the_scene_is_not_read()
    {
        var game = new[] { 0.01, 0.01, 0.03 };
        int read = 0;
        var got = AmbientLaw.Pick(() => game, () => { read++; return new[] { 1.0, 1.0, 1.0 }; }, out bool fromGame);
        Assert.Same(game, got);
        Assert.True(fromGame);
        Assert.Equal(0, read);
    }

    [Theory]
    [InlineData(1.0, 0)]   // facing up: the sky's
    [InlineData(-1.0, 2)]  // facing down: the ground's
    [InlineData(0.0, 1)]   // sideways: the equator's
    [InlineData(0.5, 1)]   // 60° from up is still around her
    [InlineData(-0.5, 1)]
    [InlineData(0.51, 0)]
    [InlineData(-0.51, 2)]
    public void A_trilight_lights_up_from_the_sky_around_from_the_equator_down_from_the_ground(double up, int band) =>
        Assert.Equal(band, AmbientLaw.Band(up));

    [Fact]
    public void A_colour_that_is_not_finite_is_the_game_s_fault_and_a_negative_channel_is_no_light()
    {
        Assert.Throws<ArithmeticException>(() => AmbientLaw.Checked(double.NaN, 0, 0));
        Assert.Throws<ArithmeticException>(() => AmbientLaw.Checked(0, double.PositiveInfinity, 0));
        var c = AmbientLaw.Checked(-0.2, 0.3, 0.4);
        Assert.Equal(0, c.X);
        Assert.Equal(0.3, c.Y);
        Assert.Equal(0.4, c.Z);
    }
}

// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using Astra.Bridge;
using Xunit;

public class SizeLawTests
{
    [Theory]
    [InlineData(1.5, 1.5f)]
    [InlineData(0.5, 0.5f)]
    [InlineData(2.0, 2f)]
    [InlineData(0.05, 0.5f)]
    [InlineData(20.0, 2f)]
    [InlineData(0.0, 1f)]
    [InlineData(-1.0, 1f)]
    [InlineData(double.NaN, 1f)]
    [InlineData(double.PositiveInfinity, 1f)]
    public void A_size_the_engine_names_is_held_to_the_sliders(double said, float size) =>
        Assert.Equal(size, Messages.SizeOf(new Dictionary<string, object> { ["k"] = said }, "k"));

    [Fact]
    public void No_size_named_is_her_own()
    {
        Assert.Equal(1f, Messages.SizeOf(new Dictionary<string, object>(), "k"));
        Assert.Equal(1f, Messages.SizeOf(new Dictionary<string, object> { ["k"] = "big" }, "k"));
        Assert.Equal(1f, Messages.SizeOf(null, "k"));
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(-2f, 1f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(0.3f, 0.3f)]
    [InlineData(3f, 3f)]
    public void A_scale_of_0_in_a_config_is_her_own_size(float config, float scale) =>
        Assert.Equal(scale, SizeLaw.Configured(config));

    [Fact]
    public void She_grows_and_shrinks_to_the_size_and_never_past_it()
    {
        float up = 1, down = 2;
        for (int i = 0; i < 3; i++) (up, down) = (SizeLaw.Toward(up, 2, 1.5f, 0.02f), SizeLaw.Toward(down, 1, 1.5f, 0.02f));
        Assert.InRange(up, 1.1f, 1.3f);
        Assert.InRange(down, 1.7f, 1.9f);
        for (int i = 0; i < 100; i++) (up, down) = (SizeLaw.Toward(up, 2, 1.5f, 0.02f), SizeLaw.Toward(down, 1, 1.5f, 0.02f));
        Assert.Equal((2f, 1f), (up, down));
        Assert.Equal(1f, SizeLaw.Toward(1, 2, 1.5f, 0));
    }

    [Theory]
    [InlineData(1f, 2f, 2f)]
    [InlineData(0.01f, 0.5f, 0.05f)]
    [InlineData(15f, 2f, 20f)]
    public void The_games_size_and_the_players_multiply_within_what_the_engine_draws(float game, float players, float scale) =>
        Assert.Equal(scale, SizeLaw.Of(game, players));
}

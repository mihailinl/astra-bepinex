// SPDX-License-Identifier: MIT
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="LinkLife"/>: hiding her keeps the link to Astra; turning her off in the game or having
/// nothing to draw her with lets it go. On PEAK (2026-12-11), the toggle key closed the link, the
/// games-only engine exited 8 s later, and pressing the key again found no Astra to connect to.
/// </summary>
public class LinkLifeTests
{
    /// <summary>Frames as Driver.UpdateLink runs them: the link opens or closes as the rule says,
    /// one frame at a time. Returns whether the link was open after each frame.</summary>
    static bool[] Run(bool drawable, params (bool enabled, bool shown)[] frames)
    {
        var open = new bool[frames.Length];
        bool now = false;
        for (int i = 0; i < frames.Length; i++)
        {
            now = LinkLife.Holds(drawable, frames[i].enabled, frames[i].shown, now);
            open[i] = now;
        }
        return open;
    }

    [Fact]
    public void Hiding_her_keeps_the_link_and_showing_her_again_finds_it_open()
    {
        var open = Run(true, (true, true), (true, false), (true, false), (true, true));
        Assert.Equal(new[] { true, true, true, true }, open);
    }

    [Fact]
    public void A_game_she_starts_hidden_in_never_claims_her_until_she_is_shown()
    {
        var open = Run(true, (true, false), (true, false), (true, true), (true, false));
        Assert.Equal(new[] { false, false, true, true }, open);
    }

    [Fact]
    public void Turning_her_off_in_the_game_lets_the_link_go_even_while_she_is_hidden()
    {
        Assert.Equal(new[] { true, false }, Run(true, (true, true), (false, true)));
        Assert.Equal(new[] { true, true, false }, Run(true, (true, true), (true, false), (false, false)));
        // Off from the start: never claimed.
        Assert.Equal(new[] { false, false }, Run(true, (false, true), (false, true)));
    }

    [Fact]
    public void With_nothing_to_draw_her_with_the_link_is_never_held()
    {
        Assert.Equal(new[] { false, false }, Run(false, (true, true), (true, false)));
        // A link somehow open is let go at once.
        Assert.False(LinkLife.Holds(drawable: false, enabled: true, shown: true, open: true));
    }
}

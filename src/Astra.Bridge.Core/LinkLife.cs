// SPDX-License-Identifier: MIT
namespace Astra.Bridge
{
    /// <summary>
    /// When the foundation holds its link to Astra (B1: never while she cannot be drawn). Plain logic
    /// with no Unity, so the tests run it; <c>Driver.UpdateLink</c> asks it every frame.
    /// <list type="bullet">
    /// <item>The link opens the first time she could be SHOWN: a game she starts hidden in never claims
    /// her, and a desktop Astra keeps her.</item>
    /// <item>Once open it is held while she can be drawn and is on in this game. HIDING her (the
    /// toggle key, <c>Driver.Visible</c>) keeps it. While she is hidden, the link is in the same state
    /// as in a menu: no camera is sent, only the keep-alive. Closing it on a hide let a games-only engine
    /// exit 8 s later, and only a restart of the game brought her back (PEAK, 2026-12-11). A desktop
    /// Astra came out of the game instead, on top of it.</item>
    /// <item><c>General.Enabled</c> = false means "off in this game", not hidden: the link is let go,
    /// and a desktop Astra takes her back. A games-only engine exits then, as it does when the game
    /// closes. Turned on again, she comes back only if Astra's engine is still running.</item>
    /// </list>
    /// </summary>
    internal static class LinkLife
    {
        /// <summary>Hold the link this frame? <paramref name="drawable"/> = there is a compositor to
        /// draw her with; <paramref name="enabled"/> = <c>General.Enabled</c>; <paramref name="shown"/>
        /// = not hidden by the player; <paramref name="open"/> = the link is open now.</summary>
        internal static bool Holds(bool drawable, bool enabled, bool shown, bool open) =>
            drawable && enabled && (open || shown);
    }
}

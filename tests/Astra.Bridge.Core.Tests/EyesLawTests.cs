// SPDX-License-Identifier: MIT
using Astra.Bridge;
using Xunit;

public class EyesLawTests
{
    const double Dt = 1 / 60.0;
    static readonly object You = new object();
    static readonly Vec3 Feet = new Vec3(100, 20, -30);

    static Vec3? Run(EyesLaw eyes, Vec3 lens, double seconds = 1, double height = 1.8, bool grounded = true, object who = null)
    {
        Vec3? head = null;
        for (double t = 0; t < seconds; t += Dt) head = eyes.Head(who ?? You, Feet, height, grounded, Feet + lens, Dt);
        return head;
    }

    /// <summary>A first-person game: nothing is sent whatever the player does, so her gaze stays on the camera.</summary>
    [Theory]
    [InlineData(1.8, 0.15, 1.65, true)]  // standing, the camera a little ahead of the body
    [InlineData(1.8, 0.7, 1.4, true)]    // leaning round a corner
    [InlineData(1.0, 0.1, 1.4, true)]    // a height reported shorter than the eyes are
    [InlineData(0, 0.2, 0.7, true)]      // crouched: no height
    [InlineData(1.8, 1.5, 6, false)]     // climbing: the camera far from the ground point
    public void First_person_sends_nothing(double height, double ahead, double up, bool grounded)
    {
        var eyes = new EyesLaw();
        Assert.Null(Run(eyes, new Vec3(0.1, 1.65, 0)));
        Assert.Null(Run(eyes, new Vec3(ahead, up, 0), 5, height, grounded));
    }

    [Fact]
    public void A_shake_of_a_first_person_camera_is_no_new_view()
    {
        var eyes = new EyesLaw();
        Assert.Null(Run(eyes, new Vec3(0.1, 1.65, 0)));
        Assert.Null(Run(eyes, new Vec3(1.2, 1.65, 0), 0.2));
        Assert.Null(Run(eyes, new Vec3(0.1, 1.65, 0), 0.2));
        Assert.Null(Run(eyes, new Vec3(1.2, 1.65, 0), 0.2));
    }

    [Fact]
    public void From_behind_it_is_the_players_head_and_stays_so()
    {
        var eyes = new EyesLaw();
        var head = Run(eyes, new Vec3(-2.6, 2.4, 0));
        Assert.NotNull(head);
        Assert.Equal(Feet.X, head.Value.X, 6);
        Assert.Equal(Feet.Y + 1.8 * 0.93, head.Value.Y, 6);
        Assert.Equal(Feet.Z, head.Value.Z, 6);
        Assert.NotNull(Run(eyes, new Vec3(-0.7, 1.9, 0)));                          // the camera pressed in by a wall
        Assert.NotNull(Run(eyes, new Vec3(-0.1, 5, 0)));                            // straight above
        Assert.Equal(head.Value.Y, Run(eyes, new Vec3(-2.6, 2, 0), 1, 0).Value.Y, 6); // crouched: the last height
        Assert.NotNull(Run(eyes, new Vec3(-2.6, 2, 0), 1, 1.8, grounded: false));   // a jump
        Assert.Null(Run(eyes, new Vec3(0.1, 1.65, 0)));                             // into their own eyes
    }

    [Fact]
    public void A_big_player_is_judged_by_their_size()
    {
        Assert.Null(Run(new EyesLaw(), new Vec3(1.5, 3.7, 0), 1, 4));
        Assert.NotNull(Run(new EyesLaw(), new Vec3(-6, 5, 0), 1, 4));
    }

    [Fact]
    public void Another_player_starts_afresh_and_none_is_none()
    {
        var eyes = new EyesLaw();
        Assert.NotNull(Run(eyes, new Vec3(-2.6, 2.4, 0)));
        Assert.Null(eyes.Head(new object(), Feet, 1.8, true, Feet + new Vec3(-2.6, 2.4, 0), Dt));
        Assert.Null(eyes.Head(null, Feet, 1.8, true, Feet + new Vec3(-2.6, 2.4, 0), 1));
        Assert.Null(Run(eyes, new Vec3(-2.6, 2.4, 0), 1, 0)); // a height was never known
    }
}

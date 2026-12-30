// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using Xunit;

/// <summary>
/// <see cref="SurroundLaw"/>: her light from the game's picture about her. A bright room brightens her and a dark
/// place darkens her, each only part of the way and within bounds; the colour about her tints her a little; which
/// row of the copies is the top is found from where she is drawn.
/// </summary>
public class SurroundLawTests
{
    const int W = 64, H = 36;

    static float[] Fill(float r, float g, float b)
    {
        var p = new float[W * H * 3];
        for (int i = 0; i < p.Length; i += 3)
        {
            p[i] = r;
            p[i + 1] = g;
            p[i + 2] = b;
        }
        return p;
    }

    /// <summary>Paint the viewport box (y up) into a copy whose first row is the top (rowsDown) or bottom.</summary>
    static void Paint(float[] p, SurroundLaw.Box box, bool rowsDown, float r, float g, float b)
    {
        for (int y = 0; y < H; y++)
        {
            double v = rowsDown ? 1 - (y + 0.5) / H : (y + 0.5) / H;
            if (v < box.YMin || v > box.YMax) continue;
            for (int x = 0; x < W; x++)
            {
                double u = (x + 0.5) / W;
                if (u < box.XMin || u > box.XMax) continue;
                int i = (y * W + x) * 3;
                p[i] = r;
                p[i + 1] = g;
                p[i + 2] = b;
            }
        }
    }

    static readonly SurroundLaw.Box Her = new SurroundLaw.Box(0.45, 0.1, 0.55, 0.6);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Which_row_is_the_top_is_found_from_where_she_is_drawn(bool rowsDown)
    {
        var before = Fill(0.5f, 0.5f, 0.5f);
        var after = Fill(0.5f, 0.5f, 0.5f);
        Paint(after, Her, rowsDown, 0.05f, 0.05f, 0.05f); // her dark clothes, in the copy after only
        Assert.Equal(rowsDown, SurroundLaw.RowsDown(before, after, W, H, false, Her));
    }

    [Fact]
    public void She_nowhere_in_the_copy_after_tells_nothing()
    {
        var before = Fill(0.5f, 0.5f, 0.5f);
        Assert.Null(SurroundLaw.RowsDown(before, Fill(0.5f, 0.5f, 0.5f), W, H, false, Her));
    }

    [Fact]
    public void The_world_about_her_is_read_as_shown()
    {
        var before = Fill(0.1f, 0.1f, 0.1f);
        // The floor and wall about her, bright and warm; far from her, dark.
        Paint(before, new SurroundLaw.Box(0.35, 0.0, 0.65, 0.6), false, 0.8f, 0.7f, 0.6f);
        var got = SurroundLaw.Read(before, W, H, false, Her, linearProject: false);
        Assert.True(got.Ok);
        Assert.Equal(0.8, got.R, 2);
        Assert.Equal(0.6, got.B, 2);
        // A linear project's values are taken to sRGB: linear 0.2 shows as about 0.48.
        var lin = SurroundLaw.Read(Fill(0.2f, 0.2f, 0.2f), W, H, false, Her, linearProject: true);
        Assert.Equal(Math.Pow(0.2, 1 / 2.2), lin.G, 3);
    }

    [Fact]
    public void A_bright_room_brightens_her_but_no_further_than_the_bound()
    {
        var m = SurroundLaw.LightGain(0.9, 0.9, 0.9, strength: 1);
        Assert.Equal(Math.Pow(SurroundLaw.Brightest, 2.2), m[1], 6);
        var half = SurroundLaw.LightGain(0.9, 0.9, 0.9, strength: 0.5);
        Assert.Equal(Math.Pow(1 + (SurroundLaw.Brightest - 1) * 0.5, 2.2), half[1], 6);
    }

    [Fact]
    public void A_dark_place_darkens_her_only_a_little()
    {
        var m = SurroundLaw.LightGain(0.05, 0.05, 0.05, strength: 1);
        Assert.Equal(Math.Pow(1 + (SurroundLaw.Darkest - 1) * SurroundLaw.DarkenMax, 2.2), m[0], 6);
        var low = SurroundLaw.LightGain(0.05, 0.05, 0.05, strength: 0.3);
        Assert.Equal(Math.Pow(1 + (SurroundLaw.Darkest - 1) * 0.3, 2.2), low[0], 6);
        var bright = SurroundLaw.LightGain(0.9, 0.9, 0.9, strength: 1);
        Assert.Equal(Math.Pow(SurroundLaw.Brightest, 2.2), bright[0], 6);
    }

    [Fact]
    public void The_reference_brightness_leaves_her_as_she_is()
    {
        var m = SurroundLaw.LightGain(SurroundLaw.Reference, SurroundLaw.Reference, SurroundLaw.Reference, strength: 1);
        Assert.All(m, v => Assert.Equal(1.0, v, 6));
    }

    [Fact]
    public void A_strongly_coloured_place_tints_her_within_the_bound()
    {
        // Saturated green about her, at the reference brightness: only the tint moves her.
        double g = SurroundLaw.Reference / 0.7152;
        var m = SurroundLaw.LightGain(0, g, 0, strength: 1);
        for (int c = 0; c < 3; c++)
        {
            double shown = Math.Pow(m[c], 1 / 2.2);
            Assert.InRange(shown, 1 - SurroundLaw.TintMax - 1e-9, 1 + SurroundLaw.TintMax + 1e-9);
        }
        Assert.True(m[1] > 1 && m[0] < 1);
    }

    [Fact]
    public void Her_engine_is_told_the_picture_as_it_is_and_at_half_strength_half_of_it()
    {
        var night = new Vec3(0.04, 0.05, 0.08);
        var all = SurroundLaw.Told(night, 1);
        Assert.Equal(night.Z, all.Z, 9);
        Assert.Equal((SurroundLaw.Reference + night.X) / 2, SurroundLaw.Told(night, 0.5).X, 9);
        Assert.Equal(SurroundLaw.Reference, SurroundLaw.Told(night, 0).Y, 9); // the brightness that leaves her as she is
    }

    [Fact]
    public void The_whole_picture_is_its_mean_as_shown()
    {
        var p = Fill(0.2f, 0.2f, 0.2f);
        Paint(p, new SurroundLaw.Box(0, 0, 0.5, 1), false, 6f, 0.4f, 0f); // half of it, brighter than white in red
        var m = SurroundLaw.Whole(p, W, H, linearProject: false);
        Assert.Equal(0.6, m.X, 3);
        Assert.Equal(0.3, m.Y, 3);
        Assert.Equal(0.1, m.Z, 3);
        Assert.Equal(Math.Pow(0.2, 1 / 2.2), SurroundLaw.Whole(Fill(0.2f, 0.2f, 0.2f), W, H, linearProject: true).X, 3);
    }

    [Fact]
    public void Strength_zero_is_off()
    {
        Assert.All(SurroundLaw.LightGain(0.9, 0.5, 0.2, strength: 0), v => Assert.Equal(1.0, v));
    }

    [Fact]
    public void A_patch_of_bright_sky_beside_whoever_stands_in_front_of_her_does_not_pull_her_light()
    {
        // the ground about her, even; a third of her surround bright sky and grass (she stands behind
        // someone, and the sky shows past him): the median keeps the ground's light, a mean would not
        var before = Fill(0.3f, 0.3f, 0.3f);
        var sky = new SurroundLaw.Box(Her.XMin - 0.5 * (Her.XMax - Her.XMin), Her.YMin + 0.6 * (Her.YMax - Her.YMin), Her.XMax + 0.5 * (Her.XMax - Her.XMin), Her.YMax);
        Paint(before, sky, false, 1f, 1f, 0.9f);
        var got = SurroundLaw.Read(before, W, H, false, Her, linearProject: false);
        Assert.True(got.Ok);
        Assert.Equal(0.3, got.G, 3);
    }
}

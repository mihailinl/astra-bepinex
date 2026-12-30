// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Astra.Bridge;
using Xunit;

public class JsonAndMessagesTests
{
    /// <summary>A game under a comma-decimal locale must still send "1.5".</summary>
    [Fact]
    public void numbers_are_invariant_under_a_comma_decimal_locale()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("ru-RU");
            Assert.Equal("1,5", 1.5.ToString()); // the hazard is real
            var json = Messages.Cam(7, new Vec3(1.5, 2, -3.25), new Vec3(0, 0, -1), new Vec3(0, 1, 0), 45.5, 1920, 1080);
            Assert.Equal("{\"t\":\"cam\",\"id\":7,\"pos\":[1.5,2,-3.25],\"fwd\":[0,0,-1],\"up\":[0,1,0],\"fovY\":45.5,\"w\":1920,\"h\":1080}", json);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Fact]
    public void strings_are_escaped()
    {
        var json = Messages.Hello("my \"mod\"\\\n", null);
        Assert.Equal("{\"t\":\"hello\",\"v\":1,\"client\":\"my \\\"mod\\\"\\\\\\n\"}", json);
        Assert.Equal("my \"mod\"\\\n", JsonReader.ReadObject(json)["client"]);
    }

    [Fact]
    public void a_camera_the_engine_would_refuse_is_never_built()
    {
        var up = new Vec3(0, 1, 0);
        var fwd = new Vec3(0, 0, -1);
        Assert.Null(Messages.Cam(1, new Vec3(double.NaN, 0, 0), fwd, up, 60, 100, 100));
        Assert.Null(Messages.Cam(1, Vec3.Zero, Vec3.Zero, up, 60, 100, 100));
        Assert.Null(Messages.Cam(1, Vec3.Zero, fwd, up, 0.5, 100, 100));
        Assert.Null(Messages.Cam(1, Vec3.Zero, fwd, up, 60, 0, 100));
        Assert.Null(Messages.Cam(1, Vec3.Zero, fwd, up, 60, 9000, 100));
        Assert.Null(Messages.Cam(1, Vec3.Zero, fwd, up, 60, 100, 100, new[] { double.PositiveInfinity }));
        Assert.Contains("fovY", Messages.Cam(1, Vec3.Zero, fwd, up, 200, 100, 100) ?? Messages.Rejection);
        Assert.NotNull(Messages.Cam(1, Vec3.Zero, fwd, up, 60, 100, 100, new double[] { 1, 2, 3, 4 }));
    }

    [Fact]
    public void a_view_is_written_only_when_not_the_main_one_and_refused_out_of_range()
    {
        var fwd = new Vec3(0, 0, -1);
        var up = new Vec3(0, 1, 0);
        Assert.DoesNotContain("view", Messages.Cam(1, Vec3.Zero, fwd, up, 60, 10, 10));
        Assert.EndsWith(",\"view\":3}", Messages.Cam(1, Vec3.Zero, fwd, up, 60, 10, 10, null, 3));
        Assert.Null(Messages.Cam(1, Vec3.Zero, fwd, up, 60, 10, 10, null, 8));
        Assert.Null(Messages.Cam(1, Vec3.Zero, fwd, up, 60, 10, 10, null, -1));
    }

    [Fact]
    public void the_echo_keeps_at_most_three_numbers()
    {
        var json = Messages.Cam(1, Vec3.Zero, new Vec3(0, 0, -1), new Vec3(0, 1, 0), 60, 10, 10, new double[] { 1, 2, 3, 4 });
        Assert.EndsWith("\"echo\":[1,2,3]}", json);
    }

    [Fact]
    public void an_avatar_carries_only_what_was_given()
    {
        var p = new Placement { Pos = new Vec3(1, 0, 2), Fwd = new Vec3(0, 0, 1) };
        Assert.Equal("{\"t\":\"avatar\",\"id\":0,\"pos\":[1,0,2],\"fwd\":[0,0,1]}", Messages.Avatar(p));

        var ps = new ParamSet().Set("speed", 1.25).Set("airborne", false).Unset("altitude");
        p.Vel = new Vec3(0.5, 0, 0);
        p.Anchor = "hips";
        p.Scale = 1.2;
        Assert.Equal(
            "{\"t\":\"avatar\",\"id\":0,\"pos\":[1,0,2],\"fwd\":[0,0,1],\"vel\":[0.5,0,0],\"anchor\":\"hips\",\"scale\":1.2," +
            "\"params\":{\"speed\":1.25,\"airborne\":false,\"altitude\":null}}",
            Messages.Avatar(p, ps));

        ps.Set("speed", double.NaN);
        Assert.Null(Messages.Avatar(p, ps));
        p.Scale = 30;
        Assert.Null(Messages.Avatar(p));
    }

    [Fact]
    public void an_avatar_on_a_carrier_names_it_and_a_cut_says_so()
    {
        var p = new Placement { Pos = new Vec3(1, 0, 2), Fwd = new Vec3(0, 0, 1), Carrier = new Vec3(-17.5, 4, 16), Cut = true };
        Assert.Equal("{\"t\":\"avatar\",\"id\":0,\"pos\":[1,0,2],\"fwd\":[0,0,1],\"carrier\":[-17.5,4,16],\"cut\":true}", Messages.Avatar(p));
        p.Cut = false;
        Assert.EndsWith("\"carrier\":[-17.5,4,16]}", Messages.Avatar(p));
        p.Carrier = new Vec3(double.NaN, 0, 0); // a broken carrier refuses the placement, never sends NaN
        Assert.Null(Messages.Avatar(p));
        p.Carrier = null;
        p.Look = new Vec3(1, 1.7, 2);
        Assert.EndsWith("\"look\":[1,1.7,2]}", Messages.Avatar(p));
        p.Look = new Vec3(1, double.NaN, 2);
        Assert.Null(Messages.Avatar(p));
    }

    [Fact]
    public void a_parameter_set_again_replaces_its_value_in_place()
    {
        var ps = new ParamSet().Set("speed", 1).Set("airborne", true).Set("speed", 2);
        Assert.Equal("{\"t\":\"param\",\"set\":{\"speed\":2,\"airborne\":true}}", Messages.Param(ps));
    }

    [Fact]
    public void light_clamps_and_can_hand_her_own_light_back()
    {
        var sun = new Sun { Dir = new Vec3(0, 1, 0), Color = new Vec3(1, 0.9, 0.8), Intensity = 40, Visible = 2 };
        Assert.Equal(
            "{\"t\":\"light\",\"sun\":{\"dir\":[0,1,0],\"color\":[1,0.9,0.8],\"intensity\":16,\"visible\":1},\"ambient\":[0.2,0.2,0.3]}",
            Messages.Light(sun, new Vec3(0.2, 0.2, 0.3)));
        Assert.Equal("{\"t\":\"light\"}", Messages.Light(null, null));
    }

    /// <summary>The ambient by direction and the lamps travel whole and bounded; the 0.2 overload
    /// still writes what it wrote.</summary>
    [Fact]
    public void light_carries_an_ambient_cube_and_lamps()
    {
        var cube = new[] { new Vec3(0, 0, 0), new Vec3(0.1, 0, 0), new Vec3(0.2, 0, 0), new Vec3(0.3, 0, 0), new Vec3(0.4, 0, 0), new Vec3(20, 0, 0) };
        var lamps = new[]
        {
            new Lamp { Pos = new Vec3(1, 2, 3), Range = 8, Color = new Vec3(1, 0.8, 0.5), Intensity = 12.5 },
            new Lamp { Pos = new Vec3(0, 1.6, -2), Range = 15, Color = new Vec3(1, 1, 1), Intensity = 3e5, Spot = true, Aim = new Vec3(0, 0, 1), CosOuter = 0.9, CosInner = 0.5 },
        };
        Assert.Equal(
            "{\"t\":\"light\",\"ambientCube\":[0,0,0,0.1,0,0,0.2,0,0,0.3,0,0,0.4,0,0,16,0,0]," +
            "\"lamps\":[{\"pos\":[1,2,3],\"range\":8,\"color\":[1,0.8,0.5],\"intensity\":12.5}," +
            "{\"pos\":[0,1.6,-2],\"range\":15,\"color\":[1,1,1],\"intensity\":10000,\"spot\":{\"dir\":[0,0,1],\"cos\":[0.9,0.9]}}]}",
            Messages.Light(null, null, cube, lamps));
        Assert.Equal("{\"t\":\"light\",\"ambient\":[0.1,0.1,0.1]}", Messages.Light(null, new Vec3(0.1, 0.1, 0.1)));
        Assert.Null(Messages.Light(null, null, new Vec3[3], null));
        Assert.Null(Messages.Light(null, null, null, new Lamp[9]));
        Assert.Null(Messages.Light(null, null, null, new[] { new Lamp { Pos = new Vec3(double.NaN, 0, 0), Range = 1, Color = new Vec3(1, 1, 1) } }));
    }

    /// <summary>Every new field in one exact message: extra suns, where the ambient came from and how
    /// open the sky is, a held lamp, and the look builder support.</summary>
    [Fact]
    public void light_carries_the_new_facts()
    {
        var sun = new Sun { Dir = new Vec3(0, 1, 0), Color = new Vec3(1, 1, 1), Intensity = 1, Visible = 1 };
        var extra = new Sun { Dir = new Vec3(1, 0, 0), Color = new Vec3(1, 0.5, 0.2), Intensity = 0.3, Visible = 0.8 };
        var cube = new Vec3[6];
        for (int i = 0; i < 6; i++) cube[i] = new Vec3(0.1, 0.1, 0.1);
        var lamps = new[] { new Lamp { Pos = new Vec3(1, 2, 3), Range = 8, Color = new Vec3(1, 1, 1), Intensity = 5, Held = true } };
        var look = new Look { Floor = 0.1, Ceiling = 1.5 };
        var json = Messages.Light(sun, new Vec3(0.2, 0.2, 0.2), cube, lamps, "global", 0.333, new[] { extra }, look);
        Assert.Equal(
            "{\"t\":\"light\",\"sun\":{\"dir\":[0,1,0],\"color\":[1,1,1],\"intensity\":1,\"visible\":1}," +
            "\"suns\":[{\"dir\":[1,0,0],\"color\":[1,0.5,0.2],\"intensity\":0.3,\"visible\":0.8}]," +
            "\"ambient\":[0.2,0.2,0.2]," +
            "\"ambientCube\":[0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1]," +
            "\"ambientSrc\":\"global\",\"open\":0.33," +
            "\"lamps\":[{\"pos\":[1,2,3],\"range\":8,\"color\":[1,1,1],\"intensity\":5,\"held\":true}]," +
            "\"look\":{\"floor\":0.1,\"ceiling\":1.5}}",
            json);
    }

    /// <summary>`look`: the floor goes down to 0.01 (a game as dark as Lethal Company's), never under it,
    /// never over 0.40; the ceiling stays within 0.8..2.0.</summary>
    [Fact]
    public void a_look_floor_goes_down_to_a_hundredth_and_no_further()
    {
        string Look(double floor, double ceiling) =>
            Messages.Light(null, new Vec3(0.2, 0.2, 0.2), null, null, null, null, null, new Look { Floor = floor, Ceiling = ceiling });
        Assert.Contains("\"look\":{\"floor\":0.02,\"ceiling\":1.4}", Look(0.02, 1.4));
        Assert.Contains("\"look\":{\"floor\":0.01,\"ceiling\":0.8}", Look(0.001, 0.1));
        Assert.Contains("\"look\":{\"floor\":0.4,\"ceiling\":2}", Look(0.9, 9));
    }

    /// <summary>`look.slope` (a game's straight line for her light): written only when the game set it,
    /// after the floor and ceiling, within 0.05..2.0; a non-finite one refuses the message.</summary>
    [Fact]
    public void a_look_slope_is_sent_only_when_set_and_bounded()
    {
        string Look(double? slope) =>
            Messages.Light(null, new Vec3(0.2, 0.2, 0.2), null, null, null, null, null, new Look { Floor = 0.05, Ceiling = 1.4, Slope = slope });
        Assert.Contains("\"look\":{\"floor\":0.05,\"ceiling\":1.4}", Look(null));
        Assert.DoesNotContain("slope", Look(null));
        Assert.Contains("\"look\":{\"floor\":0.05,\"ceiling\":1.4,\"slope\":0.42}", Look(0.42));
        Assert.Contains("\"slope\":0.05", Look(0.001));
        Assert.Contains("\"slope\":2", Look(9));
        Assert.Null(Look(double.NaN));
    }

    /// <summary>The two older overloads bind unchanged and still write exactly today's JSON — the new
    /// fields are additive, never a breaking change to a mod built against them.</summary>
    [Fact]
    public void the_older_light_overloads_still_write_todays_json()
    {
        var sun = new Sun { Dir = new Vec3(0, 1, 0), Color = new Vec3(1, 0.9, 0.8), Intensity = 40, Visible = 2 };
        Assert.Equal(
            "{\"t\":\"light\",\"sun\":{\"dir\":[0,1,0],\"color\":[1,0.9,0.8],\"intensity\":16,\"visible\":1},\"ambient\":[0.2,0.2,0.3]}",
            Messages.Light(sun, new Vec3(0.2, 0.2, 0.3)));
        Assert.Equal("{\"t\":\"light\"}", Messages.Light(null, null));

        var cube = new[] { new Vec3(0, 0, 0), new Vec3(0.1, 0, 0), new Vec3(0.2, 0, 0), new Vec3(0.3, 0, 0), new Vec3(0.4, 0, 0), new Vec3(20, 0, 0) };
        var lamps = new[] { new Lamp { Pos = new Vec3(1, 2, 3), Range = 8, Color = new Vec3(1, 0.8, 0.5), Intensity = 12.5 } };
        Assert.Equal(
            "{\"t\":\"light\",\"ambientCube\":[0,0,0,0.1,0,0,0.2,0,0,0.3,0,0,0.4,0,0,16,0,0]," +
            "\"lamps\":[{\"pos\":[1,2,3],\"range\":8,\"color\":[1,0.8,0.5],\"intensity\":12.5}]}",
            Messages.Light(null, null, cube, lamps));

        // The 8-parameter overload (no fog) delegates to the 9-parameter one with null — still
        // exactly today's JSON, nothing appended.
        var look = new Look { Floor = 0.1, Ceiling = 1.5 };
        Assert.Equal(
            "{\"t\":\"light\",\"ambient\":[0.2,0.2,0.2],\"look\":{\"floor\":0.1,\"ceiling\":1.5}}",
            Messages.Light(null, new Vec3(0.2, 0.2, 0.2), null, null, null, null, null, look));
    }

    /// <summary>`fog`: an exp/exp2 density or a linear start/end, the colour bounded like every other
    /// light colour, an unknown mode or a bad density/extent refused naming the field; the older
    /// overloads (no `fog` parameter) are unaffected.</summary>
    [Fact]
    public void light_carries_fog_bounded_and_refuses_bad_values()
    {
        var exp = new Fog { Color = new Vec3(0.5, 20, -1), Mode = "exp", Density = 0.15 };
        Assert.Equal(
            "{\"t\":\"light\",\"fog\":{\"color\":[0.5,16,0],\"mode\":\"exp\",\"density\":0.15}}",
            Messages.Light(null, null, null, null, null, null, null, null, exp));

        var exp2 = new Fog { Color = new Vec3(1, 1, 1), Mode = "exp2", Density = 0.3 };
        Assert.Equal(
            "{\"t\":\"light\",\"fog\":{\"color\":[1,1,1],\"mode\":\"exp2\",\"density\":0.3}}",
            Messages.Light(null, null, null, null, null, null, null, null, exp2));

        var linear = new Fog { Color = new Vec3(1, 1, 1), Mode = "linear", Start = 2, End = 10 };
        Assert.Equal(
            "{\"t\":\"light\",\"fog\":{\"color\":[1,1,1],\"mode\":\"linear\",\"start\":2,\"end\":10}}",
            Messages.Light(null, null, null, null, null, null, null, null, linear));

        Assert.Null(Messages.Light(null, null, null, null, null, null, null, null, new Fog { Color = new Vec3(1, 1, 1), Mode = "haze", Density = 0.1 }));
        Assert.Contains("mode", Messages.Rejection);
        Assert.Null(Messages.Light(null, null, null, null, null, null, null, null, new Fog { Color = new Vec3(1, 1, 1), Mode = "exp", Density = -0.1 }));
        Assert.Contains("density", Messages.Rejection);
        Assert.Null(Messages.Light(null, null, null, null, null, null, null, null, new Fog { Color = new Vec3(1, 1, 1), Mode = "linear", Start = 5, End = 5 }));
        Assert.Contains("start", Messages.Rejection);
        Assert.Null(Messages.Light(null, null, null, null, null, null, null, null, new Fog { Color = new Vec3(double.NaN, 1, 1), Mode = "exp", Density = 0.1 }));
        Assert.Contains("fog color", Messages.Rejection);
    }

    /// <summary>`gain`: three linear numbers after everything else, bounded to two stops either way
    /// and rounded; a non-finite one refused; the overloads without it send none.</summary>
    [Fact]
    public void light_carries_the_pictures_gain_bounded()
    {
        var amb = new Vec3(0.6, 0.6, 0.6);
        Assert.Equal(
            "{\"t\":\"light\",\"ambient\":[0.6,0.6,0.6],\"gain\":[1.5,1.39,1.46]}",
            Messages.Light(null, amb, null, null, null, null, null, null, null, new Vec3(1.5, 1.3949, 1.456)));
        Assert.Equal(
            "{\"t\":\"light\",\"ambient\":[0.6,0.6,0.6],\"gain\":[4,0.25,1]}",
            Messages.Light(null, amb, null, null, null, null, null, null, null, new Vec3(9, 0, 1)));
        Assert.Equal(
            "{\"t\":\"light\",\"ambient\":[0.6,0.6,0.6]}",
            Messages.Light(null, amb, null, null, null, null, null, null, null));
        Assert.Null(Messages.Light(null, amb, null, null, null, null, null, null, null, new Vec3(double.NaN, 1, 1)));
        Assert.Contains("gain", Messages.Rejection);
    }

    /// <summary>`seen`: what the picture shows, last, held to 0..1; a message without it is, letter for
    /// letter, what an engine from before the word always got.</summary>
    [Fact]
    public void light_carries_what_the_picture_shows()
    {
        var amb = new Vec3(0.6, 0.6, 0.6);
        var seen = new Seen { Near = new Vec3(0.05, 0.1234, 1.7), All = new Vec3(-1, 0.2, 0.3) };
        Assert.Equal(
            "{\"t\":\"light\",\"ambient\":[0.6,0.6,0.6],\"seen\":{\"near\":[0.05,0.123,1],\"all\":[0,0.2,0.3]}}",
            Messages.Light(null, amb, null, null, null, null, null, null, null, null, seen));
        Assert.Equal(
            Messages.Light(null, amb, null, null, null, null, null, null, null, new Vec3(1.5, 1, 1)),
            Messages.Light(null, amb, null, null, null, null, null, null, null, new Vec3(1.5, 1, 1), null));
        seen.Near.X = double.NaN;
        Assert.Null(Messages.Light(null, amb, null, null, null, null, null, null, null, null, seen));
        Assert.Contains("seen", Messages.Rejection);
    }

    [Fact]
    public void light_refuses_an_unknown_ambientsrc_too_many_suns_or_a_non_finite_extra_sun()
    {
        var sun = new Sun { Dir = new Vec3(0, 1, 0), Color = new Vec3(1, 1, 1), Intensity = 1, Visible = 1 };
        Assert.Null(Messages.Light(sun, null, null, null, "bright", null, null, null));
        Assert.Contains("ambientSrc", Messages.Rejection);

        var good = new Sun { Dir = new Vec3(1, 0, 0), Color = new Vec3(1, 1, 1), Intensity = 1, Visible = 1 };
        Assert.Null(Messages.Light(sun, null, null, null, null, null, new[] { good, good, good, good }, null));
        Assert.Contains("suns", Messages.Rejection);

        var bad = new Sun { Dir = new Vec3(double.NaN, 0, 0), Color = new Vec3(1, 1, 1), Intensity = 1, Visible = 1 };
        Assert.Null(Messages.Light(sun, null, null, null, null, null, new[] { bad }, null));
    }

    [Fact]
    public void the_hello_says_which_shadow_it_reads_only_when_told()
    {
        Assert.Equal("{\"t\":\"hello\",\"v\":1,\"client\":\"g\"}", Messages.Hello("g", null));
        Assert.Equal("{\"t\":\"hello\",\"v\":1,\"client\":\"g\",\"shadow\":\"caster\"}", Messages.Hello("g", null, "caster"));
    }

    /// <summary>M4: the game/foundation/integration fields are additive and each omitted alone.</summary>
    [Fact]
    public void the_hello_can_say_who_the_game_and_foundation_are()
    {
        Assert.Equal(
            "{\"t\":\"hello\",\"v\":1,\"client\":\"astra-unity/PEAK\",\"shadow\":\"caster\",\"game\":\"PEAK\",\"foundation\":\"0.5.0\",\"integration\":\"astra.peak\"}",
            Messages.Hello("astra-unity/PEAK", null, "caster", "PEAK", "0.5.0", "astra.peak"));
        Assert.Equal("{\"t\":\"hello\",\"v\":1,\"client\":\"g\"}", Messages.Hello("g", null, null, null, null, null));
        Assert.Equal("{\"t\":\"hello\",\"v\":1,\"client\":\"g\",\"foundation\":\"0.5.0\"}", Messages.Hello("g", null, null, null, "0.5.0", null));
    }

    [Fact]
    public void a_top_level_string_array_is_read_but_a_mixed_one_is_skipped()
    {
        var m = JsonReader.ReadObject("{\"caps\":[\"views\",\"light.fog\"],\"ids\":[1,2],\"mixed\":[\"a\",2],\"empty\":[]}");
        Assert.Equal(new List<string> { "views", "light.fog" }, m["caps"]);
        Assert.Equal(new List<string>(), m["empty"]);
        Assert.False(m.ContainsKey("ids"));
        Assert.False(m.ContainsKey("mixed"));
    }

    /// <summary><c>hello.bones</c> (engine #80): the names in order, an empty or repeated one left out
    /// and none past the 8th (more would refuse the whole hello); none at all = no key. The reply's
    /// <c>bones</c> and <c>bones_rev</c> read back, absent as null and 0.</summary>
    [Fact]
    public void hello_names_at_most_8_distinct_bones_and_the_reply_reads_their_revision()
    {
        var many = new List<string> { "rightHand", "", "rightHand", "leftHand", null, "head", "hips", "spine", "chest", "neck", "jaw", "leftFoot", "rightFoot" };
        Assert.Equal(new List<string> { "rightHand", "leftHand", "head", "hips", "spine", "chest", "neck", "jaw" }, Messages.BonesForHello(many));
        Assert.Equal(
            "{\"t\":\"hello\",\"v\":1,\"client\":\"g\",\"bones\":[\"rightHand\",\"head\"]}",
            Messages.Hello("g", null, null, null, null, null, false, null, null, new[] { "rightHand", "head", "rightHand" }));
        foreach (var none in new[] { null, new string[0], new[] { "" } })
            Assert.Equal("{\"t\":\"hello\",\"v\":1,\"client\":\"g\"}", Messages.Hello("g", null, null, null, null, null, false, null, null, none));

        var reply = HelloReply.From(JsonReader.ReadObject("{\"t\":\"hello\",\"v\":1,\"caps\":[\"bones\"],\"bones\":[\"rightHand\"],\"bones_rev\":17}"));
        Assert.Equal(new List<string> { "rightHand" }, reply.Bones);
        Assert.Equal(17, reply.BonesRev);
        var old = HelloReply.From(JsonReader.ReadObject("{\"t\":\"hello\",\"v\":1}"));
        Assert.Null(old.Bones);
        Assert.Equal(0, old.BonesRev);
    }

    /// <summary>M4: an engine that never said <c>caps</c> supports everything (today's behaviour); one
    /// that did only supports what it listed.</summary>
    [Fact]
    public void the_hello_reply_reads_caps_and_an_absent_list_supports_everything()
    {
        var withCaps = HelloReply.From(JsonReader.ReadObject("{\"t\":\"hello\",\"v\":1,\"caps\":[\"views\",\"light.fog\"]}"));
        Assert.Equal(new List<string> { "views", "light.fog" }, withCaps.Caps);
        Assert.True(HelloReply.Supports(withCaps.Caps, "views"));
        Assert.False(HelloReply.Supports(withCaps.Caps, "caster"));

        var noCaps = HelloReply.From(JsonReader.ReadObject("{\"t\":\"hello\",\"v\":1}"));
        Assert.Null(noCaps.Caps);
        Assert.True(HelloReply.Supports(noCaps.Caps, "anything-at-all"));
    }

    [Fact]
    public void the_hello_reply_is_read_and_nested_values_are_skipped()
    {
        var m = JsonReader.ReadObject(
            "{\"t\":\"hello\",\"v\":1,\"engine\":\"astra-avatar-engine\",\"extra\":{\"a\":[1,{\"b\":null}],\"c\":\"}\"}," +
            "\"ver\":\"0.1.45\",\"shm\":\"/dev/shm/astra-frame\",\"maxW\":1920,\"maxH\":1080,\"views\":8}");
        var h = HelloReply.From(m);
        Assert.NotNull(h);
        Assert.Equal(1, h.Version);
        Assert.Equal("0.1.45", h.EngineVersion);
        Assert.Equal("/dev/shm/astra-frame", h.Shm);
        Assert.Equal(1920, h.MaxWidth);
        Assert.Equal(1080, h.MaxHeight);
        Assert.Equal(8, h.Views);
        Assert.Equal(0, HelloReply.From(JsonReader.ReadObject("{\"t\":\"hello\",\"v\":1}")).Views); // an engine from before views
        Assert.False(m.ContainsKey("extra"));
        Assert.Null(HelloReply.From(JsonReader.ReadObject("{\"t\":\"error\",\"msg\":\"no\"}")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[1]")]
    [InlineData("{\"a\":1")]
    [InlineData("{\"a\":1} x")]
    [InlineData("{\"a\":tru}")]
    public void malformed_json_is_a_format_error(string text)
    {
        Assert.Throws<FormatException>(() => JsonReader.ReadObject(text));
    }
}

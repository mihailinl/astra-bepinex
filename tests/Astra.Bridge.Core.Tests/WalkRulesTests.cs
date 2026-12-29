// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

/// <summary>
/// <c>docs/walk-rules.json</c> says how she goes about beside a player, for every runner that has walking code of
/// its own; this foundation is where its numbers come from. A number changed here and not there, or a new one said
/// nowhere, would leave the other runners walking the old way.
/// </summary>
public class WalkRulesTests
{
    /// <summary>Where the numbers are: the rules' name for the class, and its file.</summary>
    static readonly (string Law, string File)[] Laws =
    {
        ("GaitLaw", "src/Astra.Bridge.Core/GaitLaw.cs"),
        ("StandLaw", "src/Astra.Bridge.Core/StandLaw.cs"),
        ("RestLaw", "src/Astra.Bridge.Core/RestLaw.cs"),
        ("Headway", "src/Astra.Bridge.Core/HeadwayLaw.cs"),
        ("HurryLaw", "src/Astra.Bridge.Core/HurryLaw.cs"),
        ("RoomLaw", "src/Astra.Bridge.Core/RoomLaw.cs"),
        ("Follower", "src/Astra.Unity/Follower.cs"),
    };

    /// <summary>Numbers no player sees as a rule: how this foundation measures, casts and hands her over.</summary>
    static readonly HashSet<string> Own = new()
    {
        "GaitLaw.TakeTop", "GaitLaw.TakeAgree", "GaitLaw.TakeWithinFrames", "GaitLaw.TakeWithinSeconds", "GaitLaw.TakeFrom",
        "Headway.NoWayAfter", "Headway.StrollEndsAfter", "Headway.Share", "Headway.Meaning", "Headway.LeastPace",
        "Headway.LeanSpeed", "Headway.Bucket", "Headway.Kept",
        "HurryLaw.Eases", "HurryLaw.Gains", "HurryLaw.PaceTau", "HurryLaw.Cut",
        "Follower.Radius", "Follower.Height", "Follower.StepUp", "Follower.Skin", "Follower.PathEvery",
        "Follower.FloorLooks", "Follower.FloorDraws", "Follower.StrollAsks", "Follower.HeldAtMost",
        "StandLaw.FramedLooks", "StandLaw.FramedAsks",
    };

    static readonly string Root = FindRoot();

    static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "docs", "walk-rules.json"))) return d.FullName;
        throw new InvalidOperationException("no docs/walk-rules.json above the tests");
    }

    static Dictionary<string, double> Rules()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "docs", "walk-rules.json")));
        return file.RootElement.GetProperty("rules").EnumerateArray()
            .ToDictionary(r => r.GetProperty("name").GetString(), r => r.GetProperty("value").GetDouble());
    }

    /// <summary>Every number of the walking code by the rules' names; null when it is no plain number.</summary>
    static Dictionary<string, double?> InTheCode()
    {
        var found = new Dictionary<string, double?>();
        foreach (var (law, file) in Laws)
        {
            string text = File.ReadAllText(Path.Combine(Root, file));
            // A class's own constants (eight spaces in); a method's are nobody else's.
            foreach (Match line in Regex.Matches(text, @"^ {8}(?:internal |private |public )?const (?:float|double|int) ([^;]+);", RegexOptions.Multiline))
                foreach (Match one in Regex.Matches(line.Groups[1].Value, @"(\w+) = ([^,]+)"))
                    found[law + "." + one.Groups[1].Value] = Number(one.Groups[2].Value);
        }
        string settings = File.ReadAllText(Path.Combine(Root, "src/Astra.Unity/Settings.cs"));
        foreach (string name in new[] { "KeepDistance", "FollowStart", "TeleportDistance", "RoamRadius" })
            found["Follow." + name] = Number(Regex.Match(settings, "Bind\\(\"Follow\", \"" + name + "\", ([^,]+),").Groups[1].Value);
        return found;
    }

    static double? Number(string text) =>
        double.TryParse(text.Trim().TrimEnd('f'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    [Fact]
    public void the_walk_rules_say_what_the_code_does()
    {
        var code = InTheCode();
        var wrong = Rules().Where(r => !code.TryGetValue(r.Key, out var v) || v != r.Value)
            .Select(r => $"{r.Key}: {r.Value} in docs/walk-rules.json, {(code.TryGetValue(r.Key, out var v) ? v?.ToString() ?? "no plain number" : "nothing")} in the code");
        Assert.True(!wrong.Any(), string.Join("\n", wrong));
    }

    [Fact]
    public void every_number_of_her_walk_is_a_rule_or_this_foundations_own()
    {
        var rules = Rules();
        // Not said: add it to docs/walk-rules.json (the other runners then follow it), or to Own above.
        var unsaid = InTheCode().Keys.Where(k => !rules.ContainsKey(k) && !Own.Contains(k)).ToList();
        Assert.True(unsaid.Count == 0, string.Join("\n", unsaid));
    }
}

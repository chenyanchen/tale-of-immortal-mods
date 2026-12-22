using System;
using PrefixEditor;

internal static class PrefixValuesCodecTests
{
    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception("ASSERTION FAILED: " + msg);
    }

    private static void AssertArrayEqual(int[] expected, int[] actual, string msg)
    {
        Assert(actual != null && expected.Length == actual.Length, $"{msg} (len {expected.Length} != {actual?.Length})");
        for (int i = 0; i < expected.Length; i++)
            Assert(expected[i] == actual[i], $"{msg} (idx {i}: {expected[i]} != {actual[i]})");
    }

    private static int Main()
    {
        // Round-trip parse & build with 2 prefixes and a trailing sentinel
        int[] raw = { 1, 2001, 1, 4, 5001, 6, 11, 22, -1, 350, 600, 999 };
        var parsed = PrefixValuesCodec.Parse(raw);
        Assert(parsed != null, "parse valid");
        Assert(parsed.Prefixes.Count == 2, "count == 2");
        Assert(parsed.Prefixes[0].Number == 11 && parsed.Prefixes[0].PrefixLevel == 350, "p0");
        Assert(parsed.Prefixes[1].Number == 22 && parsed.Prefixes[1].PrefixLevel == 600, "p1");
        AssertArrayEqual(new[] { 999 }, parsed.Tail, "tail preserved");
        AssertArrayEqual(raw, PrefixValuesCodec.Build(parsed), "round-trip");

        // Add prefix
        parsed.Prefixes.Add(new PrefixEntry(33, 501));
        AssertArrayEqual(
            new[] { 1, 2001, 1, 4, 5001, 6, 11, 22, 33, -1, 350, 600, 501, 999 },
            PrefixValuesCodec.Build(parsed),
            "add prefix");

        // Replace prefix
        parsed.Prefixes[0] = new PrefixEntry(44, 600);
        AssertArrayEqual(
            new[] { 1, 2001, 1, 4, 5001, 6, 44, 22, 33, -1, 600, 600, 501, 999 },
            PrefixValuesCodec.Build(parsed),
            "replace prefix");

        // Delete middle prefix
        parsed.Prefixes.RemoveAt(1);
        AssertArrayEqual(
            new[] { 1, 2001, 1, 4, 5001, 6, 44, 33, -1, 600, 501, 999 },
            PrefixValuesCodec.Build(parsed),
            "delete prefix");

        // Invalid inputs
        Assert(PrefixValuesCodec.Parse(null) == null, "null input");
        Assert(PrefixValuesCodec.Parse(new[] { 1, 2, 3 }) == null, "short input");
        Assert(PrefixValuesCodec.Parse(new[] { 1, 2, 3, 4, 5, 6, 11, 22 }) == null, "missing separator");
        Assert(PrefixValuesCodec.Parse(new[] { 1, 2, 3, 4, 5, 6, 11, 22, -1, 100 }) == null, "truncated levels");

        // Tier/roll encode & decode boundaries
        int tier, roll;
        PrefixValuesCodec.DecodePrefixLevel(1, out tier, out roll);
        Assert(tier == 1 && roll == 1, "level 1");
        PrefixValuesCodec.DecodePrefixLevel(100, out tier, out roll);
        Assert(tier == 1 && roll == 100, "level 100");
        PrefixValuesCodec.DecodePrefixLevel(101, out tier, out roll);
        Assert(tier == 2 && roll == 1, "level 101");
        PrefixValuesCodec.DecodePrefixLevel(600, out tier, out roll);
        Assert(tier == 6 && roll == 100, "level 600");
        Assert(PrefixValuesCodec.EncodePrefixLevel(6, 100) == 600, "encode 6,100");
        Assert(PrefixValuesCodec.EncodePrefixLevel(1, 1) == 1, "encode 1,1");
        Assert(PrefixValuesCodec.EncodePrefixLevel(9, 150) == 600, "encode clamp high");

        // Rich-text sanitizer (including real TMPro <size=150%> and <sprite name="..."> tags from game)
        string ugui = PrefixValuesCodec.ToUguiRichText("<link=\"abc\"><u><#FF6161>伤害 +15%</u></link>");
        Assert(ugui == "<color=#FF6161>伤害 +15%</color>", "ugui sanitize: " + ugui);
        Assert(PrefixValuesCodec.StripRichText(ugui) == "伤害 +15%", "strip rich text");

        string realGame = "<color=#FF6161>此技能对<color=#F1FF19>所有敌人</color>造成的伤害提升<size=150%><sprite name=\"shanghaiweili\"><size=100%>7%。</color>";
        string realSanitized = PrefixValuesCodec.ToUguiRichText(realGame);
        Assert(realSanitized == "<color=#FF6161>此技能对<color=#F1FF19>所有敌人</color>造成的伤害提升7%。</color>",
            "real game sanitize: " + realSanitized);
        Assert(PrefixValuesCodec.StripRichText(realSanitized) == "此技能对所有敌人造成的伤害提升7%。", "real strip");

        Assert(PrefixValuesCodec.ToUguiRichText("<#FF616100>a</color>") == "<color=#FF6161>a</color>", "drop color alpha");
        Assert(PrefixValuesCodec.ToUguiRichText("<w>a</w>") == "a", "drop unknown color keys");

        Console.WriteLine("PrefixValuesCodecTests: ALL PASSED");
        return 0;
    }
}

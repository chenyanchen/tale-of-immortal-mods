using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PrefixEditor
{
    public struct PrefixEntry
    {
        public int Number;
        public int PrefixLevel;

        public PrefixEntry(int number, int prefixLevel)
        {
            Number = number;
            PrefixLevel = prefixLevel;
        }
    }

    public sealed class ParsedMartialValues
    {
        public int[] Header;
        public List<PrefixEntry> Prefixes;
        public int[] Tail;
    }

    /// <summary>
    /// Pure codec for Tale of Immortal's PropsData.values layout on MartialData:
    /// [0..5] header, [6..6+N-1] prefix numbers, [6+N] -1 separator, [6+N+1..6+2N] prefix levels, [rest] optional tail.
    /// </summary>
    public static class PrefixValuesCodec
    {
        public const int HeaderLength = 6;
        public const int Separator = -1;

        public static ParsedMartialValues Parse(int[] values)
        {
            if (values == null || values.Length < HeaderLength + 1)
                return null;

            int sep = -1;
            for (int i = HeaderLength; i < values.Length; i++)
            {
                if (values[i] == Separator)
                {
                    sep = i;
                    break;
                }
            }
            if (sep < HeaderLength)
                return null;

            int count = sep - HeaderLength;
            int levelsStart = sep + 1;
            if (levelsStart + count > values.Length)
                return null;

            var header = new int[HeaderLength];
            Array.Copy(values, 0, header, 0, HeaderLength);

            var prefixes = new List<PrefixEntry>(count);
            for (int i = 0; i < count; i++)
                prefixes.Add(new PrefixEntry(values[HeaderLength + i], values[levelsStart + i]));

            int tailStart = levelsStart + count;
            int tailLen = values.Length - tailStart;
            var tail = new int[tailLen];
            if (tailLen > 0)
                Array.Copy(values, tailStart, tail, 0, tailLen);

            return new ParsedMartialValues
            {
                Header = header,
                Prefixes = prefixes,
                Tail = tail
            };
        }

        public static int[] Build(ParsedMartialValues parsed)
        {
            if (parsed == null || parsed.Header == null || parsed.Header.Length != HeaderLength || parsed.Prefixes == null)
                throw new ArgumentException("Invalid ParsedMartialValues");

            int count = parsed.Prefixes.Count;
            int tailLen = parsed.Tail != null ? parsed.Tail.Length : 0;
            var result = new int[HeaderLength + count + 1 + count + tailLen];

            Array.Copy(parsed.Header, 0, result, 0, HeaderLength);
            for (int i = 0; i < count; i++)
                result[HeaderLength + i] = parsed.Prefixes[i].Number;

            int sep = HeaderLength + count;
            result[sep] = Separator;

            int levelsStart = sep + 1;
            for (int i = 0; i < count; i++)
                result[levelsStart + i] = parsed.Prefixes[i].PrefixLevel;

            if (tailLen > 0)
                Array.Copy(parsed.Tail, 0, result, levelsStart + count, tailLen);

            return result;
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        // Game encodes tier (1..6) and roll within tier (1..100) as (tier - 1) * 100 + roll.
        public static void DecodePrefixLevel(int prefixLevel, out int tier, out int roll)
        {
            if (prefixLevel <= 0)
            {
                tier = 1;
                roll = 1;
                return;
            }
            tier = Clamp((prefixLevel - 1) / 100 + 1, 1, 6);
            roll = Clamp(prefixLevel - (tier - 1) * 100, 1, 100);
        }

        public static int EncodePrefixLevel(int tier, int roll)
        {
            int t = Clamp(tier, 1, 6);
            int r = Clamp(roll, 1, 100);
            return (t - 1) * 100 + r;
        }

        private static readonly Regex ShorthandColorTag = new Regex(
            @"<#([0-9A-Fa-f]{6,8})>",
            RegexOptions.Compiled);

        private static readonly Regex ColorAlpha = new Regex(
            @"(?<=<color=)(#[0-9A-Fa-f]{6})[0-9A-Fa-f]{2}(?=>)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex AnyTag = new Regex(
            @"<[^>]+>",
            RegexOptions.Compiled);

        private static readonly Regex AllowedUguiTag = new Regex(
            @"^(?:<color=#[0-9A-Fa-f]{6,8}>|<color=[a-zA-Z]+>|</color>|</?[bi]>)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex OpenColorTag = new Regex(
            @"<color=[^>]+>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CloseColorTag = new Regex(
            @"</color>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Normalizes TMPro-flavored rich text from GameTool/UIMartialInfoTool to the strict UGUI Text subset
        /// (color/b/i), stripping TMPro-only tags such as &lt;sprite name="..."&gt; and &lt;size=150%&gt; that abort UGUI parsing.
        /// </summary>
        public static string ToUguiRichText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            string s = ShorthandColorTag.Replace(text, "<color=#$1>");
            s = ColorAlpha.Replace(s, "$1"); // always opaque
            s = AnyTag.Replace(s, m => AllowedUguiTag.IsMatch(m.Value) ? m.Value : string.Empty);

            int opens = OpenColorTag.Matches(s).Count;
            int closes = CloseColorTag.Matches(s).Count;
            while (closes < opens)
            {
                s += "</color>";
                closes++;
            }
            if (closes > opens)
                s = CloseColorTag.Replace(OpenColorTag.Replace(s, string.Empty), string.Empty);

            return s;
        }

        public static string StripRichText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            return AnyTag.Replace(text, string.Empty).Trim();
        }
    }
}

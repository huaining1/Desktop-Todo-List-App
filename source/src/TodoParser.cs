using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace StickyTodo
{
    public static class TodoParser
    {
        // Matches numbered markers like:
        // 1、 / 2. (not followed by digit, e.g. preserves 3.14) / 3) / 4） / (1) / （1） / 一、
        private static readonly Regex NumberMarkerRegex = new Regex(
            @"(?<![\dA-Za-z.])(?:\(\d{1,3}\)|（\d{1,3}）|\d{1,3}(?:[、)）]|\.(?!\d))|[一二三四五六七八九十]+、)\s*",
            RegexOptions.Compiled);

        // Matches leading bullet prefixes such as "- ", "* ", "• ", "· ", "[ ] ", "□ ", "☑ "
        private static readonly Regex LeadingBulletRegex = new Regex(
            @"^(?:[-*•·□☑☐]+|\[\s*[xX ]?\s*\])\s*",
            RegexOptions.Compiled);

        /// <summary>
        /// Cleans a single todo string entered in single-item mode.
        /// </summary>
        public static string ParseSingle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            return raw.Trim();
        }

        /// <summary>
        /// Splits a pasted block of text (e.g. "1、xxx;2、yyy" or multi-line bullets) into individual todo items.
        /// </summary>
        public static List<string> ParseBatch(string raw)
        {
            var results = new List<string>();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return results;
            }

            // Step 1: Split on newlines and Chinese/English semicolons.
            string[] primaryChunks = raw.Split(new[] { "\r\n", "\n", "\r", ";", "；" }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string rawChunk in primaryChunks)
            {
                string chunk = rawChunk.Trim();
                if (string.IsNullOrEmpty(chunk))
                {
                    continue;
                }

                // Step 2: Check for numbered markers inside the chunk (e.g. "1、aaa 2、bbb" or "1.aaa2.bbb").
                MatchCollection matches = NumberMarkerRegex.Matches(chunk);
                if (matches.Count > 0)
                {
                    // If there is meaningful text before the first marker, keep it too.
                    if (matches[0].Index > 0)
                    {
                        string prefix = CleanItem(chunk.Substring(0, matches[0].Index), stripTrailingComma: true);
                        if (!string.IsNullOrEmpty(prefix))
                        {
                            results.Add(prefix);
                        }
                    }

                    for (int i = 0; i < matches.Count; i++)
                    {
                        int contentStart = matches[i].Index + matches[i].Length;
                        int contentEnd = (i + 1 < matches.Count) ? matches[i + 1].Index : chunk.Length;
                        if (contentEnd <= contentStart)
                        {
                            continue;
                        }

                        bool hasNextMarker = (i + 1 < matches.Count);
                        string segment = chunk.Substring(contentStart, contentEnd - contentStart);
                        string cleaned = CleanItem(segment, stripTrailingComma: hasNextMarker);
                        if (!string.IsNullOrEmpty(cleaned))
                        {
                            results.Add(cleaned);
                        }
                    }
                }
                else
                {
                    string cleaned = CleanItem(chunk, stripTrailingComma: false);
                    if (!string.IsNullOrEmpty(cleaned))
                    {
                        results.Add(cleaned);
                    }
                }
            }

            return results;
        }

        private static string CleanItem(string text, bool stripTrailingComma)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            string result = text.Trim();
            result = LeadingBulletRegex.Replace(result, string.Empty).Trim();

            if (stripTrailingComma)
            {
                result = result.TrimEnd(',', '，', '、', ' ');
            }
            else
            {
                result = result.TrimEnd(';', '；', ' ');
            }

            return result.Trim();
        }
    }
}

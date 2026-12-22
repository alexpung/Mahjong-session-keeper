using System.Text.RegularExpressions;
using MahjongSessionKeeper.App.Services;
using MahjongSessionKeeper.Domain.Rules.ZungJung;
using MahjongSessionKeeper.Domain.Rules.ZungJung.Scoring;

namespace MahjongSessionKeeper.App.Tests;

/// <summary>Every message the app can show has Chinese and Japanese, wherever in the code it is made.</summary>
public partial class TranslationTests
{
    [Fact]
    public void Score_notes_from_the_rules_are_translated()
    {
        var settings = ZungJungSettings.Default;
        var limit = ZungJungPatterns.Score([(ZungJungPatterns.Get("3.3.4"), 1), (ZungJungPatterns.Get("1.2"), 1)], selfDrawn: true, settings);
        var capped = ZungJungPatterns.Score(
            [(ZungJungPatterns.Get("2.1.2"), 1), (ZungJungPatterns.Get("3.2.2"), 1), (ZungJungPatterns.Get("4.2.3"), 1), (ZungJungPatterns.Get("4.3.3"), 1)],
            selfDrawn: true, settings);

        foreach (var note in new[] { limit.Note!, capped.Note! })
        {
            Assert.NotNull(Translations.Chinese(note));
            Assert.NotNull(Translations.Japanese(note));
        }
        Assert.Equal("大四喜は役満級の役なので、この役だけを数えます。", Translations.Japanese(limit.Note!));
    }

    [Fact]
    public void A_hand_label_inside_a_message_is_translated()
    {
        Assert.Equal("第3局：手牌が不完全です。", Translations.Japanese("Hand 3: the hand is incomplete."));
        Assert.Null(Translations.Japanese("Hand photos and more"));
    }

    /// <summary>
    /// Scans the source for English sentences (in quotes, with a capital, ending in . ? ! or …) and
    /// checks each is in <see cref="Translations"/>. A sentence with its Chinese and Japanese written
    /// next to it (L.H("…", "…", "…")) passes too. Server logs and start-up messages are left out.
    /// </summary>
    [Fact]
    public void Every_sentence_in_the_code_has_a_translation()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var files = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".razor"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => !NotShown.Any(n => f.EndsWith(n)));

        var missing = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (Match m in Literal().Matches(text))
            {
                var english = m.Groups[2].Value.Replace("\\\"", "\"");
                if (!Sentence().IsMatch(english) || Cjk().IsMatch(english)) continue;
                var lineStart = text.LastIndexOf('\n', m.Index) + 1;
                var line = text[lineStart..m.Index].TrimStart();
                if (line.StartsWith("//") || line.StartsWith("@*") || Logging().IsMatch(line)) continue;
                if (TranslatedNextToIt(text, m.Index + m.Length)) continue;

                // Interpolated values become a sample value, which a template's {n} matches.
                var sample = m.Groups[1].Value == "$" ? Hole().Replace(english, "x") : english;
                if (Translations.Chinese(sample) is null || Translations.Japanese(sample) is null)
                    missing.Add($"{Path.GetRelativePath(src, file)}:{text[..m.Index].Count(c => c == '\n') + 1}  {m.Groups[1].Value}\"{english}\"");
            }
        }
        Assert.True(missing.Count == 0, "Add these to Translations.cs:\n" + string.Join("\n", missing));
    }

    /// <summary>Files whose text only reaches the server's log, never the screen.</summary>
    private static readonly string[] NotShown =
    [
        Path.Combine("MahjongSessionKeeper.Api", "Program.cs"),
        Path.Combine("MahjongSessionKeeper.Api", "Sessions", "CosmosSessionStore.cs"),
        Path.Combine("MahjongSessionKeeper.Api", "Sessions", "SessionStore.cs"),
        Path.Combine("MahjongSessionKeeper.Api", "Tournaments", "TournamentStore.cs"),
        Path.Combine("MahjongSessionKeeper.App", "Services", "Translations.cs"),
    ];

    /// <summary>Chinese or Japanese follows in the same statement or markup expression.</summary>
    private static bool TranslatedNextToIt(string text, int from)
    {
        var rest = text.Substring(from, Math.Min(600, text.Length - from));
        var end = StatementEnd().Match(rest);
        return Cjk().IsMatch(end.Success ? rest[..end.Index] : rest);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "MahjongSessionKeeper.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Couldn't find the repository root.");
    }

    [GeneratedRegex(@"(\$?)""((?:[^""\\\n]|\\.)*)""")]
    private static partial Regex Literal();

    [GeneratedRegex(@"^[A-Z{].*[a-z].* .*[.?!…)]$")]
    private static partial Regex Sentence();

    [GeneratedRegex(@"[\u3040-\u30ff\u4e00-\u9fff]")]
    private static partial Regex Cjk();

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Hole();

    [GeneratedRegex(@"\bLog\w*\(|logger\.", RegexOptions.IgnoreCase)]
    private static partial Regex Logging();

    [GeneratedRegex(@";|\n\s*[<@}]")]
    private static partial Regex StatementEnd();
}
